# SEAMS API

ASP.NET Core 8 Web API for student applications, department officers, events, and attendance logging, with four roles: `super_admin`, `department_admin`, `department_officer`, and `student` (see `GLOSSARY.md` and `docs/adr/0002-four-roles-super-admin-and-department-tenancy.md`).

**Contributor guidance:** [AGENTS.md](AGENTS.md). Integration tests live in `SeamsApp.Tests/` (`dotnet test SeamsApp.Tests`).

```bash
dotnet restore
dotnet run
```

Swagger is available on the running host (see `Properties/launchSettings.json`).
