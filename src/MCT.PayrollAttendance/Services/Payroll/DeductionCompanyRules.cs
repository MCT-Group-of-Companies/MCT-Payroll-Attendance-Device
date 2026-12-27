using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;

namespace MCT.PayrollAttendance.Services.Payroll;

/// <summary>A contribution that a different company deducts from now on.</summary>
public sealed record DeductionMove(long EmployeeId, string Type, long CompanyId);

/// <summary>
/// Keeps the deduction settings right when an employee's companies change, or a company is closed or reopened. Each
/// contribution keeps its setting and amount, and never becomes active in a second company.
/// </summary>
internal static class DeductionCompanyRules
{
    /// <summary>
    /// Call inside the transaction that changed the links, after they are saved. Login accounts are skipped, because payroll
    /// does not pay them. The changes are tracked; the caller saves them.
    /// </summary>
    /// <param name="previousCompanyIds">The companies the employee was linked to before, when this save changed them.</param>
    /// <param name="closingCompanyId">A company about to be deleted. It counts as closed.</param>
    public static async Task<IReadOnlyList<DeductionMove>> ApplyAsync(
        PayrollDbContext db,
        IReadOnlyCollection<long> employeeIds,
        long? actorEmployeeId,
        DateTimeOffset now,
        CancellationToken ct,
        IReadOnlyCollection<long>? previousCompanyIds = null,
        long? closingCompanyId = null)
    {
        var people = await db.Employees
            .AsNoTracking()
            .Where(e => employeeIds.Contains(e.EmployeeId) && e.Role == AuthRepository.RoleEmployee)
            .Select(e => new
            {
                e.EmployeeId,
                e.EmployeeCode,
                Companies = e.EmployeeCompanies
                    .Where(ec => ec.Company.IsActive && ec.CompanyId != closingCompanyId)
                    .OrderBy(ec => ec.CompanyId)
                    .Select(ec => ec.CompanyId)
                    .ToList()
            })
            .ToListAsync(ct);
        List<long> ids = people.Where(p => p.Companies.Count > 0).Select(p => p.EmployeeId).ToList();
        ILookup<long, EmployeeDeductionSettingEntity> saved = (await db.EmployeeDeductionSettings
                .Where(s => ids.Contains(s.EmployeeId))
                .ToListAsync(ct))
            .ToLookup(s => s.EmployeeId);

        var moves = new List<DeductionMove>();
        foreach (var person in people.Where(p => p.Companies.Count > 0))
        {
            var change = new EmployeeChange(db, person.EmployeeId, person.Companies, saved[person.EmployeeId].ToList(), actorEmployeeId, now);
            change.ApplyContributions(moves);
            change.ApplyTax(previousCompanyIds);
            change.AddAudits(person.EmployeeCode, closingCompanyId);
        }
        return moves;
    }

    private sealed class EmployeeChange(
        PayrollDbContext db,
        long employeeId,
        List<long> finalCompanies,
        List<EmployeeDeductionSettingEntity> rows,
        long? actorEmployeeId,
        DateTimeOffset now)
    {
        private readonly bool _isNew = rows.Count == 0;
        private readonly Dictionary<EmployeeDeductionSettingEntity, DeductionSetting?> _before =
            rows.ToDictionary(r => r, r => (DeductionSetting?)new DeductionSetting(r.Mode, r.CustomAmount));

        public void ApplyContributions(List<DeductionMove> moves)
        {
            foreach (string type in DeductionTypes.Contributions)
            {
                foreach (long companyId in finalCompanies.Where(c => Find(c, type) is null))
                {
                    Add(companyId, type, new DeductionSetting(DeductionModes.NotEnrolled));
                }

                DeductionSetting? remembered = null;
                foreach (EmployeeDeductionSettingEntity left in rows
                    .Where(r => r.DeductionType == type && r.Mode != DeductionModes.NotEnrolled && !finalCompanies.Contains(r.CompanyId))
                    .OrderBy(r => r.CompanyId))
                {
                    remembered ??= new DeductionSetting(left.Mode, left.CustomAmount);
                    Set(left, new DeductionSetting(DeductionModes.NotEnrolled));
                }

                // A new employee starts on the company rate. Anyone else not enrolled was left out on purpose and stays out.
                remembered ??= _isNew ? new DeductionSetting(DeductionModes.CompanyRate) : null;
                if (remembered is not null && finalCompanies.All(c => Find(c, type)!.Mode == DeductionModes.NotEnrolled))
                {
                    Set(Find(finalCompanies[0], type)!, remembered);
                    if (!_isNew || finalCompanies.Count > 1)
                    {
                        moves.Add(new DeductionMove(employeeId, type, finalCompanies[0]));
                    }
                }
            }
        }

        public void ApplyTax(IReadOnlyCollection<long>? previousCompanies)
        {
            List<long> added = finalCompanies.Where(c => Find(c, DeductionTypes.Tax) is null).ToList();
            bool movedEntirely = previousCompanies is { Count: > 0 } && !previousCompanies.Intersect(finalCompanies).Any();
            EmployeeDeductionSettingEntity? left = !movedEntirely ? null : rows
                .Where(r => r.DeductionType == DeductionTypes.Tax && previousCompanies!.Contains(r.CompanyId))
                .MinBy(r => r.CompanyId);

            // Copied to several companies, a typed amount would be charged by each of them.
            DeductionSetting setting = left is null || (left.Mode == DeductionModes.Custom && added.Count > 1)
                ? new DeductionSetting(DeductionModes.CompanyRate)
                : new DeductionSetting(left.Mode, left.CustomAmount);
            foreach (long companyId in added)
            {
                Add(companyId, DeductionTypes.Tax, setting);
            }
        }

        public void AddAudits(string employeeCode, long? closingCompanyId)
        {
            foreach (var company in rows
                .Where(r => _before[r] is not { } old || old != new DeductionSetting(r.Mode, r.CustomAmount))
                .GroupBy(r => r.CompanyId))
            {
                bool created = company.All(r => _before[r] is null);
                db.AuditLogs.Add(EmployeeDeductionSettingsService.Audit(
                    actorEmployeeId,
                    company.Key == closingCompanyId ? null : company.Key,
                    employeeId,
                    employeeCode,
                    created ? "CREATE" : "UPDATE",
                    company.Where(r => _before[r] is not null).ToDictionary(r => r.DeductionType, r => _before[r]!),
                    company.ToDictionary(r => r.DeductionType, r => new DeductionSetting(r.Mode, r.CustomAmount)),
                    now,
                    created && _isNew ? "new_employee" : "companies_changed"));
            }
        }

        private EmployeeDeductionSettingEntity? Find(long companyId, string type) =>
            rows.FirstOrDefault(r => r.CompanyId == companyId && r.DeductionType == type);

        private void Add(long companyId, string type, DeductionSetting setting)
        {
            var row = new EmployeeDeductionSettingEntity
            {
                EmployeeId = employeeId,
                CompanyId = companyId,
                DeductionType = type,
                CreatedAt = now
            };
            rows.Add(row);
            _before[row] = null;
            db.EmployeeDeductionSettings.Add(row);
            Set(row, setting);
        }

        private void Set(EmployeeDeductionSettingEntity row, DeductionSetting setting)
        {
            row.Mode = setting.Mode;
            row.CustomAmount = setting.CustomAmount;
            row.UpdatedBy = actorEmployeeId;
            row.UpdatedAt = now;
        }
    }

