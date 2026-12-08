# AGENTS.md — SEAMS API

ASP.NET Core 8 Web API (`net8.0`), single project. Entry point `Program.cs`. Integration tests live in `SeamsApp.Tests/` (`dotnet test SeamsApp.Tests`); no CI workflows, no task runner.

## Commands

- `dotnet restore` → `dotnet build` → `dotnet run`. Swagger is enabled in all environments at `/swagger`. Launch profiles: `http` = `http://localhost:5035`, `https` = `https://localhost:7122` + `http://localhost:5035`.
- EF Core is a **local tool**: run `dotnet tool restore` before `dotnet ef migrations add <Name>` / `dotnet ef database update`. `.config/dotnet-tools.json` pins `dotnet-ef` 10.0.9 while the EF Core packages are 9.0.17.
- Smoke test: `POST /api/auth/login` with the seeded super admin returns `{userId, email, role, accessToken, expiresAt}`; send `accessToken` as `Authorization: Bearer <token>` (paste it into Swagger's Authorize dialog to try it there). Use `GET /api/auth/me` to verify the token and `POST /api/auth/logout` (204, no body) to discard it client-side. There is no refresh flow: when the 15-minute token expires, sign in again. Clients must use the `Authorization: Bearer` header with `credentials: omit` — no cookies are issued or accepted.

## Configuration (fresh-clone gotcha)

- All three `appsettings*.json` files are gitignored. They exist in this working tree but **a fresh clone has none**. Required keys: `ConnectionStrings:DefaultConnection`, `Resend:ApiToken`, `Resend:FromEmail`, `Jwt:Issuer`, `Jwt:Audience`, and `Jwt:Key` (32+ UTF-8 bytes — startup fails fast otherwise); `Jwt:AccessTokenMinutes` defaults to 15. `AttendanceQr:SigningKey` is optional and falls back to `Jwt:Key`, but production should set a separate QR secret. There are no refresh-token settings or endpoints: the access token expires after `Jwt:AccessTokenMinutes` (default 15) and the client signs in again.
- `UserSecretsId` is set in `SeamsApp.csproj`; use `dotnet user-secrets set "AttendanceQr:SigningKey" "..."` etc. for local values. Never commit real keys.
- DB is SQL Server. `Program.cs` calls `IdentitySeeder.SeedAsync` at startup inside a try/catch — a seed/DB failure is only **logged** in Development; outside Development it is rethrown. `Seeders/RoleSeeder.cs` seeds the `super_admin`, `department_admin`, `department_officer`, and `student` roles; `IdentitySeeder` then seeds the single super admin account from `Seed:superAdminEmail` / `Seed:superAdminPassword` (hardcoded defaults in `IdentitySeeder.cs`). A configured password must satisfy the Identity policy in `Program.cs` (8+ chars, upper, lower, digit, non-alphanumeric).

## Architecture / conventions

- Flow: Controller → `I*Service` → `*Service` → `SeamsDbContext` directly. Interfaces and implementations live under `Interfaces/Services/Commands/` and `Services/Commands/`. There is no repository layer, and `SeamsApp.csproj` explicitly excludes `Interfaces/Repositories/**` from compilation — don't put code there.
- DI: `Program.cs` uses Scrutor to register **every class whose name ends in `Service`** as scoped against its implemented interfaces. New services must follow that suffix or be registered manually. The `*ServiceAttribute` classes in `Utilities/` are dead code, not a registration mechanism.
- `Student` and `Attendance` files are in `Models/` but declare namespace `SeamsApp.Models.Base`; the other entities use `SeamsApp.Models`. Most files import both.
- Auth is ASP.NET Core Identity under a single JWT bearer scheme (`AddJwtBearer` is the default/authenticate/challenge scheme); sign-in issues a bearer access token (HS256, 15 min default) sent via the `Authorization: Bearer` header. `Program.cs` loads `JwtOptions` from `Jwt:*` (`Issuer`, `Audience`, `Key` ≥ 32 UTF-8 bytes, optional `AccessTokenMinutes`) eagerly and registers it as a singleton — startup **fails fast** when the issuer/audience is missing or `Jwt:Key` is missing/too short (the error names `Jwt:Key`). Identity itself is registered via `AddIdentityCore<User>` + roles + EF stores + `AddSignInManager` (no cookie scheme is registered, so nothing authenticates from a cookie): `User : IdentityUser<int>` (PK is `Id`), roles in `AspNetRoles`. Use `UserManager<User>` / `SignInManager<User>`; never set roles by property. Token claims are inbound-mapped (`sub`→NameIdentifier, `email`→Email, `role`→Role) so existing `[Authorize]` attributes and `ClaimsUtility` remain untouched. Role names are lowercase constants in `Utilities/Roles.cs` (`super_admin`, `department_admin`, `department_officer`, `student`). There is no role inheritance: endpoints that allow more than one role spell it out in the attribute, e.g. `[Authorize(Roles = "department_admin,department_officer")]`. Read the acting user via `Utilities/ClaimsUtility.cs`.
- **One role per user.** Identity still uses `AspNetUserRoles`, but the app must never leave a user with two roles. Route every role change through `Utilities/IdentityRoleUtility.ReplaceRoleAsync` (role assignment/removal) — it removes the old role before adding the new one. Only brand-new accounts may use a plain `AddToRoleAsync`. DTOs expose a single `Role` string, not a list.
- **Access-token-only, no refresh (owner decision, ADR 0003):** login returns `accessToken` + `expiresAt` alongside `userId`/`email`/`role` and sets **no cookie**; there is no refresh endpoint, refresh DTO, refresh-token store, or `refreshToken` field anywhere. When the token expires the client signs in again. `POST /api/auth/logout` is `[Authorize]`, takes no body, returns 204, and is a stateless no-op server-side (the client discards the token). `GET /api/auth/me` requires a valid bearer token; missing/tampered/expired → 401. The `Admin` and `Officer` entities/tables are gone — department officer status is the `department_officer` Identity role.
- **Four-role doors and lifecycles (ADR 0002).** Exactly one creation door per role: Super Admin is the single seeded account and can never be created/assigned/removed via API; Department Admin is created only atomically by Super-Admin department registration (`POST /api/department`); Department Officer only by Department Admin invite (`POST /api/officer/accounts`, fresh account, never a converted student, no Student record; email collisions refused); Student only via approved application (any email domain → OTP → pending → Super Admin approval). There is no School tier — no school/subscription/email-domain endpoints and no school-active/subscription login gates. Officers are removed (hard delete) by their own Department Admin or the Super Admin, freeing the email for re-invite; students and department admins are deactivate-only, and the Super Admin may deactivate/reactivate any account except itself. There is no officer promote/demote path.
- **CSRF:** there is no antiforgery/CSRF machinery and no `GET /api/auth/csrf-token` endpoint. Bearer tokens are not an ambient credential (nothing rides along automatically like a cookie), so unsafe methods need the `Authorization: Bearer` header and no CSRF token.
- **Lockout:** Identity lockout is enabled (allowed for new users, 5 failed attempts, 5-minute lockout). Sign-in uses the check-only `SignInManager.CheckPasswordSignInAsync` with `lockoutOnFailure: true`, so lockout still applies but no cookie session is issued.
- The schema is a single squashed migration (`20261207215629_Init`) for the four-role model: Departments are top-level (no `SchoolId`), and there are no School, SchoolEmailDomain, Subscription, or SchoolAdminInvitation tables. This was a fresh-reset schema change, not a data migration — apply to a fresh database with `dotnet ef database update`; startup then seeds the four roles and the single Super Admin from `Seed:superAdminEmail` / `Seed:superAdminPassword`.
- JSON is camelCase. CORS policy is `FrontendPolicy` (any origin in Development; `https://seams-web.vercel.app` otherwise) with no `AllowCredentials()`: bearer auth uses the `Authorization: Bearer` header, not ambient credentials.
- Integer `Status` flags, usually soft deletes: 1 active / 0 inactive for Student, Event, Attendance. StudentApplication: 0 unverified (awaiting OTP), 1 pending, 2 approved, 3 rejected. Attendance history marks: 1 present, 2 upcoming, 0 absent. AttendanceRecord create rejects duplicate student+session; its delete is a hard delete.
- AutoMapper maps are centralized in `Utilities/AutoMapperUtility.cs` (`AutoMapperProfiles`) — register new maps there.
- `Student.SchoolStudentId` is the natural/alternate key (max 50 chars) and `AttendanceRecord.SchoolStudentID` is a real FK to it (`Restrict` on delete). `(AttendanceID, SchoolStudentID)` is unique, so duplicate scans are rejected by the database as well as the service check. `CreatedBy`/`ReviewedBy` remain logical `int`s with no FK, and `Student` cascades from `AspNetUsers`.
- Attendance QR flow: `GET /api/attendance/{attendanceId}/qr` (department_admin/department_officer) returns a rotating signed token plus PNG; students submit it to `POST /api/attendance-record/scan`. Tokens rotate every 15s (`AttendanceQr:RotationSeconds`), are HMAC-signed with `AttendanceQr:SigningKey` (falls back to `Jwt:Key`), and the scan re-validates the session window, active event, and year-level targeting.

## Docs / deployment

- Domain vocabulary lives in `GLOSSARY.md`; architecture decisions in `docs/adr/` (0001 is historical/superseded, 0002 governs the four-role model) and agent notes in `docs/agents/`. There is no `docs/README.md`. Treat source as authoritative where older notes conflict (e.g. application status `0` for OTP was added later).
- Production publish profile: `Properties/PublishProfiles/site76727-WebDeploy.pubxml` (WebDeploy to `seams.runasp.net`).

## Agent skills

### Issue tracker

GitHub Issues in `devmork/SeamsApp` (via the `gh` CLI); the companion SPA repo `SeamsWeb` has its own separate tracker. See `docs/agents/issue-tracker.md`.

### Triage labels

Standard vocabulary — `needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`. See `docs/agents/triage-labels.md`.

### Domain docs

Single-context: `GLOSSARY.md` and `docs/adr/` at this repo's root. See `docs/agents/domain.md`.
