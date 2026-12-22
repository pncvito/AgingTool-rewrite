using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.Modules.Auth;

internal enum PasswordMatch
{
    None = 0,
    Pbkdf2 = 1,
    LegacySha256 = 2,
}

/// <summary>
/// PBKDF2-SHA256 stored as <c>PBKDF2$迭代次数$十六进制盐$十六进制哈希</c>.
/// Legacy unsalted SHA-256 (UTF-8 password, hex or Base64) still verifies and is upgraded by the service.
/// </summary>
internal static class PasswordHasher
{
    private const int MaxIterations = 1_000_000;

    /// <summary>
    /// Built when the type loads, so a missing account pays the same PBKDF2 cost as a wrong password.
    /// </summary>
    private static readonly string DummyHash = Hash(Guid.NewGuid().ToString("N"));

    internal static string Hash(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        var salt = RandomNumberGenerator.GetBytes(AuthConstants.SaltLength);
        var hash = Derive(password, salt, AuthConstants.Pbkdf2Iterations, AuthConstants.HashLength);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{AuthConstants.Pbkdf2HashPrefix}{AuthConstants.Pbkdf2Iterations}${Convert.ToHexString(salt)}${Convert.ToHexString(hash)}");
    }

    internal static string LegacySha256(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(password))).ToLowerInvariant();
    }

    internal static PasswordMatch Verify(string password, string stored)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(stored))
        {
            return PasswordMatch.None;
        }

        if (stored.StartsWith(AuthConstants.Pbkdf2HashPrefix, StringComparison.Ordinal))
        {
            return VerifyPbkdf2(password, stored) ? PasswordMatch.Pbkdf2 : PasswordMatch.None;
        }

        return VerifyLegacy(password, stored) ? PasswordMatch.LegacySha256 : PasswordMatch.None;
    }

    /// <summary>
    /// Spends a PBKDF2 verification when the account does not exist, so missing names are not faster than a wrong password.
    /// </summary>
    internal static void BurnUnknownUserTime(string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return;
        }

        Verify(password, DummyHash);
    }

    private static bool VerifyPbkdf2(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var iterations)
            || iterations < 1
            || iterations > MaxIterations)
        {
            return false;
        }

        if (!TryDecodeHex(parts[2], out var salt) || !TryDecodeHex(parts[3], out var expected))
        {
            return false;
        }

        if (salt.Length != AuthConstants.SaltLength || expected.Length != AuthConstants.HashLength)
        {
            return false;
        }

        var actual = Derive(password, salt, iterations, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static bool VerifyLegacy(string password, string stored)
    {
        var actual = SHA256.HashData(Encoding.UTF8.GetBytes(password));
        byte[] expected;
        try
        {
            if (stored.Length == actual.Length * 2 && IsHex(stored))
            {
                expected = Convert.FromHexString(stored);
            }
            else
            {
                expected = Convert.FromBase64String(stored);
            }
        }
        catch (FormatException)
        {
            return false;
        }

        return expected.Length == actual.Length && CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static byte[] Derive(string password, byte[] salt, int iterations, int length) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, length);

    private static bool TryDecodeHex(string text, out byte[] bytes)
    {
        bytes = [];
        if (text.Length == 0 || (text.Length % 2) != 0 || !IsHex(text))
        {
            return false;
        }

        try
        {
            bytes = Convert.FromHexString(text);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool IsHex(string text)
    {
        foreach (var ch in text)
        {
            var hex = ch is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';
            if (!hex)
            {
                return false;
            }
        }

        return text.Length > 0;
    }
}
