# Design notes

## Hold then confirm
A hold is a short-lived reservation (10 minutes). Confirmation requires an idempotency key so network retries cannot create duplicate appointments. Expired holds are released lazily on the next booking attempt for that doctor and can also be swept by a background job later.

## Conflict rule
Slots are half-open intervals `[start, end)`. Two appointments conflict when `existing.start < new.end && new.start < existing.end`. Back-to-back appointments therefore do not conflict.

## Concurrency
The service checks conflicts before inserting; under real concurrency the database must be the final guard. Planned hardening: a PostgreSQL exclusion constraint over doctor and time range for active appointments, plus serialisable transactions on hold/confirm. The unique idempotency index already exists in the schema.

## Roles
Admin manages everything, Receptionist books and cancels, Doctor views own schedule, Viewer is read-only. Policies are declared in the API; JWT issuing is the next milestone.

## Data honesty
All seed data is synthetic. This is a portfolio scheduling system, not a medical product.
