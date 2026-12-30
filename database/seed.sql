-- Synthetic seed data only. No real people, doctors, or phone numbers.
INSERT INTO doctors ("Id", "FullName", "Speciality") VALUES
  ('11111111-1111-1111-1111-111111111111', 'Dr Example Rahman', 'General Medicine'),
  ('22222222-2222-2222-2222-222222222222', 'Dr Sample Chowdhury', 'Paediatrics'),
  ('33333333-3333-3333-3333-333333333333', 'Dr Demo Karim', 'Cardiology'),
  ('44444444-4444-4444-4444-444444444444', 'Dr Test Ahmed', 'Dermatology'),
  ('55555555-5555-5555-5555-555555555555', 'Dr Mock Islam', 'Orthopaedics'),
  ('66666666-6666-6666-6666-666666666666', 'Dr Placeholder Das', 'Gynaecology'),
  ('77777777-7777-7777-7777-777777777777', 'Dr Fixture Khan', 'Neurology'),
  ('88888888-8888-8888-8888-888888888888', 'Dr Synthetic Roy', 'Ophthalmology')
ON CONFLICT ("Id") DO NOTHING;

INSERT INTO patients ("Id", "FullName", "Phone", "DateOfBirth") VALUES
  ('aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa', 'Example Patient One', '01000000001', '1990-01-15'),
  ('bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb', 'Example Patient Two', '01000000002', '1985-06-20'),
  ('cccccccc-cccc-cccc-cccc-cccccccccccc', 'Demo Patient Three', '01000000003', '1978-03-10'),
  ('dddddddd-dddd-dddd-dddd-dddddddddddd', 'Demo Patient Four', '01000000004', '2001-11-02'),
  ('eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee', 'Sample Patient Five', '01000000005', '1969-07-25'),
  ('ffffffff-ffff-ffff-ffff-ffffffffffff', 'Sample Patient Six', '01000000006', '1995-09-30'),
  ('a1a1a1a1-a1a1-a1a1-a1a1-a1a1a1a1a1a1', 'Mock Patient Seven', '01000000007', '2010-04-18'),
  ('b2b2b2b2-b2b2-b2b2-b2b2-b2b2b2b2b2b2', 'Mock Patient Eight', '01000000008', '1982-12-05'),
  ('c3c3c3c3-c3c3-c3c3-c3c3-c3c3c3c3c3c3', 'Test Patient Nine', '01000000009', '1998-02-14'),
  ('d4d4d4d4-d4d4-d4d4-d4d4-d4d4d4d4d4d4', 'Test Patient Ten', '01000000010', '1975-08-08')
ON CONFLICT ("Id") DO NOTHING;

-- Demo password for every seeded user: CareSlotDemo123! (synthetic, local only).
-- Stored as PBKDF2-SHA256: iterations.base64(salt).base64(hash).
INSERT INTO users ("Email", "DisplayName", "PasswordHash", "Role", "DoctorId") VALUES
  ('admin@example.test', 'Example Admin', '100000.Y2FyZXNsb3QtZGVtby1zYWx0.aE1EjAbBt3M0QerbY/JXZ1BnlgEjt88Hp6OifOvA5uk=', 'Admin', NULL),
  ('reception@example.test', 'Example Receptionist', '100000.Y2FyZXNsb3QtZGVtby1zYWx0.aE1EjAbBt3M0QerbY/JXZ1BnlgEjt88Hp6OifOvA5uk=', 'Receptionist', NULL),
  ('doctor@example.test', 'Dr Example Rahman', '100000.Y2FyZXNsb3QtZGVtby1zYWx0.aE1EjAbBt3M0QerbY/JXZ1BnlgEjt88Hp6OifOvA5uk=', 'Doctor', '11111111-1111-1111-1111-111111111111'),
  ('viewer@example.test', 'Example Viewer', '100000.Y2FyZXNsb3QtZGVtby1zYWx0.aE1EjAbBt3M0QerbY/JXZ1BnlgEjt88Hp6OifOvA5uk=', 'Viewer', NULL)
ON CONFLICT ("Email") DO UPDATE SET "PasswordHash" = EXCLUDED."PasswordHash";

-- Next fourteen days of clinic slots, generated relative to seed time.
-- Morning session 09:00-13:00 and afternoon session 15:00-17:00 (UTC),
-- 30-minute slots, skipping Fridays. Re-running the seed adds nothing new.
INSERT INTO slots ("DoctorId", "StartsAt", "EndsAt")
SELECT d."Id", slot_start, slot_start + interval '30 minutes'
FROM doctors d
CROSS JOIN generate_series(1, 14) AS day_offset
CROSS JOIN (
  SELECT generate_series(0, 7) AS n, interval '9 hours' AS session_start
  UNION ALL
  SELECT generate_series(0, 3) AS n, interval '15 hours' AS session_start
) AS sessions
CROSS JOIN LATERAL (
  SELECT date_trunc('day', now()) + (day_offset * interval '1 day')
         + sessions.session_start + (sessions.n * interval '30 minutes') AS slot_start
) AS calc
WHERE EXTRACT(ISODOW FROM slot_start) <> 5
  AND NOT EXISTS (
    SELECT 1 FROM slots s
    WHERE s."DoctorId" = d."Id" AND s."StartsAt" = slot_start
  );
