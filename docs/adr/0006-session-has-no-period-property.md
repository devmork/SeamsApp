# Sessions Carry No Period-of-Day Property

**Status: accepted**

## Context

Sessions carried a `Session` string property holding a period of day
(Morning / Afternoon / Evening). It was display-only: nothing filtered,
grouped, sorted, or validated on it, yet it was required by the session
dialog on every session form and rendered as a duplicate badge beside the
title and times.
Admins already name sessions by title ("Day 1 Morning", "Morning
Registration"), and the session's calendar `Date` plus start/end times say
the same thing. Worse, the property was named `Session` while **Session** in
the domain language is the occurrence itself — one word meant two concepts.

## Decision

- **Sessions carry no period-of-day property.** The `Session` property is
  removed from the model, the API contracts (session create/update, session
  responses, QR response, student attendance-history payloads), and the
  database. Migration `RemoveSessionPeriod` drops the column only.
- **Period is Session Title free text only.** Admins convey the day and
  period in the title ("Day 1 Morning Registration"); titles stay free-form
  with no enforced pattern, and the system never parses period or day
  meaning out of them. The calendar `Date` remains the schedule truth.
- **Log Type is separate operational state and stays.** Sign In / Sign Out
  remains a stored choice, remains required in the dialog, and the UI
  branches on it; this decision does not alter its values, storage, or
  display.
- **Existing period values are dropped, not migrated.** The column drop
  discards stored period values without rewriting any title; existing
  titles, dates, times, and Log Types are untouched.
- **The name collision resolves by deletion.** **Session** means only the
  occurrence, per the glossary (unchanged). No code renames accompany this
  change.

## Consequences

- Session creation asks only for information the system uses; no field
  that the dialog required but the system did not use blocks submission.
- Title, date, and times already shown at every display site carry the
  period information (a 9:00 AM start reads as morning), so dropping the
  value loses no usable information.
- Historical period values are unrecoverable after the migration applies;
  this is accepted by design.
- Deploy is coordinated: backend and frontend land together (backend
  first), and admins apply `RemoveSessionPeriod` with
  `dotnet ef database update` (startup does not migrate).
- The temporal model from ADR 0005 is unchanged: date/start/end times in
  Philippine Time, QR windows, and Event targeting are untouched.

## Alternatives Considered

- **Keep the property, rename it to `Period`**: rejected — renaming fixes
  the collision but keeps a display-only field that the dialog required
  and that duplicates the title and times.
- **Migrate existing period values into titles**: rejected — it would
  silently rewrite admin-authored titles, appending values the admin may
  already have expressed differently.
- **Parse period/day meaning from titles**: rejected — titles stay free
  text; "Day 1" is event-relative admin naming with no system meaning.

## Related

- ADR 0005: Session Date/Time Model
- SeamsApp spec #78 (remove the Session period property)
- Migration `RemoveSessionPeriod`
