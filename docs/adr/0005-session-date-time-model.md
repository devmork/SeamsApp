# Session Date/Time Model: Philippine Wall Clock, Session-Only Schedule

**Status: accepted**

## Context

Events carried `StartDate`/`EndDate` (date-only) while sessions redundantly
carried a full `Date` plus full-datetime `StartTime`/`EndTime`. The SPA sent
naive local wall-clock strings with no offset, and the backend compared them
against the **server machine's** local clock. On a host configured for a
different timezone than the users (e.g. UTC vs. Philippine Time, UTC+8), every
session shifted by hours: officers could display a QR the backend then
rejected as "not open yet", and student portals showed ongoing sessions as
upcoming. QR generation also ignored the session window entirely, so the two
surfaces disagreed by design. Spec #69's rules layered on top of this model
(inclusive event end date guarding session creation; ended events hidden from
officer selectors) depended on the event dates this refactor removes.

## Decision

- **Events have no dates and no temporal status.** `Event.StartDate` and
  `Event.EndDate` are dropped. An event is a container owned by a department;
  everything temporal lives on its sessions.
- **A session carries a calendar `Date` (`DateOnly`) plus start/end
  times-of-day (`TimeOnly`)**, all Philippine Time (Asia/Manila) wall-clock
  values. The backend converts them to UTC instants
  (`Utilities/SessionTimeUtility.cs`) for every status and scan comparison, so
  results never depend on the server OS timezone or the viewing device's
  timezone. End time must be after start time on the same date; there are no
  overnight sessions.
- **Student status and scans share one window**: upcoming before the session
  start instant, ongoing from start (inclusive) to end (exclusive), ended at
  or after end. A recorded attendance stays Present after the session ends.
  Students still see events in every temporal state; ended sessions without a
  record read as Absent.
- **QR display follows the scan window.** `GET /api/attendance/{id}/qr` only
  issues a code while the session is ongoing (404 otherwise). The officer
  page lists all active events and all not-yet-ended sessions; an upcoming
  selected session shows "Starts at …" with no QR instead of a code that
  scanning would refuse.
- **No temporal guard on session creation.** With no event end date, the
  spec #69 guard ("no new sessions after the event end date") is removed;
  department admins may add or edit sessions on any date. This supersedes
  that portion of #69 and the ended-event hiding portion of SeamsWeb #97.
- **API formats**: `date` is `"yyyy-MM-dd"`, `startTime`/`endTime` are
  `"HH:mm"` on requests and `"HH:mm:ss"` on responses. The SPA formats these
  values as written and builds comparison instants with a fixed `+08:00`
  offset.

## Consequences

- Student status, QR issuance, and scans agree everywhere, on any host
  timezone. The previous off-by-hours failures cannot recur from clock
  configuration.
- Existing rows migrate cleanly: SQL Server converts the stored naive
  `datetime2` values to `date`/`time` keeping the wall-clock components,
  which were always Philippine Time as sent by the SPA.
- Deploy is coordinated: apply the `SessionDateTimeModel` migration and the
  backend together with the matching SPA, since the session payload contract
  changed on both sides. Admins must apply the migration to existing
  databases with `dotnet ef database update` (startup does not migrate).
- Events gain no schedule display; admin and student lists show sessions and
  their marks only.

## Alternatives Considered

- **Keep event dates, fix only the timezone** (interpret naive values in
  Asia/Manila server-side): rejected — the redundant event/session temporal
  state is what let the surfaces disagree in the first place.
- **Full UTC instants for event and session start/end** (drop the session
  `Date`, `datetime-local` event ranges): rejected — date-plus-time-of-day is
  how staff actually schedule sessions, and dated events added a second,
  conflicting source of truth.
- **Each user's browser timezone as authority**: rejected — the same session
  would be ongoing for one officer and upcoming for a student elsewhere.

## Related

- ADR 0002: Four-role doors and lifecycles
- SeamsApp spec #69 (event/session lifecycle); its end-date guard and
  SeamsWeb #97's ended-event selector hiding are superseded by this ADR
- Migration `SessionDateTimeModel`
