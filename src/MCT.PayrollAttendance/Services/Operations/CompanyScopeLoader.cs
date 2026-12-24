using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Employees;

namespace MCT.PayrollAttendance.Services.Operations;

public static class CompanyScopeLoader
{
    public static AttendanceSummaryStats ComputeAttendanceSummary(IEnumerable<AttendanceRecord> records)
    {
        var list = records.ToList();
        if (list.Count == 0)
        {
            return new AttendanceSummaryStats(0, 0, 0, 0, 0, 0, 0, 0, 0);
        }

        int present = list.Count(r => !r.Status.Equals("Absent", StringComparison.OrdinalIgnoreCase)
                                      && !r.Status.Equals("On Leave", StringComparison.OrdinalIgnoreCase));
        int late = list.Count(r => r.Status.Equals("Late", StringComparison.OrdinalIgnoreCase));
        int early = list.Count(r => r.Status.Equals("Early", StringComparison.OrdinalIgnoreCase));
        int absent = list.Count(r => r.Status.Equals("Absent", StringComparison.OrdinalIgnoreCase));
        int leave = list.Count(r => r.Status.Equals("On Leave", StringComparison.OrdinalIgnoreCase));
        int totalOt = list.Sum(r => r.OvertimeMinutes);
        int totalLate = list.Sum(r => r.LateMinutes);
        double avgHours = present > 0 ? Math.Round(list.Where(r => r.WorkedHours > 0).Select(r => r.WorkedHours).DefaultIfEmpty(0).Average(), 2) : 0;
        int avgOt = present > 0 ? (int)Math.Round(totalOt / (double)present) : 0;

        return new AttendanceSummaryStats(present, late, early, absent, leave, avgHours, avgOt, totalLate, totalOt);
    }
    public static IReadOnlyList<EmployeeRecord> LoadActiveCompanyEmployeesSync(
        Permission permission,
        Form? owner = null)
    {
        if (!AppSession.IsSupervisor || !AppSession.ActiveCompanyId.HasValue)
        {
            return [];
        }

        try
        {
            var authRes = Task.Run(() => AppServices.Operations.AuthorizeScreenAsync(
                AppSession.SessionToken,
                permission,
                AppSession.ActiveCompanyId)).GetAwaiter().GetResult();

            if (AppServices.HandleAuthorizationFailure(authRes, owner))
            {
                return [];
            }

            var empRes = Task.Run(() => AppServices.Employees.ListAsync(
                AppSession.SessionToken,
                companyIdFilter: AppSession.ActiveCompanyId,
                isActiveCompanyContext: true)).GetAwaiter().GetResult();

            if (AppServices.HandleAuthorizationFailure(empRes, owner) || empRes.Data is null)
            {
                return [];
            }

            return empRes.Data.Select(ToEmployeeRecord).ToList();
        }
        catch
        {
            return [];
        }
    }

    public static IReadOnlyList<AttendanceRecord> LoadActiveCompanyAttendanceSync(Form? owner = null)
    {
        if (!AppSession.IsSupervisor || !AppSession.ActiveCompanyId.HasValue)
        {
            return [];
        }

        try
        {
            var attRes = Task.Run(() => AppServices.Attendance.ListByCompanyAsync(
                AppSession.SessionToken,
                AppSession.ActiveCompanyId.Value,
                isActiveCompanyContext: true)).GetAwaiter().GetResult();

            if (AppServices.HandleAuthorizationFailure(attRes, owner) || attRes.Data is null)
            {
                return [];
            }

            return attRes.Data;
        }
        catch
        {
            return [];
        }
    }

    public static EmployeeRecord ToEmployeeRecord(EmployeeDto dto)
    {
        string status = string.IsNullOrWhiteSpace(dto.Status)
            ? "Active"
            : char.ToUpperInvariant(dto.Status[0]) + dto.Status[1..].ToLowerInvariant();

        return new EmployeeRecord(
            EmployeeId: dto.EmployeeCode,
            Initials: EmployeeDirectoryService.ComputeInitials(dto.EmployeeName),
            FullName: dto.EmployeeName,
            CompanyNames: dto.CompanyNames,
            Shift: EmployeeDirectoryService.FormatShiftDisplay(dto.Shift),
            Status: status,
            DateHired: dto.DateHired.ToDateTime(TimeOnly.MinValue),
            Email: dto.Email ?? string.Empty,
            BasicSalary: dto.BasicSalary,
            Allowances: dto.ActiveAllowances,
            WorkingDays: EmployeeDirectoryService.ParseWorkingDays(dto.WorkingDays),
            HasSss: dto.HasSss,
            HasPhilHealth: dto.HasPhilHealth,
            HasPagIbig: dto.HasPagIbig,
            HasCashBond: dto.HasCashBond,
            HasOthers: dto.HasOthers,
            SssAmount: dto.SssAmount,
            PhilHealthAmount: dto.PhilHealthAmount,
            PagIbigAmount: dto.PagIbigAmount,
            CashBondAmount: dto.CashBondAmount,
            OthersAmount: dto.OthersAmount,
            HasWithholdingTax: dto.HasWithholdingTax,
            WithholdingTaxAmount: dto.WithholdingTaxAmount,
            AssignedCompanies: dto.AssignedCompanies,
            DbEmployeeId: dto.EmployeeId);
    }
}
