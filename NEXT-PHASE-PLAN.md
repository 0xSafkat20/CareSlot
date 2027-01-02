# CareSlot — Next Phase Plan & Guideline

> Status at analysis (2027-01-01): full MVP done — JWT auth + PBKDF2, RBAC
> (Admin/Receptionist/Doctor/Viewer; CanView/CanBook/AdminOnly policies),
> booking holds (10 min), DB exclusion constraint against doctor overlap,
> idempotent confirm, cancel, audit log, daily-load/doctor reports, reminder
> log (mock), week calendar with search/filter, Docker Compose, CI green.
> Synthetic data only. This plan is the next phase, in priority order.
> Workflow rule: test branch first, CI green, then merge to main.

## 0. Fixed in this pass — sign-out bug

**Root cause:** `App.tsx` started `session` as `null` on every page load and
computed `signedIn = session !== null || getToken() !== null`. After a
refresh you were signed in via the localStorage token while `session` stayed
`null`. Clicking Sign out removed the token and called `setSession(null)` —
no state change, so React skipped the re-render and the page never changed.

**Fix (frontend only):**
- `api/client.ts`: persist the whole session (`saveSession`/`getSession`/
  `clearSession`), restore it on load, reject expired sessions, clear legacy
  token-only storage, and fire `careslot:unauthorized` on any API 401.
- `App.tsx`: initialise state from `getSession()`, one `signOut()` that
  clears storage + state + tab, and auto sign-out on the 401 event.
- `LoginPage.tsx`: save the full session on login.
- Result: sign-out works after refresh, name/role chip survives refresh,
  expired tokens return you to login instead of showing broken pages.
- Verified: `npm run build` (tsc + vite) passes.

Manual check on your laptop: sign in → refresh page → Sign out → login page
appears immediately, no manual refresh. Sign in again → chip shows your role.

## 1. Security hardening (Week 1 — do first, recruiters ask)

| # | Task | Why / acceptance |
|---|------|------------------|
| 1.1 | Move JWT key + DB password out of `appsettings.json`/`docker-compose.yml` into env vars / `.env` (git-ignored), fail fast if missing in Production | Secrets in repo = instant red flag. Keep dev defaults only under `ASPNETCORE_ENVIRONMENT=Development` |
| 1.2 | Login rate limiting (`AddRateLimiter`, e.g. 5/min/IP) + generic error already done | Stops password guessing; test returns 429 |
| 1.3 | Short access token (15–30 min) + refresh-token rotation with revocation table, or document why not | Real logout invalidation; stolen token window shrinks |
| 1.4 | Security headers middleware: `X-Content-Type-Options`, `X-Frame-Options`/CSP, `Referrer-Policy`; HTTPS redirect outside dev | Cheap, visible in any security scan |
| 1.5 | Input validation on all DTOs (FluentValidation or DataAnnotations) + max page sizes | `take=100` caps exist on insights; enforce everywhere |
| 1.6 | CORS from configuration, not hardcoded localhost | Needed for deploy; no wildcard with credentials |
| 1.7 | Audit failed logins + sign-out events (actor, IP, time) | Healthcare audit story Therap/IQVIA care about |
| 1.8 | Frontend: stop pre-filling demo password in production build (env flag) | Demo convenience must not ship as a credential hint |

## 2. RBAC completion (Week 1–2)

- Permission-matrix integration tests: every endpoint × 4 roles → expected
  200/401/403 table. This is your strongest interview artefact. (Visit-note endpoints covered 2027-01-02; booking/insights matrix still TODO.)
- [x] Waitlist + reschedule done 2027-01-02: conflict-safe reschedule (audited, mock message), FIFO waitlist join/list/cancel, cancellation/reschedule offers freed slot to earliest matching entry as 10-minute hold, accept confirms idempotently, expired/declined offers promote next (lazy sweeper), Doctor own-only RBAC, migration 004, unit + integration tests, appointments-page UI.
- [x] Appointments list + search done 2027-01-02: `GET /api/appointments` (search name/phone, date/doctor/status filters, pagination, Doctor own-only, Viewer excluded) + frontend Appointments page reopening the visit-note editor; RBAC/filter/pagination tests (`AppointmentsListTests`).
- Doctor sees only own appointments; Viewer read-only enforced in UI
  (hide booking panel) **and** API (already CanBook).
