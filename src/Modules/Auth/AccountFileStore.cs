using System.Text.Json;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Modules.Auth;

internal sealed record AccountLoad(List<AccountRecord> Accounts, byte[] Key, string? Notice, bool NoticeIsWarning = false);

/// <summary>
/// Reads and writes <c>accounts.json</c> (a JSON array) and <c>accounts.key</c>.
/// A missing accounts file is a first run when the key is also missing, and a recovery when the key is already there.
/// <c>Data/Auth/settings.json</c> is not read.
/// </summary>
internal sealed class AccountFileStore
{
    private readonly string _accountsPath;
    private readonly string _keyPath;

    internal AccountFileStore(string accountsPath, string keyPath)
    {
        _accountsPath = accountsPath;
        _keyPath = keyPath;
    }

    /// <param name="residentKey">
    /// Key already loaded in this process. When the key file disappears while running, this key is kept
    /// and the accounts are not re-signed.
    /// </param>
    internal async Task<AccountLoad> LoadAsync(byte[]? residentKey, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_accountsPath)!);

        var keyExisted = File.Exists(_keyPath);
        var accountsExisted = File.Exists(_accountsPath);
        var keepResident = residentKey is { Length: AuthConstants.AccountsKeyBytes } && !keyExisted;
        byte[] key;
        var keyRebuilt = false;
        if (keepResident)
        {
            key = residentKey!;
        }
        else if (keyExisted && await TryReadKeyAsync(cancellationToken).ConfigureAwait(false) is { } existing)
        {
            key = existing;
        }
        else
        {
            if (keyExisted)
            {
                await BackupAsync(_keyPath, cancellationToken).ConfigureAwait(false);
            }

            key = AccountSigner.CreateKey();
            await WriteAtomicAsync(_keyPath, AccountSigner.FormatKey(key), cancellationToken).ConfigureAwait(false);
            keyRebuilt = true;
        }

        var accountsCorrupt = false;
        var accountsReset = false;
        List<AccountRecord> accounts;
        if (!accountsExisted)
        {
            accountsReset = true;
            accounts = [];
        }
        else
        {
            var loaded = await TryReadAccountsAsync(cancellationToken).ConfigureAwait(false);
            if (loaded is null)
            {
                accountsCorrupt = true;
                accountsReset = true;
                await BackupAsync(_accountsPath, cancellationToken).ConfigureAwait(false);
                accounts = [];
            }
            else
            {
                accounts = loaded;
            }
        }

        string? notice = null;
        var noticeIsWarning = false;
        if (accountsReset)
        {
            accounts = [CreateBuiltInAdmin(key)];
            await SaveAsync(accounts, cancellationToken).ConfigureAwait(false);
            var fresh = !keyExisted && !accountsExisted && !accountsCorrupt;
            if (!fresh)
            {
                notice = "账号文件校验：账号文件缺失或损坏，已恢复默认管理员 admin。";
                noticeIsWarning = true;
            }
        }
        else if (ResignAccounts(accounts, key, keyRebuilt))
        {
            await SaveAsync(accounts, cancellationToken).ConfigureAwait(false);
            notice = keyRebuilt
                ? "账号文件校验：账号密钥缺失或损坏，已为现有账号重新签名。"
                : "账号文件校验：发现未签名的账号，已补写签名。";
            noticeIsWarning = true;
        }

        return new AccountLoad(accounts, key, notice, noticeIsWarning);
    }

    /// <summary>
    /// A rebuilt key re-signs every account. A file re-signs in place only when every signature is
    /// missing or JSON null. An empty string is a signature that is present, so it is left as-is.
    /// </summary>
    private static bool ResignAccounts(List<AccountRecord> accounts, byte[] key, bool keyRebuilt)
    {
        var anyPresent = accounts.Exists(static account => account.Signature is not null);
        if (!keyRebuilt && anyPresent)
        {
            return false;
        }

        if (accounts.Count == 0)
        {
            return false;
        }

        foreach (var account in accounts)
        {
            account.Signature = AccountSigner.Sign(account, key);
        }

        return true;
    }

    internal Task SaveAsync(IReadOnlyList<AccountRecord> accounts, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_accountsPath)!);
        return WriteAtomicAsync(_accountsPath, JsonSerializer.Serialize(accounts, AccountJson.Options), cancellationToken);
    }

    private async Task<byte[]?> TryReadKeyAsync(CancellationToken cancellationToken)
    {
        try
        {
            var text = (await File.ReadAllTextAsync(_keyPath, cancellationToken).ConfigureAwait(false)).Trim();
            if (text.Length != AuthConstants.AccountsKeyBytes * 2)
            {
                return null;
            }

            var key = Convert.FromHexString(text);
            return key.Length == AuthConstants.AccountsKeyBytes ? key : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private async Task<List<AccountRecord>?> TryReadAccountsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var json = await File.ReadAllTextAsync(_accountsPath, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            var list = JsonSerializer.Deserialize<List<AccountRecord>>(json, AccountJson.Options);
            if (list is null)
            {
                return null;
            }

            var accounts = new List<AccountRecord>();
            foreach (var account in list)
            {
                if (account is null)
                {
                    continue;
                }

                account.UserName ??= "";
                account.PasswordHash ??= "";
                accounts.Add(account);
            }

            ApplySignaturePresence(json, accounts);
            return accounts;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The model default for a missing <c>Signature</c> is an empty string. Restore null for a missing
    /// or JSON null property so an empty string stays distinct.
    /// </summary>
    private static void ApplySignaturePresence(string json, List<AccountRecord> accounts)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var index = 0;
        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (element.ValueKind is JsonValueKind.Null)
            {
                continue;
            }

            if (index >= accounts.Count)
            {
                break;
            }

            accounts[index].Signature = ReadSignature(element)!;
            index++;
        }
    }

    private static string? ReadSignature(JsonElement account)
    {
        foreach (var property in account.EnumerateObject())
        {
            if (!property.Name.Equals("Signature", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (property.Value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            if (property.Value.ValueKind == JsonValueKind.String)
            {
                return property.Value.GetString() ?? "";
            }

            return property.Value.GetRawText();
        }

        return null;
    }

    private static AccountRecord CreateBuiltInAdmin(byte[] key)
    {
        var account = new AccountRecord
        {
            UserName = AuthConstants.BuiltInAdmin,
            PasswordHash = PasswordHasher.Hash(AuthConstants.DefaultAdminPassword),
            Role = UserRole.Admin,
        };
        account.Signature = AccountSigner.Sign(account, key);
        return account;
    }

    private static async Task BackupAsync(string path, CancellationToken cancellationToken)
    {
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        await AtomicFile.WriteAllBytesAsync(path + ".corrupt", bytes, cancellationToken).ConfigureAwait(false);
    }

    private static Task WriteAtomicAsync(string path, string contents, CancellationToken cancellationToken) =>
        AtomicFile.WriteAllTextAsync(path, contents, cancellationToken);
}
