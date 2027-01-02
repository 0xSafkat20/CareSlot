-- CareSlot migration 003: visit notes with versioned audit history.
-- Idempotent; safe to run on an existing database. Synthetic data only.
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
