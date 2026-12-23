# Verify: Company management · spec 0004 · updated 2026-12-23
_Steps derived from spec 0004 acceptance criteria. `/check verify` runs these; `/test` locks the durable ones._

## UI / manual
- [ ] Open System Admin -> Companies, click Create Company, enter >50 characters or a control character -> inline error displays inside `CompanyEditorModal` and dialog stays open → AC-3, AC-7
- [ ] Rename a company to an existing company's name in a different case (e.g. `mct` when `MCT` exists) -> inline error banner displays `Conflict` message inside `CompanyEditorModal` and dialog stays open → AC-4, AC-7
- [ ] Rename an inactive company to a valid new name -> company grid and audit log dropdown refresh via `RefreshAllAsync()`, and `audit_logs` records `UPDATE` with old and new JSON snapshots → AC-4, AC-7
- [ ] Click Delete Permanently on a company -> `DeleteCompanyConfirmModal` opens with Delete Permanently disabled; typing a different case or partial name keeps it disabled; typing the exact `CompanyName` enables it and executes deletion → AC-6, AC-7
- [ ] Deactivate a company with active employees and a single company supervisor -> active employees in that company become `INACTIVE`, unassigned `CompanyId == null` active employees remain `ACTIVE`, single company supervisor becomes `INACTIVE` with open `auth_sessions` revoked, and `audit_logs` records `DEACTIVATE` with inactivated counts → AC-5
- [ ] Open System Admin Companies grid and verify `ActiveEmployeeCount` and `AssignedSupervisorCount` match active `EMPLOYEE` rows and active `SUPERVISOR` assignments in `employee_companies` → AC-1, AC-8

## Commands
- [ ] `dotnet ef database update --project src\MCT.PayrollAttendance --startup-project src\MCT.PayrollAttendance` → applies `20261223120000_AddCompanyNameLowerUniqueIndex` and creates `ux_companies_name_lower` on PostgreSQL → AC-4
- [ ] `dotnet test tests\MCT.PayrollAttendance.Tests\MCT.PayrollAttendance.Tests.csproj --no-restore -nr:false -p:OutDir=bin\TestOut\` → all 84 tests pass (`CompanyManagementTests`, `DbContextModelTests`, `RoleBasedAuthorizationTests`, etc.) → AC-1, AC-2, AC-3, AC-4, AC-5, AC-6, AC-8

## Acceptance-criteria coverage
- AC-1 covered by folder structure + `CompanyManagementTests` · AC-2 covered by `CompanyService_DeniesNonAdminAndInvalidSession_AndLogsAccessDenied` · AC-3 covered by `Validators_EnforceControlCharsRequiredAndMaxLength` & UI modal check · AC-4 covered by `UpdateAsync_HandlesNoOpCaseChangeInactiveRenameAndDuplicateConflict` & `dotnet ef database update` · AC-5 covered by `SetActiveAsync_IsIdempotent_FixesNullCompanyIdBug_AndUpdatesStaffAndSessions` · AC-6 covered by `DeleteAsync_RemovesCompany_UpdatesStaffAndSessions_AndWritesAuditLog` & `DeleteCompanyConfirmModal` · AC-7 covered by UI manual checks · AC-8 covered by `dotnet test`
