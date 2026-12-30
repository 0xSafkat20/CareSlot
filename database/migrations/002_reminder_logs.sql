-- CareSlot migration 002: mock confirmation/reminder message log.
-- Idempotent: safe to run on a database created from an earlier schema.sql.
-- Fresh installs do not need this; schema.sql already contains the table.
-- No real SMS/email is sent; rows are queued mock messages for inspection.
CREATE TABLE IF NOT EXISTS reminder_logs (
    "Id" uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    "AppointmentId" uuid NOT NULL REFERENCES appointments("Id"),
    "Channel" varchar(32) NOT NULL DEFAULT 'MockSms',
    "Kind" varchar(32) NOT NULL CHECK ("Kind" IN ('Confirmation','Reminder','Cancellation')),
    "Recipient" varchar(64) NOT NULL,
    "Message" varchar(500) NOT NULL,
    "Status" varchar(32) NOT NULL DEFAULT 'QueuedMock',
    "ScheduledFor" timestamptz NOT NULL,
    "CreatedAt" timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_reminder_logs_appointment_time
    ON reminder_logs ("AppointmentId", "CreatedAt");
CREATE INDEX IF NOT EXISTS ix_reminder_logs_scheduled ON reminder_logs ("ScheduledFor");
