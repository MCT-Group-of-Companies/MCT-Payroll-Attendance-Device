using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MCT.PayrollAttendance.Models;

namespace MCT.PayrollAttendance.Services;

/// <summary>
/// Locally-persisted store for departments and user accounts (System Admin &amp; Department Supervisors).
/// Enforces that only System Administrators can create departments, create supervisor accounts,
/// and configure each supervisor's assigned departments and accessible modules.
/// </summary>
public sealed class AdminStore
{
    private sealed class AdminStoreState
    {
        public List<DepartmentRecord> Departments { get; set; } = [];
        public List<UserAccountRecord> Accounts { get; set; } = [];
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static readonly Lazy<AdminStore> SharedInstance = new(() => new AdminStore(GetDefaultStoragePath()));

    public static AdminStore Shared => SharedInstance.Value;

    private readonly string _storagePath;
    private readonly object _gate = new();
    private List<DepartmentRecord> _departments;
    private List<UserAccountRecord> _accounts;

    public event EventHandler? DataChanged;

    public AdminStore(string storagePath)
    {
        _storagePath = storagePath;
        (_departments, _accounts) = LoadFromDiskOrSeed();
    }

    public static string GetDefaultStoragePath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "MCT.PayrollAttendance", "admin-access.json");
    }

    public IReadOnlyList<DepartmentRecord> GetDepartments()
    {
        lock (_gate)
        {
            return _departments
                .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public string[] GetDepartmentNames(bool activeOnly = true)
    {
        lock (_gate)
        {
            return _departments
                .Where(d => !activeOnly || d.IsActive)
                .Select(d => d.Name)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public IReadOnlyList<UserAccountRecord> GetAccounts()
    {
        lock (_gate)
        {
            return _accounts
                .OrderBy(a => a.Role == UserRole.Admin ? 0 : 1)
                .ThenBy(a => a.DepartmentDisplay, StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => a.FullName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public UserAccountRecord? Authenticate(string email, string password)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            return null;
        }

        string normalizedEmail = email.Trim();
        lock (_gate)
        {
            var account = _accounts.FirstOrDefault(a =>
                a.IsActive &&
                a.Email.Equals(normalizedEmail, StringComparison.OrdinalIgnoreCase));

            if (account is null)
            {
                return null;
            }

            return VerifyPassword(password, account.PasswordHash) ? account : null;
        }
    }

    public DepartmentRecord CreateDepartment(UserAccountRecord? actor, string name, string description = "")
    {
        EnsureAdmin(actor, "Only a System Administrator can create a department.");

        string trimmedName = name.Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            throw new ArgumentException("Department name is required.", nameof(name));
        }

        DepartmentRecord created;
        lock (_gate)
        {
            if (_departments.Any(d => d.Name.Equals(trimmedName, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"Department '{trimmedName}' already exists.");
            }

            int nextNum = _departments.Count + 1;
            string deptId = $"DEPT-{nextNum:000}";
            while (_departments.Any(d => d.DepartmentId.Equals(deptId, StringComparison.OrdinalIgnoreCase)))
            {
                nextNum++;
                deptId = $"DEPT-{nextNum:000}";
            }

            created = new DepartmentRecord(
                deptId,
                trimmedName,
                description.Trim(),
                DateTime.Now,
                true);

            _departments.Add(created);
            SaveToDisk();
        }

        DataChanged?.Invoke(this, EventArgs.Empty);
        return created;
    }

    public UserAccountRecord CreateSupervisorAccount(
        UserAccountRecord? actor,
        string fullName,
        string email,
        string password,
        IEnumerable<string> departments,
        IEnumerable<string>? allowedModules = null)
    {
        EnsureAdmin(actor, "Only a System Administrator can create a supervisor account.");

        string trimmedName = fullName.Trim();
        string trimmedEmail = email.Trim();

        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            throw new ArgumentException("Full name is required.", nameof(fullName));
        }

        if (string.IsNullOrWhiteSpace(trimmedEmail) || !trimmedEmail.Contains('@'))
        {
            throw new ArgumentException("A valid email address is required.", nameof(email));
        }

        if (string.IsNullOrWhiteSpace(password) || password.Length < 6)
        {
            throw new ArgumentException("Password must be at least 6 characters.", nameof(password));
        }

        var normalizedModules = NormalizeAllowedModules(allowedModules);

        UserAccountRecord created;
        lock (_gate)
        {
            var resolvedDepts = ResolveActiveDepartments(departments);

            if (_accounts.Any(a => a.Email.Equals(trimmedEmail, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"An account with email '{trimmedEmail}' already exists.");
            }

            int nextNum = _accounts.Count + 1;
            string accountId = $"USR-{nextNum:000}";
            while (_accounts.Any(a => a.AccountId.Equals(accountId, StringComparison.OrdinalIgnoreCase)))
            {
                nextNum++;
                accountId = $"USR-{nextNum:000}";
            }

            created = new UserAccountRecord(
                accountId,
                trimmedName,
                trimmedEmail,
                HashPassword(password),
                UserRole.Supervisor,
                resolvedDepts,
                normalizedModules,
                true,
                DateTime.Now);

            _accounts.Add(created);
            SaveToDisk();
        }

        DataChanged?.Invoke(this, EventArgs.Empty);
        return created;
    }

    public UserAccountRecord UpdateSupervisorAccess(
        UserAccountRecord? actor,
        string accountId,
        IEnumerable<string> departments,
        IEnumerable<string> allowedModules)
    {
        EnsureAdmin(actor, "Only a System Administrator can configure supervisor access.");

        var normalizedModules = NormalizeAllowedModules(allowedModules);

        UserAccountRecord updated;
        lock (_gate)
        {
            int idx = _accounts.FindIndex(a => a.AccountId.Equals(accountId, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                throw new InvalidOperationException("Account not found.");
            }

            var target = _accounts[idx];
            if (target.Role != UserRole.Supervisor)
            {
                throw new InvalidOperationException("Only supervisor accounts can be configured for department and module scope.");
            }

            var resolvedDepts = ResolveActiveDepartments(departments);
            updated = target with
            {
                Departments = resolvedDepts,
                AllowedModules = normalizedModules
            };
            _accounts[idx] = updated;
            SaveToDisk();
        }

        DataChanged?.Invoke(this, EventArgs.Empty);
        return updated;
    }

    public UserAccountRecord SetAccountActive(UserAccountRecord? actor, string accountId, bool isActive)
    {
        EnsureAdmin(actor, "Only a System Administrator can update account status.");

        UserAccountRecord updated;
        lock (_gate)
        {
            int idx = _accounts.FindIndex(a => a.AccountId.Equals(accountId, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                throw new InvalidOperationException("Account not found.");
            }

            var target = _accounts[idx];
            if (!isActive && target.Role == UserRole.Admin)
            {
                int activeAdmins = _accounts.Count(a => a.Role == UserRole.Admin && a.IsActive);
                if (activeAdmins <= 1 && target.IsActive)
                {
                    throw new InvalidOperationException("Cannot deactivate the last active System Administrator.");
                }
            }

            updated = target with { IsActive = isActive };
            _accounts[idx] = updated;
            SaveToDisk();
        }

        DataChanged?.Invoke(this, EventArgs.Empty);
        return updated;
    }

    public void ResetAccountPassword(UserAccountRecord? actor, string accountId, string newPassword)
    {
        EnsureAdmin(actor, "Only a System Administrator can reset account passwords.");

        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 6)
        {
            throw new ArgumentException("Password must be at least 6 characters.", nameof(newPassword));
        }

        lock (_gate)
        {
            int idx = _accounts.FindIndex(a => a.AccountId.Equals(accountId, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                throw new InvalidOperationException("Account not found.");
            }

            _accounts[idx] = _accounts[idx] with { PasswordHash = HashPassword(newPassword) };
            SaveToDisk();
        }

        DataChanged?.Invoke(this, EventArgs.Empty);
    }

    private List<string> ResolveActiveDepartments(IEnumerable<string> departments)
    {
        var requested = (departments ?? [])
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Select(d => d.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (requested.Count == 0)
        {
            throw new ArgumentException("At least one department must be assigned.", nameof(departments));
        }

        var resolved = new List<string>(requested.Count);
        foreach (string name in requested)
        {
            var dept = _departments.FirstOrDefault(d =>
                d.IsActive &&
                d.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (dept is null)
            {
                throw new InvalidOperationException($"Department '{name}' does not exist.");
            }
            resolved.Add(dept.Name);
        }

        return resolved;
    }

    private static List<string> NormalizeAllowedModules(IEnumerable<string>? allowedModules)
    {
        if (allowedModules is null)
        {
            return PayrollModules.AllKeys.ToList();
        }

        var validSet = new HashSet<string>(PayrollModules.AllKeys, StringComparer.OrdinalIgnoreCase);
        var normalized = allowedModules
            .Where(m => !string.IsNullOrWhiteSpace(m) && validSet.Contains(m.Trim()))
            .Select(m => PayrollModules.AllKeys.First(k => k.Equals(m.Trim(), StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (normalized.Count == 0)
        {
            throw new ArgumentException("At least one payroll module must be enabled for a supervisor.", nameof(allowedModules));
        }

        return normalized;
    }

    private static void EnsureAdmin(UserAccountRecord? actor, string message)
    {
        if (actor is null || actor.Role != UserRole.Admin || !actor.IsActive)
        {
            throw new UnauthorizedAccessException(message);
        }
    }

    public static string HashPassword(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            10_000,
            HashAlgorithmName.SHA256,
            32);
        return $"{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    public static bool VerifyPassword(string password, string storedHash)
    {
        if (string.IsNullOrWhiteSpace(storedHash))
        {
            return false;
        }

        string[] parts = storedHash.Split('.');
        if (parts.Length != 2)
        {
            return false;
        }

        try
        {
            byte[] salt = Convert.FromBase64String(parts[0]);
            byte[] expectedHash = Convert.FromBase64String(parts[1]);
            byte[] actualHash = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(password),
                salt,
                10_000,
                HashAlgorithmName.SHA256,
                expectedHash.Length);
            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }
        catch
        {
            return false;
        }
    }

    private (List<DepartmentRecord> Departments, List<UserAccountRecord> Accounts) LoadFromDiskOrSeed()
    {
        try
        {
            if (File.Exists(_storagePath))
            {
                string json = File.ReadAllText(_storagePath);
                var state = JsonSerializer.Deserialize<AdminStoreState>(json, JsonOptions);
                if (state is not null && state.Departments.Count > 0 && state.Accounts.Count > 0)
                {
                    return (state.Departments, state.Accounts);
                }
            }
        }
        catch
        {
            // Fall back to default seeded departments and admin account.
        }

        var departments = CreateDefaultDepartments();
        var accounts = CreateDefaultAccounts();
        SaveStateToDisk(departments, accounts);
        return (departments, accounts);
    }

    private static List<DepartmentRecord> CreateDefaultDepartments() =>
    [
        new("DEPT-001", "Operations", "Hotel, front desk, housekeeping, and logistics operations", new DateTime(2025, 1, 1)),
        new("DEPT-002", "HR", "Human resources, recruitment, and employee relations", new DateTime(2025, 1, 1)),
        new("DEPT-003", "IT", "Information technology, systems engineering, and QA", new DateTime(2025, 1, 1)),
        new("DEPT-004", "Finance", "Accounting, payroll administration, and billing", new DateTime(2025, 1, 1))
    ];

    private static List<UserAccountRecord> CreateDefaultAccounts() =>
    [
        new(
            "USR-001",
            "System Administrator",
            "admin@mct.com",
            HashPassword("admin123"),
            UserRole.Admin,
            [],
            PayrollModules.AllKeys,
            true,
            new DateTime(2025, 1, 1))
    ];

    private void SaveToDisk() => SaveStateToDisk(_departments, _accounts);

    private void SaveStateToDisk(List<DepartmentRecord> departments, List<UserAccountRecord> accounts)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_storagePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var state = new AdminStoreState
            {
                Departments = departments,
                Accounts = accounts
            };
            File.WriteAllText(_storagePath, JsonSerializer.Serialize(state, JsonOptions));
        }
        catch
        {
            // Ignore disk write errors in restricted environments.
        }
    }
}
