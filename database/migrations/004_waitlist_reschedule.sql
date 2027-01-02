-- CareSlot migration 004: waitlist with offer holds + reschedule messages.
-- Idempotent; safe to run on an existing database. Synthetic data only.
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

-- Reschedule and waitlist-offer mock messages join reminder_logs.
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'reminder_logs_Kind_check') THEN
        ALTER TABLE reminder_logs DROP CONSTRAINT "reminder_logs_Kind_check";
    END IF;
    ALTER TABLE reminder_logs ADD CONSTRAINT "reminder_logs_Kind_check"
        CHECK ("Kind" IN ('Confirmation','Reminder','Cancellation','Reschedule','WaitlistOffer'));
EXCEPTION WHEN duplicate_object THEN NULL;
END $$;
