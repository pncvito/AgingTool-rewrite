using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.Modules.Auth;

/// <summary>
/// HMAC-SHA256 over a length-prefixed payload of user name, password hash, and role name.
/// The signature is lowercase hex. The key file is 32 random bytes written as hex.
/// </summary>
internal static class AccountSigner
{
    internal static byte[] CreateKey() => RandomNumberGenerator.GetBytes(AuthConstants.AccountsKeyBytes);

    internal static string FormatKey(byte[] key) => Convert.ToHexString(key).ToLowerInvariant();

    internal static bool TryReadKey(string path, out byte[] key)
    {
        key = [];
        var text = File.ReadAllText(path).Trim();
        if (text.Length != AuthConstants.AccountsKeyBytes * 2)
        {
            return false;
        }

        try
        {
            key = Convert.FromHexString(text);
        }
        catch (FormatException)
        {
            return false;
        }

        return key.Length == AuthConstants.AccountsKeyBytes;
    }

    internal static string Sign(AccountRecord account, byte[] key) =>
        Convert.ToHexString(Mac(account, key)).ToLowerInvariant();

    internal static bool Verify(AccountRecord account, byte[] key)
    {
        if (key.Length != AuthConstants.AccountsKeyBytes || string.IsNullOrEmpty(account.Signature))
        {
            return false;
        }

        byte[] actual;
        try
        {
            actual = Convert.FromHexString(account.Signature.Trim());
        }
        catch (FormatException)
        {
            return false;
        }

        var expected = Mac(account, key);
        return actual.Length == expected.Length && CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static byte[] Mac(AccountRecord account, byte[] key)
    {
        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(Payload(account)));
    }

    internal static string Payload(AccountRecord account)
    {
        var name = account.UserName ?? "";
        var hash = account.PasswordHash ?? "";
        var role = Enum.IsDefined(account.Role) ? account.Role.ToString() : ((int)account.Role).ToString(CultureInfo.InvariantCulture);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"v1\n{name.Length}:{name}\n{hash.Length}:{hash}\n{role}");
    }
}
