using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Modules.Auth;

/// <summary>
/// Account file, PBKDF2 passwords, HMAC signatures, failed-login lock, and the passwordless maintenance login.
/// Failed-login counts live in memory and clear when the process restarts. The maintenance login ignores that lock.
/// </summary>
public sealed class AuthService : IAuthService
{
    private const string AuditCategory = "账号";

    private readonly AccountFileStore _store;
    private readonly TimeProvider _clock;
    private readonly IOperationLog? _operationLog;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private const int MaxTrackedFailureNames = 256;

    private readonly Dictionary<string, int> _failures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _lockedUntil = new(StringComparer.Ordinal);

    private List<AccountRecord> _accounts = [];
    private byte[] _key = [];
    private string? _notice;
    private AccountInfo? _current;

    public AuthService()
        : this(AppContext.BaseDirectory, TimeProvider.System, operationLog: null)
    {
    }

    internal AuthService(string programDirectory, TimeProvider? clock = null, IOperationLog? operationLog = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(programDirectory);
        _store = new AccountFileStore(
            AppPaths.Combine(programDirectory, AppPaths.AccountsFile),
            AppPaths.Combine(programDirectory, AppPaths.AccountsKeyFile));
        _clock = clock ?? TimeProvider.System;
        _operationLog = operationLog;
    }

    public AccountInfo? Current => _current;

    public string? AccountFileNotice => _notice;

    public event Action? CurrentChanged;

    public Task<LoginResult> LoginAsync(
        string userName,
        string password,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return RunAsync(() => LoginWithPassword(userName ?? "", password ?? ""), cancellationToken);
    }

