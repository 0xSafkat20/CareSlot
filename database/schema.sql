-- CareSlot PostgreSQL schema (synthetic portfolio data only)
CREATE EXTENSION IF NOT EXISTS pgcrypto;
CREATE EXTENSION IF NOT EXISTS btree_gist;

CREATE TABLE IF NOT EXISTS patients (
    "Id" uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    "FullName" varchar(160) NOT NULL,
    "Phone" varchar(32) NOT NULL,
    "DateOfBirth" date NULL,
    "CreatedAt" timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS doctors (
    "Id" uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    "FullName" varchar(160) NOT NULL,
    "Speciality" varchar(120) NOT NULL,
    "IsActive" boolean NOT NULL DEFAULT true
);

CREATE TABLE IF NOT EXISTS slots (
    "Id" uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    "DoctorId" uuid NOT NULL REFERENCES doctors("Id"),
    "StartsAt" timestamptz NOT NULL,
    "EndsAt" timestamptz NOT NULL,
    CONSTRAINT slots_valid_range CHECK ("EndsAt" > "StartsAt")
);
CREATE INDEX IF NOT EXISTS ix_slots_doctor_time ON slots ("DoctorId", "StartsAt", "EndsAt");

CREATE TABLE IF NOT EXISTS appointments (
    "Id" uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    "SlotId" uuid NOT NULL REFERENCES slots("Id"),
    "PatientId" uuid NOT NULL REFERENCES patients("Id"),
    "Status" varchar(24) NOT NULL DEFAULT 'Held'
        CHECK ("Status" IN ('Held','Confirmed','Cancelled','Expired','Completed','NoShow')),
    "HoldExpiresAt" timestamptz NULL,
    "IdempotencyKey" varchar(128) NULL,
    "CreatedBy" varchar(200) NOT NULL DEFAULT '',
    "CreatedAt" timestamptz NOT NULL DEFAULT now(),
    "UpdatedAt" timestamptz NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_appointments_idempotency
    ON appointments ("IdempotencyKey") WHERE "IdempotencyKey" IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_appointments_slot_status ON appointments ("SlotId", "Status");

CREATE TABLE IF NOT EXISTS users (
    "Id" uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    "Email" varchar(200) NOT NULL UNIQUE,
    "DisplayName" varchar(160) NOT NULL,
    "PasswordHash" varchar(300) NOT NULL DEFAULT '',
    "Role" varchar(24) NOT NULL CHECK ("Role" IN ('Admin','Receptionist','Doctor','Viewer')),
    "DoctorId" uuid NULL REFERENCES doctors("Id")
);

CREATE TABLE IF NOT EXISTS audit_entries (
    "Id" uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    "EntityType" varchar(80) NOT NULL,
    "EntityId" uuid NOT NULL,
    "Action" varchar(80) NOT NULL,
    "Actor" varchar(200) NOT NULL,
    "OldValue" text NULL,
    "NewValue" text NULL,
    "CreatedAt" timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_audit_entity_time
    ON audit_entries ("EntityType", "EntityId", "CreatedAt");

CREATE TABLE IF NOT EXISTS reminder_logs (
    "Id" uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    "AppointmentId" uuid NOT NULL REFERENCES appointments("Id"),
    "Channel" varchar(32) NOT NULL DEFAULT 'MockSms',
    "Kind" varchar(32) NOT NULL CHECK ("Kind" IN ('Confirmation','Reminder','Cancellation','Reschedule','WaitlistOffer')),
    "Recipient" varchar(64) NOT NULL,
    "Message" varchar(500) NOT NULL,
    "Status" varchar(32) NOT NULL DEFAULT 'QueuedMock',
    "ScheduledFor" timestamptz NOT NULL,
    "CreatedAt" timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_reminder_logs_appointment_time
    ON reminder_logs ("AppointmentId", "CreatedAt");
CREATE INDEX IF NOT EXISTS ix_reminder_logs_scheduled ON reminder_logs ("ScheduledFor");

-- True database-level concurrency guards (require btree_gist, created above):
-- 1) A doctor can never have two overlapping slots.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'excl_slots_doctor_overlap') THEN
        ALTER TABLE slots ADD CONSTRAINT excl_slots_doctor_overlap
            EXCLUDE USING gist ("DoctorId" WITH =,
                tstzrange("StartsAt", "EndsAt", '[)') WITH &&);
    END IF;
END $$;

-- 2) A slot can have at most one active (held or confirmed) appointment,
--    even if two API instances race past the service-layer check.
CREATE UNIQUE INDEX IF NOT EXISTS ux_appointments_one_active_per_slot
    ON appointments ("SlotId") WHERE "Status" IN ('Held', 'Confirmed');

CREATE TABLE IF NOT EXISTS visit_notes (
    "Id" uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    "AppointmentId" uuid NOT NULL UNIQUE REFERENCES appointments("Id"),
    "Summary" varchar(2000) NOT NULL,
    "Plan" varchar(2000) NULL,
    "Version" integer NOT NULL DEFAULT 1 CHECK ("Version" >= 1),
    "AuthorEmail" varchar(200) NOT NULL,
    "CreatedAt" timestamptz NOT NULL DEFAULT now(),
    "UpdatedAt" timestamptz NOT NULL DEFAULT now()
);
CREATE TABLE IF NOT EXISTS waitlist_entries (
    "Id" uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    "PatientId" uuid NOT NULL REFERENCES patients("Id"),
    "DoctorId" uuid NOT NULL REFERENCES doctors("Id"),
    "PreferredDate" date NULL,
    "Note" varchar(500) NULL,
    "Status" varchar(24) NOT NULL DEFAULT 'Waiting'
        CHECK ("Status" IN ('Waiting','Offered','Accepted','Cancelled','Expired')),
    "OfferedSlotId" uuid NULL REFERENCES slots("Id"),
    "PromotedAppointmentId" uuid NULL REFERENCES appointments("Id"),
    "OfferExpiresAt" timestamptz NULL,
    "CreatedBy" varchar(200) NOT NULL DEFAULT '',
    "CreatedAt" timestamptz NOT NULL DEFAULT now(),
    "UpdatedAt" timestamptz NOT NULL DEFAULT now()
);
-- FIFO promotion scan: earliest Waiting entry per doctor.
CREATE INDEX IF NOT EXISTS ix_waitlist_doctor_status_created
    ON waitlist_entries ("DoctorId", "Status", "CreatedAt");
CREATE INDEX IF NOT EXISTS ix_waitlist_patient_status
    ON waitlist_entries ("PatientId", "Status");

