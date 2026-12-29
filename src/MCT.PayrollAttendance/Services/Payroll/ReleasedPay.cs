using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;

namespace MCT.PayrollAttendance.Services.Payroll;

/// <summary>Released pay is kept for good, so whoever paid or received it can only be deactivated. The database refuses too.</summary>
public static class ReleasedPay
{
    private const string Released = "DISTRIBUTED";

    public const string EmployeeMessage =
        "This employee has released payslips, which must be kept, so they cannot be permanently deleted. Set their status to Inactive instead.";

    public const string UserMessage =
        "This user has released payslips, which must be kept, so the account cannot be permanently deleted. Deactivate it instead.";

    public const string CompanyMessage =
        "This company has released payslips, which must be kept, so it cannot be permanently deleted. Deactivate it instead.";

    public static Task<bool> IsPaidToAsync(PayrollDbContext db, long employeeId, CancellationToken ct) =>
        db.PayrollDetails.AnyAsync(d => d.EmployeeId == employeeId && d.Payroll.Status == Released, ct);

    public static Task<bool> IsPaidByAsync(PayrollDbContext db, long companyId, CancellationToken ct) =>
        db.Payrolls.AnyAsync(p => p.CompanyId == companyId && p.Status == Released, ct);
}