    public Task<LoginResult> LoginWithoutPasswordAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return RunAsync(LoginWithoutPassword, cancellationToken);
    }

    public async Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await RunAsync(Logout, cancellationToken).ConfigureAwait(false);
    }

    public bool HasPermission(Permission permission) =>
        _current is not null && RolePermissions.Grants(_current.Role, permission);

    public IReadOnlyList<AccountInfo> ListAccounts()
    {
        _gate.Wait();
        try
        {
            Reload();
            return _accounts.Select(ToInfo).ToArray();
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<OperationResult> ChangeOwnPasswordAsync(
        string oldPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return RunAsync(() => (ChangeOwnPassword(oldPassword ?? "", newPassword ?? ""), false), cancellationToken);
    }

    public Task<OperationResult> AddAccountAsync(
        string userName,
        string password,
        UserRole role,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return RunAsync(() => (AddAccount(userName, password, role), false), cancellationToken);
    }

    public Task<OperationResult> DeleteAccountAsync(string userName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return RunAsync(() => (DeleteAccount(userName), false), cancellationToken);
    }

    public Task<OperationResult> ResetPasswordAsync(
        string userName,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return RunAsync(() => (ResetPassword(userName, newPassword ?? ""), false), cancellationToken);
    }

    /// <summary>
    /// Runs <paramref name="action"/> under the gate and raises <see cref="CurrentChanged"/> after the gate is released.
    /// </summary>
    private async Task<T> RunAsync<T>(Func<(T Result, bool RaiseCurrentChanged)> action, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        T result;
        var raise = false;
        try
        {
            (result, raise) = action();
        }
        finally
        {
            _gate.Release();
        }

        if (raise)
        {
            CurrentChanged?.Invoke();
        }

        return result;
    }

    private (LoginResult Result, bool RaiseCurrentChanged) LoginWithPassword(string name, string password)
    {
        Reload();
        if (name.Length == 0)
        {
            return (FailLogin(name, "用户名或密码错误。"), false);
        }

        if (IsLocked(name))
        {
            return (FailLogin(name, "账号已锁定，请 1 分钟后再试。"), false);
        }

        var account = Find(name);
        if (account is null)
        {
            PasswordHasher.BurnUnknownUserTime(password);
            RegisterFailure(name);
            return (FailLogin(name, "用户名或密码错误。"), false);
        }

        if (!AccountSigner.Verify(account, RequireKey()))
        {
            PasswordHasher.BurnUnknownUserTime(password);
            return (FailLogin(name, "账号签名校验未通过。"), false);
        }

        var match = PasswordHasher.Verify(password, account.PasswordHash);
        if (match == PasswordMatch.None)
        {
            RegisterFailure(name);
            return (FailLogin(name, "用户名或密码错误。"), false);
        }

        if (match == PasswordMatch.LegacySha256)
        {
            account.PasswordHash = PasswordHasher.Hash(password);
            account.Signature = AccountSigner.Sign(account, RequireKey());
            _store.Save(_accounts);
        }

        ClearFailures(name);
        var usesDefault = IsBuiltIn(account.UserName) && password == AuthConstants.DefaultAdminPassword;
        var detail = usesDefault ? "使用初始密码登录。" : "登录成功。";
        return (CompleteLogin(account, usesDefault, "登录", detail), true);
    }

    private (LoginResult Result, bool RaiseCurrentChanged) LoginWithoutPassword()
    {
        Reload();
        var admin = _accounts.FirstOrDefault(account => IsBuiltIn(account.UserName));
        if (admin is null)
        {
            const string message = "找不到内置管理员，无法免密登录。";
            TryAudit(LoginEntry(AuthConstants.BuiltInAdmin, "免密登录", message, success: false));
            return (LoginResult.Failed(message), false);
        }

        var signatureOk = AccountSigner.Verify(admin, RequireKey());
        if (!signatureOk)
        {
            TryAudit(LoginEntry(admin.UserName, "免密登录", "警告：管理员账号签名校验失败，维护快捷键仍允许登录。", success: false));
        }

        var match = PasswordHasher.Verify(AuthConstants.DefaultAdminPassword, admin.PasswordHash);
        if (signatureOk && match == PasswordMatch.LegacySha256)
        {
            admin.PasswordHash = PasswordHasher.Hash(AuthConstants.DefaultAdminPassword);
            admin.Signature = AccountSigner.Sign(admin, RequireKey());
            _store.Save(_accounts);
        }

        return (CompleteLogin(
            admin,
            match != PasswordMatch.None,
            "免密登录",
            "维护快捷键 Ctrl+Shift+Alt+F8 免密登录管理员。"), true);
    }

    private (bool Changed, bool RaiseCurrentChanged) Logout()
    {
        if (_current is null)
        {
            return (false, false);
        }

        _current = null;
        return (true, true);
    }

    private OperationResult ChangeOwnPassword(string oldPassword, string newPassword)
    {
        if (_current is null)
        {
            return OperationResult.Fail("请先登录。");
        }

        if (newPassword.Length == 0)
        {
            return OperationResult.Fail("密码不能为空。");
        }

        Reload();
        var account = Find(_current.UserName);
        if (account is null)
        {
            return OperationResult.Fail("账号不存在。");
        }

        if (!AccountSigner.Verify(account, RequireKey()))
        {
            return OperationResult.Fail("账号签名校验失败，拒绝修改密码。");
        }

        if (PasswordHasher.Verify(oldPassword, account.PasswordHash) == PasswordMatch.None)
        {
            return OperationResult.Fail("原密码不正确。");
        }

        ReplacePassword(account, newPassword);
        return OperationResult.Ok("密码已修改。");
    }

    private OperationResult AddAccount(string? userName, string? password, UserRole role)
    {
        if (!HasPermission(Permission.ManageAccounts))
        {
            return OperationResult.Fail("需要管理员权限。");
        }

        if (!Enum.IsDefined(role))
        {
            return OperationResult.Fail("角色无效。");
        }

        var name = userName?.Trim() ?? "";
        if (name.Length == 0)
        {
            return OperationResult.Fail("用户名不能为空。");
        }

        if (name.Length > AuthConstants.MaxUserNameLength)
        {
            return OperationResult.Fail("用户名不能超过 32 个字符。");
        }

        if (string.IsNullOrEmpty(password))
        {
            return OperationResult.Fail("密码不能为空。");
        }

        Reload();
        if (Find(name) is not null)
        {
            return OperationResult.Fail("用户名已存在。");
        }

        var account = new AccountRecord
        {
            UserName = name,
            PasswordHash = PasswordHasher.Hash(password),
            Role = role,
        };
        account.Signature = AccountSigner.Sign(account, RequireKey());
        _accounts.Add(account);
        _store.Save(_accounts);
        return OperationResult.Ok("账号已添加。");
    }

    private OperationResult DeleteAccount(string? userName)
    {
        if (!HasPermission(Permission.ManageAccounts))
        {
            return OperationResult.Fail("需要管理员权限。");
        }

        var name = userName?.Trim() ?? "";
        if (name.Length == 0)
        {
            return OperationResult.Fail("用户名不能为空。");
        }

        Reload();
        var account = Find(name);
        if (account is null)
        {
            return OperationResult.Fail("账号不存在。");
        }

        if (_current is not null && NamesEqual(account.UserName, _current.UserName))
        {
            return OperationResult.Fail("不能删除当前登录用户。");
        }

        if (IsBuiltIn(account.UserName))
        {
            return OperationResult.Fail("不能删除内置管理员。");
        }

        if (account.Role == UserRole.Admin && CountValidAdmins(account) == 0)
        {
            return OperationResult.Fail("必须保留至少一名管理员。");
        }

        _accounts.RemoveAll(item => NamesEqual(item.UserName, account.UserName));
        _store.Save(_accounts);
        return OperationResult.Ok("账号已删除。");
    }

    private OperationResult ResetPassword(string? userName, string newPassword)
    {
        if (!HasPermission(Permission.ManageAccounts))
        {
            return OperationResult.Fail("需要管理员权限。");
        }

        if (newPassword.Length == 0)
        {
            return OperationResult.Fail("密码不能为空。");
        }

        var name = userName?.Trim() ?? "";
        if (name.Length == 0)
        {
            return OperationResult.Fail("用户名不能为空。");
        }

        Reload();
        var account = Find(name);
        if (account is null)
        {
            return OperationResult.Fail("账号不存在。");
        }

        if (!AccountSigner.Verify(account, RequireKey()))
        {
            return OperationResult.Fail("账号签名校验失败，拒绝重置密码。");
        }

        if (_current is not null && NamesEqual(account.UserName, _current.UserName))
        {
            return OperationResult.Fail("不能重置当前登录用户的密码，请修改自己的密码。");
        }

        ReplacePassword(account, newPassword);
        return OperationResult.Ok("密码已重置。");
    }

    private void ReplacePassword(AccountRecord account, string newPassword)
    {
        account.PasswordHash = PasswordHasher.Hash(newPassword);
        account.Signature = AccountSigner.Sign(account, RequireKey());
        _store.Save(_accounts);
    }

    private LoginResult CompleteLogin(AccountRecord account, bool usesDefaultPassword, string action, string detail)
    {
        var info = ToInfo(account);
        _current = info;
        var message = usesDefaultPassword ? "当前仍是初始密码，请尽快修改。" : "";
        TryAudit(LoginEntry(account.UserName, action, detail, success: true));
        return LoginResult.Succeeded(info, usesDefaultPassword, message);
    }

    private LoginResult FailLogin(string userName, string message)
    {
        var result = LoginResult.Failed(message);
        TryAudit(LoginEntry(userName, "登录", message, success: false));
        return result;
    }

    private void Reload()
    {
        var load = _store.Load(_key.Length == AuthConstants.AccountsKeyBytes ? _key : null);
        _accounts = load.Accounts;
        _key = load.Key;
        if (string.IsNullOrEmpty(load.Notice)
            || string.Equals(load.Notice, _notice, StringComparison.Ordinal))
        {
            return;
        }

        _notice = load.Notice;
        TryAudit(LoginEntry(AuditUsers.System, "账号文件校验", load.Notice, success: false));
    }

    private int CountValidAdmins(AccountRecord except) =>
        _accounts.Count(account => !ReferenceEquals(account, except)
            && account.Role == UserRole.Admin
            && AccountSigner.Verify(account, RequireKey()));

    private bool IsLocked(string userName)
    {
        var key = FailureKey(userName);
        if (!_lockedUntil.TryGetValue(key, out var until))
        {
            return false;
        }

        if (_clock.GetUtcNow() >= until)
        {
            _lockedUntil.Remove(key);
            _failures.Remove(key);
            return false;
        }

        return true;
    }

    private void RegisterFailure(string userName)
    {
        var key = FailureKey(userName);
        if (!_failures.ContainsKey(key) && _failures.Count >= MaxTrackedFailureNames)
        {
            return;
        }

        var count = _failures.GetValueOrDefault(key) + 1;
        _failures[key] = count;
        if (count >= AuthConstants.MaxFailedLogins)
        {
            _lockedUntil[key] = _clock.GetUtcNow().Add(AuthConstants.LoginLockout);
        }
    }

    private void ClearFailures(string userName)
    {
        var key = FailureKey(userName);
        _failures.Remove(key);
        _lockedUntil.Remove(key);
    }

    private AccountRecord? Find(string userName) =>
        _accounts.FirstOrDefault(account => NamesEqual(account.UserName, userName));

    private byte[] RequireKey()
    {
        if (_key.Length != AuthConstants.AccountsKeyBytes)
        {
            throw new InvalidOperationException("账号密钥尚未载入。");
        }

        return _key;
    }

    private void TryAudit(OperationLogWrite entry)
    {
        if (_operationLog is null)
        {
            return;
        }

        try
        {
            _operationLog.Record(entry);
        }
        catch (NotImplementedException)
        {
            // The Audit module still has the T4 placeholder. Recording starts when that placeholder is replaced.
        }
    }

    private static OperationLogWrite LoginEntry(string userName, string action, string detail, bool success) =>
        new()
        {
            Category = AuditCategory,
            Action = action,
            Detail = detail,
            Success = success,
            UserName = string.IsNullOrEmpty(userName) ? AuditUsers.System : userName,
        };

    private static AccountInfo ToInfo(AccountRecord account) =>
        new()
        {
            UserName = account.UserName,
            Role = account.Role,
        };

    private static bool IsBuiltIn(string userName) =>
        NamesEqual(userName, AuthConstants.BuiltInAdmin);

    private static bool NamesEqual(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static string FailureKey(string userName) => userName.ToUpperInvariant();
}
