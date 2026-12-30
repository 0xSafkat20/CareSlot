-- CareSlot migration 001: JWT auth columns + DB concurrency guards.
-- Idempotent: safe to run on a database created from an earlier schema.sql.
-- Fresh installs do not need this; schema.sql already contains everything.
CREATE EXTENSION IF NOT EXISTS btree_gist;

ALTER TABLE users ADD COLUMN IF NOT EXISTS "PasswordHash" varchar(300) NOT NULL DEFAULT '';

-- Demo password for seeded users: CareSlotDemo123! (synthetic, local only).
UPDATE users SET "PasswordHash" = '100000.Y2FyZXNsb3QtZGVtby1zYWx0.aE1EjAbBt3M0QerbY/JXZ1BnlgEjt88Hp6OifOvA5uk='
WHERE "Email" IN ('admin@example.test','reception@example.test','doctor@example.test','viewer@example.test')
  AND "PasswordHash" = '';

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'excl_slots_doctor_overlap') THEN
        ALTER TABLE slots ADD CONSTRAINT excl_slots_doctor_overlap
            EXCLUDE USING gist ("DoctorId" WITH =,
                tstzrange("StartsAt", "EndsAt", '[)') WITH &&);
    END IF;
END $$;

CREATE UNIQUE INDEX IF NOT EXISTS ux_appointments_one_active_per_slot
    ON appointments ("SlotId") WHERE "Status" IN ('Held', 'Confirmed');
