using System.Security.Cryptography;
using System.Text;
using MCT.PayrollAttendance.Forms.Validation;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Utils;

namespace MCT.PayrollAttendance.Tests;

public class AuthValidatorsAndCryptoTests
{
    [Fact]
    public void LoginFormValidator_AcceptsValidEmailAndPassword()
    {
        FormValidationResult result = LoginFormValidator.Validate("  admin@mct.company.com  ", "ValidPass123!");
        Assert.True(result.IsValid);
        Assert.Null(result.EmailError);
        Assert.Null(result.PasswordError);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("admin@localhost")]
    [InlineData("not-an-email")]
    [InlineData("\"Admin\" <admin@mct.com>")]
    [InlineData("admin user@mct.com")]
    [InlineData("admin@.com")]
    public void LoginFormValidator_RejectsInvalidEmails(string? email)
    {
        FormValidationResult result = LoginFormValidator.Validate(email, "ValidPass123!");
        Assert.False(result.IsValid);
        Assert.NotNull(result.EmailError);
        Assert.Null(result.PasswordError);
    }

    [Fact]
    public void LoginFormValidator_EnforcesEmailMaxLengthAfterTrimming()
    {
        string exact100 = new string('a', 90) + "@mct.co.ph"; // 90 + 10 = 100
        Assert.True(LoginFormValidator.Validate("  " + exact100 + "  ", "ValidPass123!").IsValid);

        string over100 = new string('a', 91) + "@mct.co.ph"; // 101
        FormValidationResult result = LoginFormValidator.Validate(over100, "ValidPass123!");
        Assert.False(result.IsValid);
        Assert.NotNull(result.EmailError);
    }

    [Fact]
    public void LoginFormValidator_EnforcesPasswordRulesWithoutTrimming()
    {
        Assert.False(LoginFormValidator.Validate("admin@mct.com", "").IsValid);
        Assert.False(LoginFormValidator.Validate("admin@mct.com", "short7!").IsValid);
        Assert.False(LoginFormValidator.Validate("admin@mct.com", new string('x', 129)).IsValid);
        Assert.False(LoginFormValidator.Validate("admin@mct.com", "ValidPass\n123").IsValid);
        Assert.False(LoginFormValidator.Validate("admin@mct.com", "ValidPass\t123").IsValid);
        Assert.False(LoginFormValidator.Validate("admin@mct.com", "ValidPass\0123").IsValid);

        // Leading/trailing spaces are NOT trimmed
        Assert.True(LoginFormValidator.Validate("admin@mct.com", "   12345").IsValid);
        Assert.True(LoginFormValidator.Validate("admin@mct.com", new string('x', 128)).IsValid);
    }

    [Fact]
    public void AuthInputValidator_IndependentlyEnforcesAllRules()
    {
        AuthValidationResult ok = AuthInputValidator.ValidateLogin(new LoginRequest("  admin@mct.local ", "StrongPass1!"));
        Assert.True(ok.IsValid);
        Assert.Empty(ok.Errors);

        AuthValidationResult bad = AuthInputValidator.ValidateLogin(new LoginRequest("admin@localhost", "short"));
        Assert.False(bad.IsValid);
        Assert.Contains(AuthInputValidator.EmailField, bad.Errors.Keys);
        Assert.Contains(AuthInputValidator.PasswordField, bad.Errors.Keys);

        AuthValidationResult controlChar = AuthInputValidator.ValidateLogin(new LoginRequest("admin@mct.local", "ValidPass\r\n123"));
        Assert.False(controlChar.IsValid);
        Assert.Contains(AuthInputValidator.PasswordField, controlChar.Errors.Keys);

        AuthValidationResult longEmail = AuthInputValidator.ValidateLogin(new LoginRequest(new string('a', 95) + "@mct.com", "StrongPass1!"));
        Assert.False(longEmail.IsValid);
        Assert.Contains(AuthInputValidator.EmailField, longEmail.Errors.Keys);

        AuthValidationResult longPassword = AuthInputValidator.ValidateLogin(new LoginRequest("admin@mct.local", new string('p', 129)));
        Assert.False(longPassword.IsValid);
        Assert.Contains(AuthInputValidator.PasswordField, longPassword.Errors.Keys);

        // Spaces are not trimmed on password
        AuthValidationResult spacesPassword = AuthInputValidator.ValidateLogin(new LoginRequest("admin@mct.local", "  pass  "));
        Assert.True(spacesPassword.IsValid);
    }

