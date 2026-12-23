using System.Security.Cryptography;

namespace MCT.PayrollAttendance.Services.Auth;

/// <summary>
/// Generates cryptographically random temporary passwords for new or reset user accounts.
/// </summary>
public interface ISecurePasswordGenerator
{
    string Generate();
}

/// <summary>
/// Default cryptographic 12-character password generator using <see cref="RandomNumberGenerator"/>.
/// </summary>
public sealed class SecurePasswordGenerator : ISecurePasswordGenerator
{
    public const int DefaultLength = 12;

    private const string UppercaseChars = "ABCDEFGHJKLMNPQRSTUVWXYZ"; // A-Z excluding O, I
    private const string LowercaseChars = "abcdefghijkmnopqrstuvwxyz"; // a-z excluding l
    private const string DigitChars = "23456789"; // 2-9 (excludes 0, 1)
    private const string SymbolChars = "!@#$%^&*-_=+?";
    private static readonly string AllChars = UppercaseChars + LowercaseChars + DigitChars + SymbolChars;

    public string Generate()
    {
        Span<char> chars = stackalloc char[DefaultLength];
        chars[0] = PickChar(UppercaseChars);
        chars[1] = PickChar(LowercaseChars);
        chars[2] = PickChar(DigitChars);
        chars[3] = PickChar(SymbolChars);

        for (int i = 4; i < DefaultLength; i++)
        {
            chars[i] = PickChar(AllChars);
        }

        // Fisher-Yates shuffle across all 12 positions
        for (int i = DefaultLength - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }

        return new string(chars);
    }

    private static char PickChar(string alphabet)
    {
        return alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
    }
}