- Admin user management page: create/disable users, reset password, role change — all audited.
- Frontend route guards per role (hide Audit/Reports tabs for Viewer if policy says so — decide and document).

## 3. Audit & reports upgrade (Week 2)

- Audit: filter by actor/entity/date, pagination, export CSV; show old→new diff view.
- [x] Visit notes with versioned history (every edit = new audit row) — done 2027-01-02: `VisitNote` entity + migration 003, CanViewNotes/CanWriteNotes policies (Viewer excluded, Doctor own-appointments only via `doctor_id` claim), history endpoint, RBAC permission-matrix tests (`VisitNoteRbacTests`). Frontend note editor done 2027-01-02 (`VisitNoteEditor` in booking panel on confirmed appointments: view/edit/history, loading/error/retry, role-aware read-only/no-access states; `npm run build` green).
- Reports: date-range picker, no-show rate, slot utilisation %, cancellation reasons; SQL in `database/reports.sql` kept in sync; add indexes proven by `EXPLAIN ANALYZE` notes in README.
- Data-quality guardrails: reject past bookings, duplicate patient phone warning, overlapping patient appointments.

## 4. Booking engine optimisation (Week 2–3)

- Reminder worker: background service sends due reminders with retry + exponential backoff + dead-letter log (mock channel first, real email later behind config).
- Hold-expiry sweeper job (release expired holds, audit each release).
- Concurrency test: parallel confirms on one slot → exactly one wins (prove the DB constraint); load smoke test numbers in README.
- Query optimisation: `AsNoTracking` on reads, projection DTOs, avoid N+1 in calendar query; cache doctor/speciality list (short TTL).
- Frontend: code-split tabs (`React.lazy`), keep bundle < 200 kB gzip, loading skeletons, error boundaries, optimistic cancel with rollback.

## 5. Quality & DevOps (Week 3)

- Tests: unit (BookingService), integration (WebApplicationFactory + Testcontainers PostgreSQL), one Playwright E2E: login → hold → confirm → audit row → sign out → login page (covers this bug forever).
- CI: build + test + frontend typecheck on test branch and main; coverage badge.
- Structured logging (Serilog) + `/health` deep check (DB ping); correlation IDs.
- Migrations: move from init SQL scripts to EF Core migrations (or keep SQL + version table — document the choice); seed stays synthetic.

## 6. Deploy & showcase (Week 3–4)

- Deploy demo: API + PostgreSQL (Render/Fly/Railway free tier) + frontend (Vercel/Netlify), env-based secrets, HTTPS, CORS locked to demo origin, demo accounts clearly labelled synthetic.
- README: architecture diagram, screenshots/GIF of booking + audit, run steps, test commands, honest status/roadmap, security section listing §1 items done.
- Pin decision: CareSlot is CV project #1 — pin it on GitHub once demo link is live.

## 7. Guideline — how to work each item

1. One item = one test-branch commit series; never mix security + UI in one PR.
2. Write the failing test first for auth/RBAC/booking rules.
3. Synthetic data only; never real patient data, never real secrets in git.
4. Update README + this plan checkbox in the same PR; CI green before merge to main.
5. After each week: 5-minute demo recording + one LinkedIn post draft (approval-gated) — proof, not claims.

## Success definition (end of phase)

Sign-out/refresh/401 all behave; permission-matrix tests green; secrets out of
repo; reminder retry + hold sweeper running; public demo link; README a
recruiter can verify in 3 minutes. That is the Therap/IQVIA interview story:
"auditability, RBAC, concurrency safety — tested, not just claimed."
