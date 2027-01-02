# CareSlot

Two receptionists, one last doctor slot, two phone calls at the same moment. CareSlot is a healthcare appointment scheduling system built around that exact race: a slot can be held for ten minutes, confirmed idempotently, and never double-promised under concurrent requests.

Clinics and care homes still juggle appointments, caregiver shifts, and patient records across notebooks and phone calls. CareSlot replaces the notebook with conflict-safe slot holds, role-based access, and an audit trail that records who changed what, when, and from which previous value.

> Portfolio project with synthetic data only. No real patients, not a medical product, and not for clinical use.

## Why this is different

Most booking demos check availability and then insert, leaving a gap where two requests both pass the check. CareSlot treats the hold itself as the reservation, and defends it at three layers:

- Service layer: interval overlap checked as `[start, end)` ranges, so back-to-back appointments are allowed while true overlaps are rejected; holds expire after **10 minutes** and release automatically.
- Idempotency: confirmation carries a key, so a retried request returns the original appointment instead of creating a duplicate.
- Database layer: a PostgreSQL exclusion constraint forbids overlapping slots for one doctor, and a partial unique index allows at most one active (held or confirmed) appointment per slot, even if two API instances race.
- Every state change writes an **audit entry** with actor, timestamp, and old/new values, viewable in the frontend.

## Implemented

- JWT authentication with PBKDF2-SHA256 hashed passwords and seeded demo users for Admin, Receptionist, Doctor, and Viewer roles; role policies gate viewing versus booking.
- Core booking service: interval-conflict detection, expiring holds, idempotent confirmation, cancellation, lazy expiry of stale holds.
- ASP.NET Core API: login, slot search, hold/confirm/cancel, audit trail, mock confirmation/reminder message log, daily-load and doctor summary reports.
- Visit notes: one structured note (summary + plan) per confirmed/completed appointment, versioned — every edit increments the version and writes an audit entry with old/new values (`GET/PUT /api/appointments/{id}/visit-note`, `GET .../visit-note/history`). RBAC: Admin/Receptionist/Doctor may read, Viewer may not; only Admin and the appointment's own Doctor may write (doctor identity via `doctor_id` JWT claim). Permission-matrix integration tests cover anonymous/Viewer/Receptionist/Doctor-own/Doctor-other/Admin.
- Booking messages (mock only, nothing is really sent): confirming queues a confirmation immediately and a reminder scheduled 24 hours before the slot in `reminder_logs`; cancelling a confirmed appointment queues a cancellation notice. Idempotent confirm retries do not duplicate messages. A real SMS/email provider can replace the mock channel later.
- EF Core `DbContext` with PostgreSQL mappings, unique idempotency index, and overlap-friendly indexes; `database/schema.sql` for fresh installs and `database/migrations/001_auth_and_concurrency.sql`, `002_reminder_logs.sql`, and `003_visit_notes.sql`, and `004_waitlist_reschedule.sql` as idempotent upgrades for older databases.
- Waitlist + reschedule: `POST /api/appointments/{id}/reschedule` moves a confirmed appointment conflict-safely (same overlap check + DB guard, audited old→new, mock reschedule message). Cancelling or rescheduling away offers the freed slot to the earliest matching waitlist entry (same doctor, preferred date matches or unset) as a 10-minute hold (`GET/POST /api/waitlist`, `POST /api/waitlist/{id}/accept|cancel`); expired/declined offers promote the next patient (lazy sweeper on waitlist reads). RBAC: Admin/Receptionist manage all, Doctor own-only, Viewer excluded. Appointments page has the waitlist queue (join/accept/remove) and reschedule/cancel actions naming who was offered the slot.
- Appointments list + search (`GET /api/appointments`, `GET /api/appointments/doctors`): search patient name/phone, filter by date/doctor/status, paginated (pageSize clamped 1–100), each row shows visit-note version. RBAC: Admin/Receptionist see all, Doctor is always scoped to own appointments, Viewer excluded (patient contact data). Integration tests cover anonymous/Viewer/Doctor-scoping/search/filters/pagination.
- React + TypeScript frontend: sign-in, week calendar with previous/next navigation, doctor/speciality search, speciality filter and jump-to-date, booking panel with conflict states, visit-note editor on confirmed appointments (view/edit/version history, role-aware: Admin/own-Doctor write, Receptionist read-only, Viewer no access), appointments page (search/filter/pagination, reopen visit note, reschedule/cancel, waitlist queue), reminders page, audit page, and reports page.
- Docker Compose for PostgreSQL (schema and seed auto-applied) plus API; GitHub Actions CI for backend build/test and frontend typecheck/build.
- xUnit unit tests for booking rules plus API integration tests through `WebApplicationFactory` covering login, authorization, hold/confirm idempotency, audit, and reports.

## Demo accounts (synthetic, local only)

| Email | Role | Password |
| --- | --- | --- |
| admin@example.test | Admin | CareSlotDemo123! |
| reception@example.test | Receptionist | CareSlotDemo123! |
| doctor@example.test | Doctor | CareSlotDemo123! |
| viewer@example.test | Viewer | CareSlotDemo123! |

## Architecture

```mermaid
flowchart LR
    UI[React + TypeScript<br/>week calendar, search, reminders, audit, reports] -->|REST JSON + JWT| API[ASP.NET Core API<br/>auth, policies, controllers]
    API --> SVC[Booking service<br/>holds, expiry, idempotency]
    SVC --> EF[EF Core DbContext]
    EF --> PG[(PostgreSQL<br/>exclusion constraint, audit)]
    CI[GitHub Actions] --> API
    CI --> UI
```

## Tech stack

C# / ASP.NET Core, JWT bearer auth, EF Core, PostgreSQL, React, TypeScript, Vite, Docker Compose, xUnit, GitHub Actions.

## Run on a Windows laptop

Install first: Docker Desktop, .NET 8 SDK, Node.js 22 LTS, Git.

```powershell
git clone https://github.com/0xSafkat20/CareSlot.git
cd CareSlot
docker compose up --build -d
```

Wait until the API is healthy, then check `http://localhost:8080/health` in a browser. The database schema and synthetic seed (including demo users and fourteen days of slots) are applied automatically on first start. To reset everything: `docker compose down -v`, then `docker compose up --build -d` again.

Frontend, in a second terminal:

```powershell
cd CareSlot\frontend
npm install
npm run dev
```

Open `http://localhost:5173` and sign in with a demo account above.

Backend tests:

```powershell
dotnet test backend\CareSlot.Tests
```

Without Docker, run PostgreSQL locally, apply `database\schema.sql` then `database\seed.sql`, set `Jwt__Key` to a long random value, and run `dotnet run --project backend\CareSlot.Api`.

## Project layout

```text
backend/CareSlot.Api    API, JWT auth, domain, services, EF Core data layer
backend/CareSlot.Tests  xUnit unit and API integration tests
database                PostgreSQL schema, seed, reports, migrations
frontend                React + TypeScript week calendar, search, reminders, audit, reports UI
docs                    Design notes and decisions
```

## Status and next steps

Complete planned MVP plus richer synthetic seed (8 doctors across 8 specialities, 10 patients, 14 days of morning/afternoon slots skipping Fridays), doctor/speciality search with date filter, and a mock confirmation/reminder log. Authentication, booking core with database-level concurrency guards, week calendar, reminders, audit and reports pages, and integration tests are in place. Possible next steps: doctor shift templates with recurring slots, patient management screens, screenshots and a hosted demo, and an optional clearly-labelled AI daily summary with a non-AI fallback.
