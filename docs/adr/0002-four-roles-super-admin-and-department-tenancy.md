# Four roles, Super Admin, and department tenancy

**Status: accepted — supersedes ADR 0001**

Seams deletes the School tier entirely and collapses its five roles to four: `super_admin`, `department_admin`, `department_officer`, `student` (one role per account, no stacking). Super Admin is the union of the old CEO and school_admin seats minus everything School-shaped; Department becomes the top-level org unit; students remain department-less. We do this because the product operates as a single school: the School tier's only jobs — email-domain signup routing, per-school subscriptions, and the CEO/school_admin split — existed to serve multi-tenancy that no longer exists, and the split ladder forced two admin tiers to administer one school's students and departments.

## Considered Options

- **Keep School as a hidden singleton, just un-registerable.** Rejected: it keeps subscription, domain, and invitation machinery alive to administer exactly one tenant, and every reader must still ask which school a row belongs to.
- **Super Admin as a pure CEO rename.** Rejected: it does not match how the work is actually divided — student applications, student viewing, department registration, and account deactivation all belonged to school_admin, while school registration, subscriptions, and user/role management belonged to the CEO. The new seat is their union minus School.
- **Students belong to a department.** Rejected (as in ADR 0001): departments exist so their staff can stage events; a student receives every department's events, with history grouped by the staging department rather than by membership.
- **DepartmentOfficer as a convertible student account (promote/demote).** Rejected in favor of an invitational, standalone account: an officer is created by department-admin invitation, never holds a Student record, and is removed — not deactivated or demoted — when they stop serving.
- **Deactivate officers instead of removing them.** Rejected: an officer account owns no historical records, so a deactivated-but-restorable account is pure clutter in staff lists. Hard removal is accepted with its cost: no undo and no service audit trail.
- **Multiple creatable Super Admins.** Rejected: the seat stays a single seeded account that can never be created or assigned through the API or UI, mirroring the old fixed CEO seat.
- **Joined role strings (`superadmin`, `departmentofficer`).** Rejected: snake_case role strings and kebab-case URLs are the established convention, and `department_admin`/`student` already exist in that form — only two stored values change.

## Consequences

- Only two role strings change: `ceo` + `school_admin` → `super_admin`, and `officer` → `department_officer`. Frontend areas become `/super-admin/*` (home: Applicants), `/department-admin/*`, `/department-officer/*`, `/student/*`.
- School, SchoolEmailDomain, Subscription, and SchoolAdminInvitation are deleted along with every `SchoolId`. The subscription-status and school-active login gates disappear with them. Signup no longer infers a school from the email domain or restrict domains: any email may apply, OTP verification still gates the pending state, and Super Admin approval is the only admission gate.
- One creation door per role: Super Admin is seeded only; DepartmentAdmin is created only when a department is registered (atomically, as before); Department Officer only by its DepartmentAdmin's invitation; Student only by an approved application. Promotion of a student to officer, demotion back, direct student creation, and the alternate department-admin creation path are removed. An invite or department-admin email that collides with an existing account is refused — never silently converted.
- Lifecycles are per role, by what the account owns: students and department admins are deactivated only (Super Admin may deactivate any account except itself; department admins deactivate nobody); departments deactivate rather than delete, and deletion stays refused while users or events exist; department officers are hard-removed by their own DepartmentAdmin or by Super Admin — the row and role are gone, the email is reusable, and no Student record ever attaches. A person who is both student and officer therefore holds two accounts on two emails.
- ADR 0001's "CEO holds no operational access" principle ends: Super Admin sees students and applications by design.
- No data migration: the current database is disposable dev data and is reset fresh, as in ADR 0001. The seeder seeds the four roles plus the single Super Admin account.
