# AGENTS.md — SEAMS API

ASP.NET Core 8 Web API (`net8.0`), single project. Entry point `Program.cs`. No test projects, no CI workflows, no task runner — `dotnet build` is the only verification step (builds clean with the installed SDK).

## Commands

- `dotnet restore` → `dotnet build` → `dotnet run`. Swagger is enabled in all environments at `/swagger`. Launch profiles: `http` = `http://localhost:5035`, `https` = `https://localhost:7122` + `http://localhost:5035`.
- EF Core is a **local tool**: run `dotnet tool restore` before `dotnet ef migrations add <Name>` / `dotnet ef database update`. `.config/dotnet-tools.json` pins `dotnet-ef` 10.0.9 while the EF Core packages are 9.0.17.
- Smoke test: `POST /api/auth/login` with the seeded admin (below), then pass the token as `Bearer <token>` in Swagger's Authorize dialog. JWTs last 30 minutes.

## Configuration (fresh-clone gotcha)

- All three `appsettings*.json` files are gitignored. They exist in this working tree but **a fresh clone has none**. Required keys: `ConnectionStrings:DefaultConnection`, `Jwt:Issuer`, `Jwt:Audience`, `Jwt:Key`, `Resend:ApiToken`, `Resend:FromEmail`.
- `UserSecretsId` is set in `SeamsApp.csproj`; use `dotnet user-secrets set "Jwt:Key" "..."` etc. for local values. Never commit real keys.
- DB is SQL Server. `Program.cs` calls `AdminSeeder.SeedAdmin` at startup inside a try/catch — a seed/DB failure is only **logged**, not fatal. Seeded admin when no `Admin` role user exists: `admin@dmc.edu.ph` / `DMC-ADMIN2026`.

## Architecture / conventions

- Flow: Controller → `I*Service` → `*Service` → `SeamsDbContext` directly. Interfaces and implementations live under `Interfaces/Services/Commands/` and `Services/Commands/`. There is no repository layer, and `SeamsApp.csproj` explicitly excludes `Interfaces/Repositories/**` from compilation — don't put code there.
- DI: `Program.cs` uses Scrutor to register **every class whose name ends in `Service`** as scoped against its implemented interfaces. New services must follow that suffix or be registered manually. The `*ServiceAttribute` classes in `Utilities/` are dead code, not a registration mechanism.
- `Student` and `Attendance` files are in `Models/` but declare namespace `SeamsApp.Models.Base`; the other entities use `SeamsApp.Models`. Most files import both.
- Roles are a plain string on `User` (no ASP.NET Identity roles despite the package reference); read the acting user via `Utilities/ClaimsUtility.cs`, with services injecting `IHttpContextAccessor`.
- JSON is camelCase. CORS policy is `FrontendPolicy` (seams-web.vercel.app, localhost:5173). Output cache default is 15s; some GETs use `[OutputCache(Duration = 30)]`.
- Integer `Status` flags, usually soft deletes: 1 active / 0 inactive for Student, Officer, Event, Attendance. StudentApplication: 0 unverified (awaiting OTP), 1 pending, 2 approved, 3 rejected. Attendance history marks: 1 present, 2 upcoming, 0 absent. AttendanceRecord create rejects duplicate student+session; its delete is a hard delete.
- AutoMapper maps are centralized in `Utilities/AutoMapperUtility.cs` (`AutoMapperProfiles`) — register new maps there.

## Docs / deployment

- `README.md` links to `docs/README.md`, but the `docs/` folder is tracked in HEAD yet deleted in this working tree. Older notes are recoverable with `git show HEAD:docs/<name>.md` (`CONVENTIONS`, `ARCHITECTURE`, `AUTHENTICATION`, `FEATURES`, `GETTING-STARTED`). Treat them as historical: source is authoritative (e.g. application status `0` for OTP was added later).
- Production publish profile: `Properties/PublishProfiles/site76727-WebDeploy.pubxml` (WebDeploy to `seams.runasp.net`).
