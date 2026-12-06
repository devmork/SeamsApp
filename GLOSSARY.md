# Seams

Seams is a school attendance platform: schools hold attendance events, officers display a session's QR code, and students scan it to record their attendance.

## Organization

**School**:
The organization unit of the platform, registered by the CEO. Holds one subscription and contains departments.
_Avoid_: institution, tenant, org

**Department**:
An event-owning unit inside one school, run by one department admin and staffed by officers. Students do not belong to departments; a department exists so its staff can stage events and track their own attendance.
_Avoid_: dept, section, org unit

## Roles

**Role**:
The single seat an account holds. Every account holds exactly one of CEO, school admin, department admin, officer, student — roles never stack and never inherit.
_Avoid_: permission, group

**CEO**:
The platform's owner-operator. Registers schools, invites their headmasters, and maintains each school's subscription. Holds no school, department, event, or attendance access.
_Avoid_: superadmin, owner, admin

**School Admin**:
The administrator of one school. Registers the school's departments and their admins, and approves the school's student applications.
_Avoid_: school administrator, principal, headmaster, admin

**Department Admin**:
The administrator of one department. Creates the department's events and sessions, registers its officers, and reviews the department's attendance.
_Avoid_: department administrator, president, dept head

**Officer**:
A staff member of one department. The officer's only capability is displaying that department's session QR codes and watching the live scan feed.
_Avoid_: department officer, attendance officer, scanner

**Student**:
An attendee of one school. Self-applies through signup and is approved by the school admin; sees the events of every department in their school, and their attendance history groups by the department that staged each session.
_Avoid_: pupil, member, user

## Subscriptions

**Subscription**:
The billing record of one school, held as a status the CEO maintains by hand. Statuses are active, trial, past_due, and suspended.
_Avoid_: plan, billing account, seat

**Suspended**:
The subscription status that bars every account of a school from logging in.
_Avoid_: disabled, banned, expired

## Attendance

**Event**:
An attendance-holding activity owned by one department, containing one or more sessions.
_Avoid_: activity, function

**Session**:
One occurrence of an event, whose rotating QR code students scan.
_Avoid_: attendance (the code's entity name for a session), meeting, time slot

**AttendanceRecord**:
A student's mark on one session, recorded by scanning the session's QR code.
_Avoid_: scan, log entry, attendance (alone)

**StudentApplication**:
A student's self-service request to join, with statuses unverified, pending, approved, and rejected. Approval creates the student's account.
_Avoid_: signup request, enrollment form, application (alone)