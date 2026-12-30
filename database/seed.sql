-- Synthetic seed data only. No real people.
INSERT INTO doctors ("Id", "FullName", "Speciality") VALUES
  ('11111111-1111-1111-1111-111111111111', 'Dr Example Rahman', 'General Medicine'),
  ('22222222-2222-2222-2222-222222222222', 'Dr Sample Chowdhury', 'Paediatrics')
ON CONFLICT ("Id") DO NOTHING;

INSERT INTO patients ("Id", "FullName", "Phone") VALUES
  ('aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa', 'Example Patient One', '01000000001'),
  ('bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb', 'Example Patient Two', '01000000002')
ON CONFLICT ("Id") DO NOTHING;

-- Demo password for every seeded user: CareSlotDemo123! (synthetic, local only).
-- Stored as PBKDF2-SHA256: iterations.base64(salt).base64(hash).
INSERT INTO users ("Email", "DisplayName", "PasswordHash", "Role", "DoctorId") VALUES
  ('admin@example.test', 'Example Admin', '100000.Y2FyZXNsb3QtZGVtby1zYWx0.aE1EjAbBt3M0QerbY/JXZ1BnlgEjt88Hp6OifOvA5uk=', 'Admin', NULL),
  ('reception@example.test', 'Example Receptionist', '100000.Y2FyZXNsb3QtZGVtby1zYWx0.aE1EjAbBt3M0QerbY/JXZ1BnlgEjt88Hp6OifOvA5uk=', 'Receptionist', NULL),
  ('doctor@example.test', 'Dr Example Rahman', '100000.Y2FyZXNsb3QtZGVtby1zYWx0.aE1EjAbBt3M0QerbY/JXZ1BnlgEjt88Hp6OifOvA5uk=', 'Doctor', '11111111-1111-1111-1111-111111111111'),
  ('viewer@example.test', 'Example Viewer', '100000.Y2FyZXNsb3QtZGVtby1zYWx0.aE1EjAbBt3M0QerbY/JXZ1BnlgEjt88Hp6OifOvA5uk=', 'Viewer', NULL)
ON CONFLICT ("Email") DO UPDATE SET "PasswordHash" = EXCLUDED."PasswordHash";

-- Next seven days of clinic slots, generated relative to seed time.
INSERT INTO slots ("DoctorId", "StartsAt", "EndsAt")
SELECT d."Id",
       date_trunc('day', now()) + (day_offset * interval '1 day') + (n * interval '30 minutes') + interval '9 hours',
       date_trunc('day', now()) + (day_offset * interval '1 day') + (n * interval '30 minutes') + interval '9 hours 30 minutes'
FROM doctors d
CROSS JOIN generate_series(0, 7) AS n
CROSS JOIN generate_series(1, 7) AS day_offset
WHERE NOT EXISTS (
  SELECT 1 FROM slots s
  WHERE s."DoctorId" = d."Id"
    AND s."StartsAt" = date_trunc('day', now()) + (day_offset * interval '1 day') + (n * interval '30 minutes') + interval '9 hours'
);
