# Seams

Seams is an attendance platform: departments hold attendance events, department officers display a session's QR code, and students scan it to record their attendance.

## Organization

**Department**:
The top-level organizational unit of the platform, registered by the Super Admin. Run by one department admin and staffed by department officers, it owns events and sessions. Students do not belong to departments; a department exists so its staff can stage events and track their own attendance.
_Avoid_: dept, section, org unit, school

## Roles

**Role**:
The single seat an account holds. Every account holds exactly one of Super Admin, department admin, department officer, student — roles never stack and never inherit.
_Avoid_: permission, group

**Super Admin**:
The platform's owner-operator and the only role above departments. Registers departments and their admins, manages user accounts and roles, approves student applications, and views all students. There is no school tier above or between departments.
_Avoid_: superadmin, CEO, school admin, admin, owner

**Department Admin**:
The administrator of one department. Creates the department's events and sessions, registers its department officers and removes them when they no longer serve, and reviews the department's attendance.
_Avoid_: department administrator, president, dept head

**Department Officer**:
A staff member of one department. The department officer's only capability is displaying that department's session QR codes and watching the live scan feed. An officer is never a student and holds no student record; when the officer no longer serves, the account is removed.
_Avoid_: officer (alone), attendance officer, scanner

**Student**:
An attendee who belongs to no department. Self-applies through signup and is approved by the Super Admin; sees the events of every department, and their attendance history groups by the department that staged each session.
_Avoid_: pupil, member, user

## Academics

**Program**:
An academic program managed by the Super Admin (e.g. BSIT, BSCS). Every Student belongs to at most one Program; a student record may have no Program on record. A Program is the student's course of study — not a Department, which owns events and has no students.
_Avoid_: course, major, department

**Year Level**:
A student's stage within their Program (e.g. 1st Year, 2nd Year), managed by the Super Admin. Every Student has at most one Year Level; a student record may have none.
_Avoid_: grade level, batch

## Attendance

**Event**:
An attendance-holding activity owned by one department, containing zero or more sessions. An Event has no schedule of its own and no temporal status; when it happens is determined entirely by its sessions. An event with no sessions yet is simply unscheduled, and students can already see it.
_Avoid_: activity, function

**Event targeting**:
The restriction of an Event's audience by Program and/or Year Level. An empty list in a dimension means all students in that dimension; a student matches only when both dimensions match, and a student with no value in a restricted dimension does not match. Targeting is independent of the owning Department.
_Avoid_: scope, filter, audience restriction

**Session**:
One occurrence of an event, whose rotating QR code students scan. A Session is held on a calendar date with a start and end time in Philippine Time, and only a Session can be upcoming, ongoing, or ended.
_Avoid_: attendance (the code's entity name for a session), meeting, time slot

**AttendanceRecord**:
A student's mark on one session, recorded by scanning the session's QR code.
_Avoid_: scan, log entry, attendance (alone)

**Session Absence**:
An ended Session that a targeted Student has no AttendanceRecord for.
_Avoid_: missed session, absent mark

**Total Absences**:
The count of a Student's Session Absences in one Event.
_Avoid_: absence count, total absent

**StudentApplication**:
A student's self-service request to join, with statuses unverified, pending, approved, and rejected. Approval creates the student's account.
_Avoid_: signup request, enrollment form, application (alone)

## Authentication

**Access token**:
A short-lived JWT bearer credential issued by a successful login. It identifies
the account, is sent in the `Authorization: Bearer <token>` header, and expires
after 15 minutes. It is renewed by a refresh token, not by signing in again. An
access token is not a refresh token and does not create a server session.

**Refresh token**:
An opaque, long-lived credential issued with each sign-in and each refresh. The
client presents it to `POST /api/auth/refresh` to obtain a new access token and
a new refresh token; each use rotates it, so only the latest value stays valid.
Seams stores only its hash. Presenting a rotated token after a 30-second grace
window revokes every refresh token of that account. It expires 7 days after its
last use and 30 days after sign-in, whichever comes first, and logout revokes it.
_Avoid_: session token, renewal token, long-lived token

**Authentication**:
The process of establishing that a request presents a valid access token for a
current account. Seams has one authentication scheme: JWT bearer. It does not
authenticate cookies, `seams.auth`, credentialed requests, or CSRF/XSRF tokens.

**Authorization**:
The process of deciding whether an authenticated account may perform an
operation. The database's current account status and current role are
authoritative for every protected request. A missing, invalid, expired, or
inactive/deleted account results in `401 Unauthorized`; an authenticated account
whose role is insufficient results in `403 Forbidden`.

**Server session**:
A server-maintained authenticated session. Seams does not use server sessions:
it keeps no cookie session and no session store. The only server-side state is
the refresh token row, which the access token does not depend on. Logout revokes
the caller's refresh token and returns `204 No Content`. The token-backed SPA
session is client-held state, not a server session.

_Avoid_: cookie session, ambient credential
