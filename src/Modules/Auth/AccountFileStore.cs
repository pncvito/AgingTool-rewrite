using System.Text.Json;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Modules.Auth;

internal sealed record AccountLoad(List<AccountRecord> Accounts, byte[] Key, string? Notice);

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

    internal AccountLoad Load()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_accountsPath)!);

        var keyExisted = File.Exists(_keyPath);
        var accountsExisted = File.Exists(_accountsPath);
        var keyReset = false;
        byte[] key;
        if (keyExisted && AccountSigner.TryReadKey(_keyPath, out key))
        {
            // Existing hex key.
        }
        else
        {
            if (keyExisted)
            {
                Backup(_keyPath);
                keyReset = true;
            }

            key = AccountSigner.CreateKey();
            WriteAtomic(_keyPath, AccountSigner.FormatKey(key));
        }

        var accountsCorrupt = false;
        var accountsReset = false;
        List<AccountRecord> accounts;
        if (!accountsExisted)
        {
            accountsReset = true;
            accounts = [];
        }
        else if (!TryReadAccounts(out accounts))
        {
            accountsCorrupt = true;
            accountsReset = true;
            Backup(_accountsPath);
            accounts = [];
        }

        string? notice = null;
        if (accountsReset)
        {
            accounts = [CreateBuiltInAdmin(key)];
            Save(accounts);
            var fresh = !keyExisted && !accountsExisted && !keyReset && !accountsCorrupt;
            if (!fresh)
            {
                notice = "账号文件校验：账号文件缺失或损坏，已恢复默认管理员 admin。";
            }
        }
        else if (keyReset || !keyExisted)
        {
            notice = "账号文件校验：账号密钥缺失或损坏，已重新生成，原账号签名无法通过。";
        }

        return new AccountLoad(accounts, key, notice);
    }

    internal void Save(IReadOnlyList<AccountRecord> accounts)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_accountsPath)!);
        WriteAtomic(_accountsPath, JsonSerializer.Serialize(accounts, AccountJson.Options));
    }

    private bool TryReadAccounts(out List<AccountRecord> accounts)
    {
        accounts = [];
        try
        {
            var json = File.ReadAllText(_accountsPath);
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            var list = JsonSerializer.Deserialize<List<AccountRecord>>(json, AccountJson.Options);
            if (list is null)
            {
                return false;
            }

            foreach (var account in list)
            {
                if (account is null)
                {
                    continue;
                }

                account.UserName ??= "";
                account.PasswordHash ??= "";
                account.Signature ??= "";
                accounts.Add(account);
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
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

    private static void Backup(string path)
    {
        var bytes = File.ReadAllBytes(path);
        AtomicFile.WriteAllBytesAsync(path + ".corrupt", bytes).GetAwaiter().GetResult();
    }

    private static void WriteAtomic(string path, string contents) =>
        AtomicFile.WriteAllTextAsync(path, contents).GetAwaiter().GetResult();
}