    /// <summary>
    /// Says which company now deducts the contributions, and what is still owed in a company the employee left. A company
    /// outside <paramref name="visibleCompanyIds"/> is not named. Null when there is nothing to say.
    /// </summary>
    public static async Task<string?> DescribeAsync(
        PayrollDbContext db,
        long employeeId,
        IReadOnlyList<DeductionMove> moves,
        IReadOnlyCollection<long> removedCompanyIds,
        IReadOnlyCollection<long>? visibleCompanyIds,
        CancellationToken ct)
    {
        var owed = await db.EmployeeDeductions
            .AsNoTracking()
            .Where(d => d.EmployeeId == employeeId && d.CompanyId != null && removedCompanyIds.Contains(d.CompanyId.Value))
            .Select(d => new { CompanyId = d.CompanyId!.Value, d.ItemType.ItemCode, d.TotalAmount, d.Balance, d.Status })
            .ToListAsync(ct);
        List<long> ids = moves.Select(m => m.CompanyId).Concat(removedCompanyIds).Distinct().ToList();
        Dictionary<long, string> names = await db.Companies
            .Where(c => ids.Contains(c.CompanyId))
            .ToDictionaryAsync(c => c.CompanyId, c => c.CompanyName, ct);
        string Name(long companyId) =>
            (visibleCompanyIds is null || visibleCompanyIds.Contains(companyId)) && names.TryGetValue(companyId, out string? name)
                ? name
                : "another company";

        var lines = new List<string>();
        foreach (var target in moves.GroupBy(m => m.CompanyId))
        {
            lines.Add($"{DeductionTypes.Labels(target.Select(m => m.Type))}: now deducted by {Name(target.Key)}.");
        }
        foreach (var company in owed.GroupBy(d => d.CompanyId).OrderBy(g => g.Key))
        {
            decimal balance = company
                .Where(d => d.ItemCode != PayrollItemCodes.CashBond && d.Status is ("ACTIVE" or "SUSPENDED"))
                .Sum(d => d.Balance);
            decimal bond = company
                .Where(d => d.ItemCode == PayrollItemCodes.CashBond && d.Status is not ("RETURNED" or "CANCELLED"))
                .Sum(d => d.TotalAmount - d.Balance);
            List<string> parts = [];
            if (balance > 0m)
            {
                parts.Add($"{Peso(balance)} left to collect");
            }
            if (bond > 0m)
            {
                parts.Add($"a cash bond of {Peso(bond)} to return");
            }
            if (parts.Count > 0)
            {
                lines.Add($"{Capitalized(Name(company.Key))} still has {string.Join(" and ", parts)}.");
            }
        }
        return lines.Count == 0 ? null : string.Join("\n", lines);
    }

    private static string Peso(decimal amount) => string.Create(CultureInfo.InvariantCulture, $"₱{amount:N2}");

    private static string Capitalized(string text) => char.ToUpperInvariant(text[0]) + text[1..];
}
