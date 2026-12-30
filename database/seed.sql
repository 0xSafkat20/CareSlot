-- Synthetic seed data only. No real people.
INSERT INTO doctors ("Id", "FullName", "Speciality") VALUES
  ('11111111-1111-1111-1111-111111111111', 'Dr Example Rahman', 'General Medicine'),
  ('22222222-2222-2222-2222-222222222222', 'Dr Sample Chowdhury', 'Paediatrics')
ON CONFLICT ("Id") DO NOTHING;

INSERT INTO patients ("Id", "FullName", "Phone") VALUES
  ('aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa', 'Example Patient One', '01000000001'),
  ('bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb', 'Example Patient Two', '01000000002')
ON CONFLICT ("Id") DO NOTHING;

INSERT INTO users ("Email", "DisplayName", "Role", "DoctorId") VALUES
  ('admin@example.test', 'Example Admin', 'Admin', NULL),
  ('reception@example.test', 'Example Receptionist', 'Receptionist', NULL),
  ('doctor@example.test', 'Dr Example Rahman', 'Doctor', '11111111-1111-1111-1111-111111111111'),
  ('viewer@example.test', 'Example Viewer', 'Viewer', NULL)
ON CONFLICT ("Email") DO NOTHING;

-- Tomorrow's clinic slots, generated relative to seed time.
INSERT INTO slots ("DoctorId", "StartsAt", "EndsAt")
SELECT d."Id",
       date_trunc('day', now()) + interval '1 day' + (n * interval '30 minutes') + interval '9 hours',
       date_trunc('day', now()) + interval '1 day' + (n * interval '30 minutes') + interval '9 hours 30 minutes'
FROM doctors d
CROSS JOIN generate_series(0, 7) AS n
WHERE NOT EXISTS (
  SELECT 1 FROM slots s
  WHERE s."DoctorId" = d."Id"
    AND s."StartsAt" = date_trunc('day', now()) + interval '1 day' + (n * interval '30 minutes') + interval '9 hours'
);
