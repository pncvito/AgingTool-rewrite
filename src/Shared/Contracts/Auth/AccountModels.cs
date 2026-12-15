using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgingTool.Shared.Contracts.Auth;

/// <summary>当前登录用户。不含密码哈希和签名。</summary>
public sealed record AccountInfo
{
    public string UserName { get; init; } = "";

    public UserRole Role { get; init; }
}

/// <summary>
/// <c>Data/Auth/accounts.json</c> 的根对象。属性名大小写不敏感（ARCH §3.3）。
/// </summary>
public sealed class AccountFile
{
    private List<AccountRecord> _accounts = [];

    [JsonPropertyName("Accounts")]
    public List<AccountRecord> Accounts
    {
        get => _accounts;
        set => _accounts = value ?? [];
    }
}

/// <summary>一条账号。密码为 PBKDF2 或旧版无盐 SHA256 字符串，签名为 HMAC-SHA256。</summary>
public sealed class AccountRecord
{
    [JsonPropertyName("UserName")]
    public string UserName { get; set; } = "";

    [JsonPropertyName("PasswordHash")]
    public string PasswordHash { get; set; } = "";

    [JsonPropertyName("Role")]
    public UserRole Role { get; set; }

    [JsonPropertyName("Signature")]
    public string Signature { get; set; } = "";

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>登录结果。<c>UsesDefaultPassword</c> 与 SPEC FR-05 的属性名一致。</summary>
public sealed record LoginResult
{
    public bool Success { get; init; }

    public string Message { get; init; } = "";

    public bool UsesDefaultPassword { get; init; }

    public AccountInfo? Account { get; init; }

    public static LoginResult Succeeded(AccountInfo account, bool usesDefaultPassword, string message = "") =>
        new()
        {
            Success = true,
            Account = account,
            UsesDefaultPassword = usesDefaultPassword,
            Message = message,
        };

    public static LoginResult Failed(string message) => new() { Message = message };
}
