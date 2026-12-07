# Five-tier roles, school/department org model, and school-level subscriptions

**Status: superseded by ADR 0002**

Seams replaces its flat four-role model with a five-seat ladder (ceo, school_admin, department_admin, officer, student — one role per account, no stacking), adds a School → Department organization tree in which students belong to a school and never to a department, and adds one status-only subscription per school maintained by the CEO. The ladder replaces the committed `superadmin`/`admin` vocabulary rather than coexisting with it, because two overlapping admin tiers would fight the one-role-per-user invariant the app already enforces.

## Considered Options

- **Add the new seats alongside the existing four roles.** Rejected: two "admin" tiers, and the one-role-per-user invariant gives no clean way to hold both.
- **Keep the working-tree names `headmaster`/`president`** (already present in both repos' code). Rejected in favor of the earlier agreed vocabulary `school_admin`/`department_admin`: the rename happens once, before the org work, rather than after ~40 sites have calcified.
- **Subscriptions per user or per department.** Rejected: the CEO maintains statuses by hand (no payment provider), and per-user or per-department records multiply that manual work for no current benefit.
- **Students belong to a department.** Rejected: departments exist so their staff can stage events and track their own attendance; a student should receive every event their school's departments stage, with their history grouped by the staging department.
- **Scheduled subscription expiry / plan tiers.** Rejected: status-only bookkeeping (active / trial / past_due / suspended) covers the current operation; plans and amounts would be a second product.

## Consequences

- Both repos rename `headmaster` → `school_admin` and `president` → `department_admin`; route URLs go kebab-case (`/school-admin/*`), role strings stay snake_case.
- The per-school email domain replaces the hardcoded `dmc.edu.ph` validation; the school is inferred from the applicant's email domain at signup, and allowed domains are unique across schools.
- The officer's surface narrows to session QR display and scan-feed reads (record create/update endpoints close); the CEO's operational read endpoints close.
- Departments are removable only by deactivation — removal is refused while the department holds an admin, officers, or events; officers do not transfer between departments.
- School registration creates the school, its subscription (active), and the school admin's invitation atomically; invitations are single-use, 7-day expiry, accepted on an SPA page where the invitee sets a password.
- No data migration: the database is reset fresh, and the seeder seeds the five roles plus the single CEO account.
- Reports beyond the existing department attendance page are explicitly deferred.