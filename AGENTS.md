# MCT Payroll Attendance

## Stack

- **Language / Runtime**: C# on .NET 9 (`net9.0-windows`)
- **Framework**: Windows Forms (`UseWindowsForms`) with AntdUI (`2.4.24`)
- **Database / ORM**: PostgreSQL (Supabase) via Entity Framework Core (`9.0.4`) and Npgsql
- **Key dependencies**: ClosedXML (`0.105.1`), Microsoft.Extensions.Configuration.Json, Supabase Auth & Edge Functions (`supabase/functions/`)
- **Testing**: xUnit with EF Core SQLite in memory

## Build approach

<TBD, set by /scope>

## Commands

```bash
# Restore local tools (dotnet-ef)
dotnet tool restore

# Build solution
dotnet build MCT.PayrollAttendance.sln

# Run application
dotnet run --project src/MCT.PayrollAttendance/MCT.PayrollAttendance.csproj

# Run tests
dotnet test MCT.PayrollAttendance.sln

# Add EF Core migration
dotnet ef migrations add <Name> --project src/MCT.PayrollAttendance --output-dir Data/Migrations
```

## Specs

Stored in `docs/specs/` (`docs/specs/NNNN-title/index.md`). Product scope lives in `docs/scope/scope.md`.

## Rules

- Route database access through `PayrollDbContext` and `DbContextFactory`; keep EF Core migrations in `src/MCT.PayrollAttendance/Data/Migrations/` in sync with model changes.
- Enforce role separation (`ADMIN` vs `SUPERVISOR`, no `EMPLOYEE` login) and company scoping through `AuthorizationService` (`Services/Auth/`).
- Follow design tokens in `docs/DESIGN.md` and `Configuration/AppTheme.cs` for WinForms UI and AntdUI controls.
- Keep secrets in `.env` and `supabase/functions/.env` (gitignored); never commit real credentials or API keys.
- Do not reference spec numbers or IDs in code comments (e.g., avoid `// Spec 008: ...` or `// per spec 0003`); explain the domain reason or behavior directly instead.

## Agent skills

Read the matching `SKILL.md` (and any referenced prompt or mode files under its folder) when running a workflow or specialized task:

- [scope](.agents/skills/scope/SKILL.md): `jsmastery-pro/skills`, plan product scope in `docs/scope/` and track what comes next
- [architect](.agents/skills/architect/SKILL.md): `jsmastery-pro/skills`, design features, choose technical approaches, and write specs in `docs/specs/`
- [audit](.agents/skills/audit/SKILL.md): `jsmastery-pro/skills`, bootstrap or update `AGENTS.md` and `CLAUDE.md` context files
- [develop](.agents/skills/develop/SKILL.md): `jsmastery-pro/skills`, build features from approved specs and advance `docs/scope/`
- [test](.agents/skills/test/SKILL.md): `jsmastery-pro/skills`, write and run unit or integration tests for changed code
- [check](.agents/skills/check/SKILL.md): `jsmastery-pro/skills`, verify behavior against specs and run code review before merge
- [debug](.agents/skills/debug/SKILL.md): `jsmastery-pro/skills`, reproduce, isolate, and fix bugs with minimal changes
- [document](.agents/skills/document/SKILL.md): `jsmastery-pro/skills`, draft PR descriptions, changelogs, release notes, and postmortems
- [sync](.agents/skills/sync/SKILL.md): `jsmastery-pro/skills`, reconcile `AGENTS.md`, `docs/scope/`, and specs after a change ships
- [mct-design-engineer](.agents/skills/mct-design-engineer/SKILL.md): `local`, design and implement Figma to WinForms screens, controls, and design tokens
- [winforms-visual-qa](.agents/skills/winforms-visual-qa/SKILL.md): `local`, audit rendered WinForms screens against Figma frames and `docs/DESIGN.md`

## Context files

<!-- Nested AGENTS.md files are listed here as they are created -->

_Drafted by /audit from the repo, worth a quick human pass. Edit freely: once a line stops matching this draft, later runs treat it as curated and will flag rather than overwrite it._
