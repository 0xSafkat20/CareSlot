# CareSlot

Two receptionists, one last doctor slot, two phone calls at the same moment. CareSlot is a healthcare appointment scheduling system built around that exact race: a slot can be held for ten minutes, confirmed idempotently, and never double-promised under concurrent requests.

Clinics and care homes still juggle appointments, caregiver shifts, and patient records across notebooks and phone calls. CareSlot replaces the notebook with conflict-safe slot holds, role-based access, and an audit trail that records who changed what, when, and from which previous value.

> Portfolio project with synthetic data only. No real patients, not a medical product, and not for clinical use.

## Why this is different

Most booking demos check availability and then insert, leaving a gap where two requests both pass the check. CareSlot treats the hold itself as the reservation:

- A hold expires after **10 minutes** and releases the slot automatically.
- Confirmation carries an **idempotency key**, so a retried request returns the original appointment instead of creating a duplicate.
- Interval overlap is checked as `[start, end)` ranges, so back-to-back appointments are allowed while true overlaps are rejected.
- Every state change writes an **audit entry** with actor, timestamp, and old/new values.

## Implemented so far (about half of the planned MVP)

- Domain model for patients, doctors, slots, appointments, users, roles, and audit entries.
- Core booking service with real logic: interval-conflict detection, expiring holds, idempotent confirmation, cancellation, and lazy expiry of stale holds.
- ASP.NET Core API surface for slot search, hold, confirm, and cancel, with role policies for Admin, Receptionist, Doctor, and Viewer.
- EF Core `DbContext` with PostgreSQL mappings, unique idempotency index, and overlap-friendly indexes.
- PostgreSQL schema, synthetic seed data, and reporting queries (daily load, no-shows, doctor utilisation).
- React + TypeScript frontend scaffold: calendar day view, booking panel, and conflict/error states wired to the API client.
- Docker Compose for PostgreSQL plus API, GitHub Actions CI for backend build/test and frontend typecheck.
- xUnit test skeleton covering overlap rules, hold expiry, idempotent confirm, and concurrent hold attempts against the service layer.

## Roadmap (next half)

1. Authentication issuing JWTs and wiring the seeded users to real sign-in.
2. EF Core migrations generated and verified against a live PostgreSQL instance.
3. Full calendar week/month views, doctor shift templates, and recurring slots.
4. Audit-log viewer and report pages in the frontend.
5. Optional AI-assisted daily schedule summary, clearly labelled and human-approved, with a non-AI fallback.
6. API integration tests with a test database, screenshots, and a hosted demo.

## Architecture

```mermaid
flowchart LR
    UI[React + TypeScript<br/>calendar and booking] -->|REST JSON| API[ASP.NET Core API<br/>controllers and policies]
    API --> SVC[Booking service<br/>holds, expiry, idempotency]
    SVC --> REPO[Repository abstraction]
    REPO --> EF[EF Core DbContext]
    EF --> PG[(PostgreSQL<br/>slots, appointments, audit)]
    SVC --> AUDIT[Audit writer]
    AUDIT --> PG
    CI[GitHub Actions] --> API
    CI --> UI
```

## Tech stack

C# / ASP.NET Core, EF Core, PostgreSQL, React, TypeScript, Vite, Docker Compose, xUnit, GitHub Actions.

## How to run

Database and API with Docker:

```bash
docker compose up --build
```

The API listens on `http://localhost:8080` and PostgreSQL on `localhost:5432`. Apply `database/schema.sql` then `database/seed.sql` to a fresh database, or let EF Core create the schema once migrations are generated.

Frontend:

```bash
cd frontend
npm install
npm run dev
```

Backend tests (requires the .NET SDK):

```bash
dotnet test backend/CareSlot.Tests
```

## Project layout

```text
backend/CareSlot.Api    API, domain, services, EF Core data layer
backend/CareSlot.Tests  xUnit tests for booking rules
database                PostgreSQL schema, seed, reporting queries
frontend                React + TypeScript calendar and booking UI
docs                    Design notes and decisions
```

## Status

In progress, roughly half of the planned MVP: the booking core, API shape, schema, and UI scaffold are in place; authentication, verified migrations, reporting pages, and a hosted demo are next.
