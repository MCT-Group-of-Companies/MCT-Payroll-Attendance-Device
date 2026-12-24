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
            return new AttendanceSummaryStats(0, 0, 0, 0, 0, 0, 0, 0);
        }

        int present = list.Count(r => !r.Status.Equals("Absent", StringComparison.OrdinalIgnoreCase) && !r.IsUnconfirmed);
        int late = list.Count(r => r.Status.Equals("Late", StringComparison.OrdinalIgnoreCase));
        int early = list.Count(r => r.Status.Equals("Early", StringComparison.OrdinalIgnoreCase));
        int absent = list.Count(r => r.Status.Equals("Absent", StringComparison.OrdinalIgnoreCase));
        int totalOt = list.Sum(r => r.OvertimeMinutes);
        int totalLate = list.Sum(r => r.LateMinutes);
        double avgHours = present > 0 ? Math.Round(list.Where(r => r.WorkedHours > 0).Select(r => r.WorkedHours).DefaultIfEmpty(0).Average(), 2) : 0;
        int avgOt = present > 0 ? (int)Math.Round(totalOt / (double)present) : 0;

        return new AttendanceSummaryStats(present, late, early, absent, avgHours, avgOt, totalLate, totalOt, list.Sum(r => r.UndertimeMinutes));
    }

    /// <summary>Call from the UI thread; the database work runs in the background.</summary>
    public static async Task<IReadOnlyList<EmployeeRecord>> LoadActiveCompanyEmployeesAsync(
        Permission permission,
        Form? owner = null)
    {
        if (!AppSession.IsSupervisor || !AppSession.ActiveCompanyId.HasValue)
        {
            return [];
        }

        try
        {
            var authRes = await Task.Run(() => AppServices.Operations.AuthorizeScreenAsync(
                AppSession.SessionToken,
                permission,
                AppSession.ActiveCompanyId));

            if (AppServices.HandleAuthorizationFailure(authRes, owner))
            {
                return [];
            }

            var empRes = await Task.Run(() => AppServices.Employees.ListAsync(
                AppSession.SessionToken,
                companyIdFilter: AppSession.ActiveCompanyId,
                isActiveCompanyContext: true));

            if (AppServices.HandleAuthorizationFailure(empRes, owner) || empRes.Data is null)
            {
                return [];
            }

            return empRes.Data.Select(ToEmployeeRecord).ToList();
        }
        catch
        {
            Data.DataChanges.Mark();
            return [];
        }
    }

    /// <summary>Call from the UI thread; the database work runs in the background.</summary>
    public static async Task<IReadOnlyList<AttendanceRecord>> LoadActiveCompanyAttendanceAsync(Form? owner = null)
    {
        if (!AppSession.IsSupervisor || !AppSession.ActiveCompanyId.HasValue)
        {
            return [];
        }

        try
        {
            var attRes = await Task.Run(() => AppServices.Attendance.ListByCompanyAsync(
                AppSession.SessionToken,
                AppSession.ActiveCompanyId.Value,
                isActiveCompanyContext: true));

            if (AppServices.HandleAuthorizationFailure(attRes, owner) || attRes.Data is null)
            {
                return [];
            }

            return attRes.Data;
        }
        catch
        {
            Data.DataChanges.Mark();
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
            DbEmployeeId: dto.EmployeeId,
            DatabaseId: dto.EmployeeId,
            ShiftName: dto.ShiftName ?? string.Empty);
    }
}