    [Fact]
    public void PasswordHasher_Uses600kIterationsAndSignalsRehashFor100k()
    {
        string hash600k = PasswordHasher.HashPassword("PayrollAdmin#2026");
        Assert.StartsWith("pbkdf2$600000$", hash600k, StringComparison.Ordinal);

        Assert.True(PasswordHasher.VerifyPassword("PayrollAdmin#2026", hash600k, out bool needsRehash600k));
        Assert.False(needsRehash600k);

        Assert.False(PasswordHasher.VerifyPassword("WrongPassword!", hash600k, out bool needsRehashWrong));
        Assert.False(needsRehashWrong);

        // Legacy 100k PBKDF2 verifies and requests transparent upgrade to 600k
        string hash100k = PasswordHasher.HashPasswordWithIterations("PayrollAdmin#2026", 100_000);
        Assert.StartsWith("pbkdf2$100000$", hash100k, StringComparison.Ordinal);
        Assert.True(PasswordHasher.VerifyPassword("PayrollAdmin#2026", hash100k, out bool needsRehash100k));
        Assert.True(needsRehash100k);
    }

    [Fact]
    public void PasswordHasher_RejectsLegacyUnsaltedSha256AndMalformedHashes()
    {
        string unsaltedSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("PayrollAdmin#2026")));
        Assert.False(PasswordHasher.VerifyPassword("PayrollAdmin#2026", unsaltedSha256, out _));

        // Out-of-bounds iterations
        string lowIter = $"pbkdf2$50000${Convert.ToBase64String(new byte[16])}${Convert.ToBase64String(new byte[32])}";
        string highIter = $"pbkdf2$2500000${Convert.ToBase64String(new byte[16])}${Convert.ToBase64String(new byte[32])}";
        Assert.False(PasswordHasher.VerifyPassword("PayrollAdmin#2026", lowIter, out _));
        Assert.False(PasswordHasher.VerifyPassword("PayrollAdmin#2026", highIter, out _));

        // Malformed Base64 safely returns false (no uncaught FormatException)
        Assert.False(PasswordHasher.VerifyPassword("PayrollAdmin#2026", "pbkdf2$600000$!!!notbase64!!!$!!!notbase64!!!", out _));

        // Wrong salt/hash length
        string badLen = $"pbkdf2$600000${Convert.ToBase64String(new byte[8])}${Convert.ToBase64String(new byte[16])}";
        Assert.False(PasswordHasher.VerifyPassword("PayrollAdmin#2026", badLen, out _));
    }

    [Fact]
    public void TokenGenerator_GeneratesUniqueBase64UrlTokensAnd64CharSha256Hex()
    {
        string t1 = TokenGenerator.GenerateToken();
        string t2 = TokenGenerator.GenerateToken();

        Assert.NotEqual(t1, t2);
        Assert.Equal(43, t1.Length); // 32 bytes -> 43 Base64Url chars without padding
        Assert.DoesNotContain('+', t1);
        Assert.DoesNotContain('/', t1);
        Assert.DoesNotContain('=', t1);

        string h1 = TokenGenerator.ComputeSha256Hex(t1);
        Assert.Equal(64, h1.Length);
        Assert.Equal(h1, h1.ToLowerInvariant());
        Assert.Equal(h1, TokenGenerator.ComputeSha256Hex(t1));
    }
}
