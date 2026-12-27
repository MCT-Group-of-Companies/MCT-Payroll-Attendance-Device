using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Services.Payroll;

public sealed record LoanDto(
    long DeductionId,
    string EmployeeCode,
    string EmployeeName,
    string Type,
    string Description,
    decimal TotalAmount,
    decimal Installment,
    decimal Balance,
    DateOnly StartsOn,
    string Status,
    string ItemCode = PayrollItemCodes.Loan,
    decimal? ReturnedAmount = null,
    DateOnly? ReturnedOn = null)
{
    public bool IsBond => ItemCode == PayrollItemCodes.CashBond;

    /// <summary>What released payrolls have collected so far. For a cash bond, the money held for the employee.</summary>
    public decimal Held => Status == "RETURNED" ? 0m : TotalAmount - Balance;

    public bool CanReturn => IsBond && Held > 0m && Status is ("ACTIVE" or "SUSPENDED" or "PAID");
}

public sealed record CreateLoanRequest(
    long EmployeeId,
    string ItemCode,
    string Description,
    decimal TotalAmount,
    decimal Installment,
    bool StartNextCutoff);

public interface ILoanService
{
    /// <summary>Everything this company collects, also from people who have left it. One employee's when an id is given.</summary>
    Task<ServiceResult<IReadOnlyList<LoanDto>>> ListAsync(
        string? sessionToken, long companyId, long? employeeId = null, CancellationToken ct = default);

    Task<ServiceResult<bool>> CreateAsync(string? sessionToken, long companyId, CreateLoanRequest request, CancellationToken ct = default);

    /// <summary>ACTIVE resumes deductions, SUSPENDED pauses them, and CANCELLED ends them for good.</summary>
    Task<ServiceResult<bool>> SetStatusAsync(string? sessionToken, long companyId, long deductionId, string status, CancellationToken ct = default);

    /// <summary>Records that the money held in a cash bond was given back in full. Returns the amount.</summary>
    Task<ServiceResult<decimal>> ReturnBondAsync(
        string? sessionToken, long companyId, long deductionId, DateOnly returnedOn, string? note, CancellationToken ct = default);
}

