using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data.Entities;

namespace MCT.PayrollAttendance.Data.Repositories;

/// <summary>
/// Repository for payroll periods, payroll runs, and payslip details.
/// </summary>
public sealed class PayrollRepository
{
    private readonly Func<PayrollDbContext> _contextFactory;

    public PayrollRepository(Func<PayrollDbContext>? contextFactory = null)
    {
        _contextFactory = contextFactory ?? DbContextFactory.Create;
    }

    public async Task<IReadOnlyList<PayrollPeriodEntity>> GetPeriodsAsync(CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        return await db.PayrollPeriods
            .AsNoTracking()
            .OrderByDescending(p => p.PeriodYear)
            .ThenByDescending(p => p.PeriodMonth)
            .ThenByDescending(p => p.Cutoff)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<PayrollEntity>> GetPayrollsForPeriodAsync(
        long payrollPeriodId,
        CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        return await db.Payrolls
            .AsNoTracking()
            .Include(p => p.Company)
            .Include(p => p.PayrollPeriod)
            .Where(p => p.PayrollPeriodId == payrollPeriodId)
            .OrderBy(p => p.Company.CompanyName)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<PayrollDetailEntity>> GetPayrollDetailsAsync(
        long payrollId,
        CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        return await db.PayrollDetails
            .AsNoTracking()
            .Include(d => d.Employee)
            .Include(d => d.Items)
                .ThenInclude(i => i.ItemType)
            .Where(d => d.PayrollId == payrollId)
            .OrderBy(d => d.Employee.EmployeeName)
            .ToListAsync(ct);
    }
}