/// <summary>
/// Employee loans, cash advances, cash bonds, and other amounts collected over several cutoffs. Each belongs to one company, and
/// only its payroll deducts it. Payroll reduces the balance when it is released.
/// </summary>
public sealed class LoanService(
    IAuthorizationService authorization,
    Func<PayrollDbContext>? contextFactory = null,
    TimeProvider? timeProvider = null) : ILoanService
{
    public const string AuditModuleDeduction = "DEDUCTION";

    private readonly Func<PayrollDbContext> _contextFactory = contextFactory ?? DbContextFactory.Create;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<ServiceResult<IReadOnlyList<LoanDto>>> ListAsync(
        string? sessionToken,
        long companyId,
        long? employeeId = null,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<IReadOnlyList<LoanDto>>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        List<LoanDto> rows = await db.EmployeeDeductions
            .AsNoTracking()
            .Where(d => d.CompanyId == companyId && (employeeId == null || d.EmployeeId == employeeId))
            .OrderByDescending(d => d.DeductionId)
            .Select(d => new LoanDto(
                d.DeductionId,
                d.Employee.EmployeeCode,
                d.Employee.EmployeeName,
                d.ItemType.ItemName,
                d.Remarks ?? d.ItemType.ItemName,
                d.TotalAmount,
                d.InstallmentAmount,
                d.Balance,
                d.FirstDeductionPeriod.StartDate,
                d.Status,
                d.ItemType.ItemCode,
                d.ReturnedAmount,
                d.ReturnedOn))
            .ToListAsync(ct);
        return ServiceResult<IReadOnlyList<LoanDto>>.Ok(rows, auth);
    }

    public async Task<ServiceResult<bool>> CreateAsync(
        string? sessionToken,
        long companyId,
        CreateLoanRequest request,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }

        string description = (request.Description ?? string.Empty).Trim();
        decimal total = Math.Round(request.TotalAmount, 2);
        decimal installment = Math.Round(request.Installment, 2);
        if (!PayrollItemCodes.Loans.Contains(request.ItemCode) || description.Length > 250)
        {
            return Invalid("Choose a type and keep the description to 250 characters or fewer.");
        }
        if (total is <= 0m or > 10_000_000m || installment <= 0m || installment > total)
        {
            return Invalid(request.ItemCode == PayrollItemCodes.CashBond
                ? "Enter a target above zero, and an amount per payroll that is not more than the target."
                : "Enter a balance above zero, and an amount per payroll that is not more than the balance.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();
        EmployeeEntity? employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(
            e => e.EmployeeId == request.EmployeeId && e.EmployeeCompanies.Any(ec => ec.CompanyId == companyId) && e.Role == AuthRepository.RoleEmployee, ct);
        if (employee is null)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.NotFound, "This employee was not found in the active company.");
        }
        PayrollItemTypeEntity? type = await db.PayrollItemTypes
            .FirstOrDefaultAsync(t => t.ItemCode == request.ItemCode && t.CompanyId == null, ct);
        if (type is null)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.NotFound, $"Built-in payroll item {request.ItemCode} is missing from the database.");
        }

        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        DateOnly today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        PayrollPeriod current = PaySchedule.ForDate(today, history);
        PayrollPeriod first = request.StartNextCutoff ? PaySchedule.ForDate(current.End.AddDays(1), history) : current;
        if ((await PayrollPeriodStore.LockedRangesAsync(db, companyId, ct)).Any(l => l.Start == first.Start))
        {
            return Invalid($"Payroll for {first.Label} is already approved. Start with the next cutoff.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        PayrollPeriodEntity reference = await PayrollPeriodStore.GetOrCreateAsync(db, companyId, current, now, ct);
        PayrollPeriodEntity start = await PayrollPeriodStore.GetOrCreateAsync(db, companyId, first, now, ct);
        var loan = new EmployeeDeductionEntity
        {
            EmployeeId = employee.EmployeeId,
            CompanyId = companyId,
            ItemTypeId = type.ItemTypeId,
            TotalAmount = total,
            InstallmentAmount = installment,
            NumberOfInstallments = (int)Math.Ceiling(total / installment),
            Balance = total,
            DateIssued = today,
            ReferencePeriodId = reference.PayrollPeriodId,
            FirstDeductionPeriodId = start.PayrollPeriodId,
            Remarks = description.Length == 0 ? null : description,
            CreatedBy = auth.Actor!.EmployeeId,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.EmployeeDeductions.Add(loan);
        await db.SaveChangesAsync(ct);
        AddAudit(db, auth, companyId, "CREATE", loan.DeductionId, null, new
        {
            employee_code = employee.EmployeeCode,
            type = type.ItemCode,
            total_amount = total,
            installment,
            starts_on = first.Start
        }, now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ServiceResult<bool>.Ok(true, auth);
    }

    public async Task<ServiceResult<bool>> SetStatusAsync(
        string? sessionToken,
        long companyId,
        long deductionId,
        string status,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }
        if (status is not ("ACTIVE" or "SUSPENDED" or "CANCELLED"))
        {
            return Invalid("Choose a valid status.");
        }

        return await ChangeAsync<bool>(companyId, deductionId, (db, loan, now) =>
        {
            if (loan.Status is "PAID" or "CANCELLED" or "RETURNED")
            {
                return Invalid("One that is paid, cancelled, or returned can no longer change.");
            }

            decimal held = loan.TotalAmount - loan.Balance;
            if (status == "CANCELLED" && loan.ItemType.ItemCode == PayrollItemCodes.CashBond && held > 0m)
            {
                return Invalid(string.Create(CultureInfo.InvariantCulture, $"This cash bond holds ₱{held:N2}. Record its return instead."));
            }

            AddAudit(db, auth, companyId, "UPDATE", deductionId, new { status = loan.Status }, new { status }, now);
            loan.Status = status;
            loan.UpdatedAt = now;
            return ServiceResult<bool>.Ok(true, auth);
        }, ct);
    }

    public async Task<ServiceResult<decimal>> ReturnBondAsync(
        string? sessionToken,
        long companyId,
        long deductionId,
        DateOnly returnedOn,
        string? note,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<decimal>.FromAuthorizationFailure(auth);
        }

        static ServiceResult<decimal> Refused(string message) => ServiceResult<decimal>.Fail(ServiceErrorCode.ValidationError, message);
        string trimmed = (note ?? string.Empty).Trim();
        if (trimmed.Length > 250)
        {
            return Refused("Keep the note to 250 characters or fewer.");
        }
        if (returnedOn > DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime))
        {
            return Refused("The return date cannot be in the future.");
        }

        return await ChangeAsync(companyId, deductionId, (db, bond, now) =>
        {
            decimal held = bond.TotalAmount - bond.Balance;
            if (bond.ItemType.ItemCode != PayrollItemCodes.CashBond)
            {
                return Refused("Only a cash bond can be returned.");
            }
            if (bond.Status is not ("ACTIVE" or "SUSPENDED" or "PAID"))
            {
                return Refused("This cash bond was already returned or cancelled.");
            }
            if (held <= 0m)
            {
                return Refused("Nothing has been collected for this cash bond yet. Cancel it instead.");
            }

            AddAudit(db, auth, companyId, "RETURN", deductionId, new { status = bond.Status }, new
            {
                status = "RETURNED",
                returned_amount = held,
                returned_on = returnedOn
            }, now);
            bond.Status = "RETURNED";
            bond.ReturnedAmount = held;
            bond.ReturnedOn = returnedOn;
            bond.ReturnedBy = auth.Actor!.EmployeeId;
            bond.ReturnNote = trimmed.Length == 0 ? null : trimmed;
            bond.UpdatedAt = now;
            return ServiceResult<decimal>.Ok(held, auth);
        }, ct);
    }

    /// <summary>
    /// Changes one of this company's rows. Serializable, so a payroll approved at the same moment cannot book an amount that
    /// was just paused, cancelled, or returned.
    /// </summary>
    private Task<ServiceResult<T>> ChangeAsync<T>(
        long companyId,
        long deductionId,
        Func<PayrollDbContext, EmployeeDeductionEntity, DateTimeOffset, ServiceResult<T>> change,
        CancellationToken ct) =>
        ConcurrentWrite.RunAsync(async () =>
        {
            await using var db = _contextFactory();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            EmployeeDeductionEntity? loan = await db.EmployeeDeductions
                .Include(d => d.ItemType)
                .FirstOrDefaultAsync(d => d.DeductionId == deductionId && d.CompanyId == companyId, ct);
            if (loan is null)
            {
                return ServiceResult<T>.Fail(ServiceErrorCode.NotFound, "This loan or cash bond was not found in the active company.");
            }
            if (await db.DeductionSchedules.AnyAsync(s => s.DeductionId == deductionId && s.Status == "SCHEDULED", ct))
            {
                return ServiceResult<T>.Fail(
                    ServiceErrorCode.ValidationError, "This is part of an approved payroll. Release or reopen that payroll first.");
            }

            ServiceResult<T> result = change(db, loan, _timeProvider.GetUtcNow());
            if (result.IsSuccess)
            {
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            return result;
        });

    private Task<AuthorizationResult> AuthorizeAsync(string? sessionToken, long companyId, CancellationToken ct) =>
        authorization.AuthorizeAsync(sessionToken, Permission.ManageDeductions, targetCompanyId: companyId, ct: ct);

    private static ServiceResult<bool> Invalid(string message) => ServiceResult<bool>.Fail(ServiceErrorCode.ValidationError, message);

    private static void AddAudit(
        PayrollDbContext db,
        AuthorizationResult auth,
        long companyId,
        string action,
        long recordId,
        object? oldValues,
        object newValues,
        DateTimeOffset now) =>
        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor!.EmployeeId,
            CompanyId = companyId,
            Module = AuditModuleDeduction,
            Action = action,
            TableName = "employee_deductions",
            RecordId = recordId,
            OldValues = oldValues is null ? null : JsonSerializer.Serialize(oldValues),
            NewValues = JsonSerializer.Serialize(newValues),
            CreatedAt = now
        });
}
