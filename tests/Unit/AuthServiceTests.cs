using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgingTool.Modules.Auth;
using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Tests.Unit;

public class AuthServiceTests
{
    [Fact]
    public async Task AC_01_2_first_run_creates_only_the_default_admin()
    {
        using var world = new Fixture();

        Assert.False(world.Auth.HasPermission(Permission.ViewStatus));
        Assert.Null(world.Auth.Current);
        Assert.Null(world.Auth.AccountFileNotice);

        var accounts = await world.Auth.ListAccountsAsync();

        var only = Assert.Single(accounts);
        Assert.Equal(AuthConstants.BuiltInAdmin, only.UserName);
        Assert.Equal(UserRole.Admin, only.Role);
        Assert.Null(world.Auth.AccountFileNotice);
        Assert.False(File.Exists(Path.Combine(world.Root, "Data", "Auth", "settings.json")));

        using var document = JsonDocument.Parse(File.ReadAllText(world.AccountsPath));
        Assert.Equal(JsonValueKind.Array, document.RootElement.ValueKind);
        Assert.Equal(1, document.RootElement.GetArrayLength());

        var key = File.ReadAllText(world.KeyPath).Trim();
        Assert.Equal(AuthConstants.AccountsKeyBytes * 2, key.Length);
        Assert.Equal(AuthConstants.AccountsKeyBytes, Convert.FromHexString(key).Length);
    }

    [Fact]
    public async Task AC_02_1_new_passwords_are_pbkdf2_and_reject_a_wrong_password()
    {
        using var world = new Fixture();

        var login = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        var wrong = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, "not-admin");

        Assert.True(login.Success);
        Assert.False(wrong.Success);
        var stored = ReadAccounts(world.AccountsPath).Single().PasswordHash;
        Assert.StartsWith(AuthConstants.Pbkdf2HashPrefix, stored, StringComparison.Ordinal);
        var parts = stored.Split('$');
        Assert.Equal(["PBKDF2", AuthConstants.Pbkdf2Iterations.ToString(), parts[2], parts[3]], parts);
        Assert.Equal(AuthConstants.SaltLength, Convert.FromHexString(parts[2]).Length);
        Assert.Equal(AuthConstants.HashLength, Convert.FromHexString(parts[3]).Length);
        Assert.Contains("\"Role\": \"Admin\"", File.ReadAllText(world.AccountsPath), StringComparison.Ordinal);
        Assert.Equal("2", JsonSerializer.Serialize(UserRole.Admin, JsonOptions.Default));
    }

    [Fact]
    public void Legacy_sha256_accepts_hex_and_base64()
    {
        const string password = "secret";
        var hex = PasswordHasher.LegacySha256(password);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(password));

        Assert.Equal(Convert.ToHexString(bytes).ToLowerInvariant(), hex);
        Assert.Equal(PasswordMatch.LegacySha256, PasswordHasher.Verify(password, hex));
        Assert.Equal(PasswordMatch.LegacySha256, PasswordHasher.Verify(password, hex.ToUpperInvariant()));
        Assert.Equal(PasswordMatch.LegacySha256, PasswordHasher.Verify(password, Convert.ToBase64String(bytes)));
        Assert.Equal(PasswordMatch.None, PasswordHasher.Verify("other", hex));
        Assert.Equal(PasswordMatch.None, PasswordHasher.Verify("", hex));
    }

    [Fact]
    public async Task Legacy_sha256_password_upgrades_to_pbkdf2_after_a_successful_login()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        Assert.True(AccountSigner.TryReadKey(world.KeyPath, out var key));

        const string oldPassword = "old-pass";
        var legacyHex = PasswordHasher.LegacySha256(oldPassword);
        var legacy = new AccountRecord
        {
            UserName = "old",
            PasswordHash = legacyHex,
            Role = UserRole.Operator,
        };
        legacy.Signature = AccountSigner.Sign(legacy, key);
        var accounts = ReadAccounts(world.AccountsPath);
        accounts.Add(legacy);
        WriteAccounts(world.AccountsPath, accounts);

        var wrong = await world.Auth.LoginAsync("old", "nope");
        Assert.False(wrong.Success);
        Assert.Contains(legacyHex, File.ReadAllText(world.AccountsPath), StringComparison.OrdinalIgnoreCase);

        var upgraded = await world.Auth.LoginAsync("old", oldPassword);
        Assert.True(upgraded.Success);
        Assert.Equal(UserRole.Operator, upgraded.Account!.Role);
        var stored = ReadAccounts(world.AccountsPath).Single(account => account.UserName == "old");
        Assert.StartsWith(AuthConstants.Pbkdf2HashPrefix, stored.PasswordHash, StringComparison.Ordinal);
        Assert.DoesNotContain(legacyHex, File.ReadAllText(world.AccountsPath), StringComparison.OrdinalIgnoreCase);

        var restarted = world.Restart();
        var again = await restarted.LoginAsync("old", oldPassword);
        Assert.True(again.Success);
        var admin = await restarted.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        Assert.True(admin.Success);
    }

    [Fact]
    public async Task AC_02_2_empty_passwords_are_rejected_for_create_change_and_reset()
    {
        using var world = new Fixture();
        var login = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        Assert.True(login.Success);

        var blankName = await world.Auth.AddAccountAsync("   ", "secret", UserRole.Operator);
        var emptyPassword = await world.Auth.AddAccountAsync("op", "", UserRole.Operator);
        var emptyChange = await world.Auth.ChangeOwnPasswordAsync(AuthConstants.DefaultAdminPassword, "");
        var wrongOld = await world.Auth.ChangeOwnPasswordAsync("wrong", "next-secret");
        var emptyReset = await world.Auth.ResetPasswordAsync("op", "");

        Assert.False(blankName.Success);
        Assert.Contains("不能为空", blankName.Message, StringComparison.Ordinal);
        Assert.False(emptyPassword.Success);
        Assert.Contains("不能为空", emptyPassword.Message, StringComparison.Ordinal);
        Assert.False(emptyChange.Success);
        Assert.Contains("不能为空", emptyChange.Message, StringComparison.Ordinal);
        Assert.False(wrongOld.Success);
        Assert.Contains("原密码", wrongOld.Message, StringComparison.Ordinal);
        Assert.False(emptyReset.Success);
        Assert.Contains("不能为空", emptyReset.Message, StringComparison.Ordinal);

        var stillDefault = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        Assert.True(stillDefault.Success);
        Assert.Single(ReadAccounts(world.AccountsPath));
    }

    [Fact]
    public async Task AC_03_1_tampered_role_or_hash_cannot_login_change_or_reset()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        var json = File.ReadAllText(world.AccountsPath).Replace(
            "\"Role\": \"Admin\"",
            "\"Role\": \"Engineer\"",
            StringComparison.Ordinal);
        File.WriteAllText(world.AccountsPath, json);

        var login = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        var change = await world.Auth.ChangeOwnPasswordAsync(AuthConstants.DefaultAdminPassword, "next");
        var reset = await world.Auth.ResetPasswordAsync(AuthConstants.BuiltInAdmin, "next");
        var shortcut = await world.Auth.LoginWithoutPasswordAsync();

        Assert.False(login.Success);
        Assert.Contains("签名", login.Message, StringComparison.Ordinal);
        Assert.True(shortcut.Success);
        Assert.Equal(AuthConstants.BuiltInAdmin, shortcut.Account!.UserName);
        Assert.Contains(world.Log.Entries, entry => (entry.Detail ?? "").Contains("警告", StringComparison.Ordinal)
            && (entry.Detail ?? "").Contains("签名", StringComparison.Ordinal));
        Assert.False(change.Success);
        Assert.Contains("签名", change.Message, StringComparison.Ordinal);
        Assert.False(reset.Success);
        Assert.Contains("签名", reset.Message, StringComparison.Ordinal);
        Assert.Contains(world.Log.Entries, entry => (entry.Detail ?? "").Contains("签名", StringComparison.Ordinal));
        Assert.Contains("\"Role\": \"Engineer\"", File.ReadAllText(world.AccountsPath), StringComparison.Ordinal);

        var hashJson = File.ReadAllText(world.AccountsPath);
        const string hashMarker = "\"PasswordHash\": \"";
        var hashAt = hashJson.IndexOf(hashMarker, StringComparison.Ordinal);
        Assert.True(hashAt >= 0);
        var hashChar = hashAt + hashMarker.Length;
        var flipped = hashJson[hashChar] == 'A' ? 'B' : 'A';
        hashJson = hashJson.Remove(hashChar, 1).Insert(hashChar, flipped.ToString());
        File.WriteAllText(world.AccountsPath, hashJson);
        var hashLogin = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        Assert.False(hashLogin.Success);
        Assert.Contains("签名", hashLogin.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AC_03_2_deleting_the_accounts_file_restores_default_admin_and_audits_it()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        File.Delete(world.AccountsPath);

        var restarted = world.Restart();
        var login = await restarted.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);

        Assert.True(login.Success);
        Assert.True(login.UsesDefaultPassword);
        Assert.Equal(UserRole.Admin, login.Account!.Role);
        Assert.NotNull(restarted.AccountFileNotice);
        Assert.Contains("校验", restarted.AccountFileNotice, StringComparison.Ordinal);
        Assert.Contains(world.Log.Entries, entry => entry.Action.Contains("校验", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Corrupt_accounts_file_is_backed_up_and_the_default_admin_is_restored()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        File.WriteAllText(world.AccountsPath, "{ \"not\": \"an array\" }");

        var restarted = world.Restart();
        var login = await restarted.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);

        Assert.True(login.Success);
        Assert.Contains("校验", restarted.AccountFileNotice, StringComparison.Ordinal);
        Assert.Contains("an array", File.ReadAllText(world.AccountsPath + ".corrupt"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_key_does_not_trust_the_existing_accounts()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        Assert.True((await world.Auth.AddAccountAsync("op", "op-pass", UserRole.Operator)).Success);
        File.Delete(world.KeyPath);

        var restarted = world.Restart();
        var admin = await restarted.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        var op = await restarted.LoginAsync("op", "op-pass");

        Assert.True(admin.Success);
        Assert.True(op.Success);
        Assert.Equal(UserRole.Operator, op.Account!.Role);
        Assert.NotNull(restarted.AccountFileNotice);
        Assert.Contains("密钥", restarted.AccountFileNotice, StringComparison.Ordinal);
        Assert.Contains("校验", restarted.AccountFileNotice, StringComparison.Ordinal);
        Assert.Contains(world.Log.Entries, entry => entry.Action.Contains("校验", StringComparison.Ordinal));
        Assert.True(AccountSigner.TryReadKey(world.KeyPath, out var key));
        Assert.All(ReadAccounts(world.AccountsPath), account => Assert.True(AccountSigner.Verify(account, key)));
    }

    [Fact]
    public async Task Corrupt_key_re_signs_existing_accounts()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        File.WriteAllText(world.KeyPath, "not-a-key");

        var restarted = world.Restart();
        var login = await restarted.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);

        Assert.True(login.Success);
        Assert.Contains("密钥", restarted.AccountFileNotice, StringComparison.Ordinal);
        Assert.Contains("not-a-key", File.ReadAllText(world.KeyPath + ".corrupt"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unsigned_record_among_signed_accounts_stays_unsigned_and_cannot_log_in()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        Assert.True((await world.Auth.AddAccountAsync("eng", "eng-pass", UserRole.Engineer)).Success);

        var stored = ReadAccounts(world.AccountsPath);
        stored.Add(new AccountRecord
        {
            UserName = "evil",
            PasswordHash = PasswordHasher.Hash("evil-pass"),
            Role = UserRole.Admin,
            Signature = "",
        });
        WriteAccounts(world.AccountsPath, stored);

        var restarted = world.Restart();
        var evil = await restarted.LoginAsync("evil", "evil-pass");
        var admin = await restarted.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        var engineer = await restarted.LoginAsync("eng", "eng-pass");

        Assert.False(evil.Success);
        Assert.Contains("签名校验未通过", evil.Message, StringComparison.Ordinal);
        Assert.True(admin.Success);
        Assert.True(engineer.Success);
        var reread = ReadAccounts(world.AccountsPath);
        Assert.Equal("", reread.Single(account => account.UserName == "evil").Signature);
        Assert.Contains(reread, account => account.UserName == "admin" && !string.IsNullOrWhiteSpace(account.Signature));
        Assert.Contains(reread, account => account.UserName == "eng" && !string.IsNullOrWhiteSpace(account.Signature));
        Assert.Null(restarted.AccountFileNotice);
    }

    [Fact]
    public async Task Unsigned_old_accounts_are_signed_in_place()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        Assert.True((await world.Auth.AddAccountAsync("op", "op-pass", UserRole.Operator)).Success);
        RemoveSignatureProperties(world.AccountsPath);

        var restarted = world.Restart();
        var admin = await restarted.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        var op = await restarted.LoginAsync("op", "op-pass");

        Assert.True(admin.Success);
        Assert.True(op.Success);
        Assert.Contains("未签名", restarted.AccountFileNotice, StringComparison.Ordinal);
        Assert.True(AccountSigner.TryReadKey(world.KeyPath, out var key));
        Assert.All(ReadAccounts(world.AccountsPath), account =>
        {
            Assert.False(string.IsNullOrWhiteSpace(account.Signature));
            Assert.True(AccountSigner.Verify(account, key));
        });
    }

    [Fact]
    public async Task Null_signatures_are_signed_in_place()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        Assert.True((await world.Auth.AddAccountAsync("op", "op-pass", UserRole.Operator)).Success);
        SetSignatureProperties(world.AccountsPath, jsonNull: true);

        var restarted = world.Restart();
        var op = await restarted.LoginAsync("op", "op-pass");

        Assert.True(op.Success);
        Assert.Contains("未签名", restarted.AccountFileNotice, StringComparison.Ordinal);
        Assert.All(ReadAccounts(world.AccountsPath), account => Assert.False(string.IsNullOrEmpty(account.Signature)));
    }

    [Fact]
    public async Task Empty_string_signatures_stay_empty_and_login_fails()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        Assert.True((await world.Auth.AddAccountAsync("eng", "eng-pass", UserRole.Engineer)).Success);
        SetSignatureProperties(world.AccountsPath, jsonNull: false);

        var restarted = world.Restart();
        var engineer = await restarted.LoginAsync("eng", "eng-pass");

        Assert.False(engineer.Success);
        Assert.Contains("签名校验未通过", engineer.Message, StringComparison.Ordinal);
        Assert.Null(restarted.AccountFileNotice);
        Assert.All(ReadAccounts(world.AccountsPath), account => Assert.Equal("", account.Signature));
    }

    [Fact]
    public async Task Empty_string_signatures_do_not_accept_a_changed_role()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        Assert.True((await world.Auth.AddAccountAsync("eng", "eng-pass", UserRole.Engineer)).Success);
        var stored = ReadAccounts(world.AccountsPath);
        stored.Single(account => account.UserName == "eng").Role = UserRole.Admin;
        WriteAccounts(world.AccountsPath, stored);
        SetSignatureProperties(world.AccountsPath, jsonNull: false);

        var restarted = world.Restart();
        var engineer = await restarted.LoginAsync("eng", "eng-pass");

        Assert.False(engineer.Success);
        Assert.Contains("签名校验未通过", engineer.Message, StringComparison.Ordinal);
        Assert.Null(engineer.Account);
        var reread = ReadAccounts(world.AccountsPath).Single(account => account.UserName == "eng");
        Assert.Equal("", reread.Signature);
        Assert.Equal(UserRole.Admin, reread.Role);
    }

    [Fact]
    public async Task Deleted_key_file_keeps_the_key_already_loaded()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        Assert.True(AccountSigner.TryReadKey(world.KeyPath, out var key));
        var signature = ReadAccounts(world.AccountsPath).Single().Signature;
        File.Delete(world.KeyPath);

        var again = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);

        Assert.True(again.Success);
        Assert.Null(world.Auth.AccountFileNotice);
        Assert.False(File.Exists(world.KeyPath));
        var stored = ReadAccounts(world.AccountsPath).Single();
        Assert.Equal(signature, stored.Signature);
        Assert.True(AccountSigner.Verify(stored, key));
    }

    [Fact]
    public async Task Original_format_accounts_accept_password_and_passwordless_login()
    {
        using var world = new Fixture();
        var key = RandomNumberGenerator.GetBytes(AuthConstants.AccountsKeyBytes);
        Directory.CreateDirectory(Path.GetDirectoryName(world.AccountsPath)!);
        File.WriteAllText(world.KeyPath, Convert.ToHexString(key).ToLowerInvariant());

        var adminHash = OriginalPbkdf2(AuthConstants.DefaultAdminPassword, uppercase: true);
        var fieldHash = OriginalPbkdf2("field-pass", uppercase: false);
        var adminSignature = OriginalSignature(key, AuthConstants.BuiltInAdmin, UserRole.Admin, adminHash, uppercase: true);
        var fieldSignature = OriginalSignature(key, "field", UserRole.Operator, fieldHash, uppercase: false);
        File.WriteAllText(world.AccountsPath, $$"""
            [
              {
                "UserName": "admin",
                "PasswordHash": "{{adminHash}}",
                "Role": "Admin",
                "Signature": "{{adminSignature}}"
              },
              {
                "UserName": "field",
                "PasswordHash": "{{fieldHash}}",
                "Role": 0,
                "Signature": "{{fieldSignature}}"
              }
            ]
            """);

        var password = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        var field = await world.Auth.LoginAsync("field", "field-pass");
        await world.Auth.LogoutAsync();
        var shortcut = await world.Auth.LoginWithoutPasswordAsync();

        Assert.True(password.Success);
        Assert.True(password.UsesDefaultPassword);
        Assert.Equal(UserRole.Admin, password.Account!.Role);
        Assert.True(field.Success);
        Assert.Equal(UserRole.Operator, field.Account!.Role);
        Assert.True(shortcut.Success);
        Assert.Equal(AuthConstants.BuiltInAdmin, shortcut.Account!.UserName);
        Assert.Null(world.Auth.AccountFileNotice);
    }

    [Fact]
    public async Task New_accounts_use_the_original_signature_payload_and_hex_hash()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        Assert.True(AccountSigner.TryReadKey(world.KeyPath, out var key));

        var stored = ReadAccounts(world.AccountsPath).Single();
        var payload = $"AgingTool.Account.v1\n{stored.UserName}\n{(int)stored.Role}\n{stored.PasswordHash}";
        using var hmac = new HMACSHA256(key);
        var expected = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
        Assert.Equal(expected, Convert.FromHexString(stored.Signature));

        var parts = stored.PasswordHash.Split('$');
        Assert.Equal(AuthConstants.SaltLength, Convert.FromHexString(parts[2]).Length);
        Assert.Equal(AuthConstants.HashLength, Convert.FromHexString(parts[3]).Length);
    }

    [Fact]
    public async Task Failed_login_table_stops_at_256_names()
    {
        using var world = new Fixture();
        for (var i = 0; i < 256; i++)
        {
            Assert.False((await world.Auth.LoginAsync($"n{i}", "")).Success);
        }

        for (var i = 0; i < AuthConstants.MaxFailedLogins; i++)
        {
            var failed = await world.Auth.LoginAsync("overflow", "");
            Assert.False(failed.Success);
            Assert.DoesNotContain("锁定", failed.Message);
        }

        var stillOpen = await world.Auth.LoginAsync("overflow", "");
        Assert.False(stillOpen.Success);
        Assert.DoesNotContain("锁定", stillOpen.Message);

        for (var i = 0; i < AuthConstants.MaxFailedLogins - 1; i++)
        {
            Assert.DoesNotContain("锁定", (await world.Auth.LoginAsync("n0", "")).Message);
        }

        var locked = await world.Auth.LoginAsync("n0", "");
        Assert.Contains("锁定", locked.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Accounts_file_accepts_a_numeric_role_and_still_verifies_the_signature()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        Assert.True(AccountSigner.TryReadKey(world.KeyPath, out var key));

        var account = new AccountRecord
        {
            UserName = "num",
            PasswordHash = PasswordHasher.Hash("num-pass"),
            Role = UserRole.Operator,
        };
        account.Signature = AccountSigner.Sign(account, key);
        var accounts = ReadAccounts(world.AccountsPath);
        accounts.Add(account);
        var json = JsonSerializer.Serialize(accounts, AccountJson.Options)
            .Replace("\"Role\": \"Operator\"", "\"Role\": 0", StringComparison.Ordinal);
        File.WriteAllText(world.AccountsPath, json);

        var login = await world.Auth.LoginAsync("num", "num-pass");

        Assert.True(login.Success);
        Assert.Equal(UserRole.Operator, login.Account!.Role);
    }

    [Fact]
    public async Task AC_04_locks_for_one_minute_after_five_failures_and_the_shortcut_still_works()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        await world.Auth.LogoutAsync();

        for (var attempt = 0; attempt < AuthConstants.MaxFailedLogins; attempt++)
        {
            var failed = await world.Auth.LoginAsync("ADMIN", "wrong");
            Assert.False(failed.Success);
            Assert.DoesNotContain("锁定", failed.Message);
        }

        var locked = await world.Auth.LoginAsync("admin", AuthConstants.DefaultAdminPassword);
        Assert.False(locked.Success);
        Assert.Contains("锁定", locked.Message, StringComparison.Ordinal);
        Assert.Null(world.Auth.Current);

        var shortcut = await world.Auth.LoginWithoutPasswordAsync();
        Assert.True(shortcut.Success);
        Assert.Equal(AuthConstants.BuiltInAdmin, world.Auth.Current!.UserName);
        await world.Auth.LogoutAsync();

        var stillLocked = await world.Auth.LoginAsync("admin", AuthConstants.DefaultAdminPassword);
        Assert.False(stillLocked.Success);
        Assert.Contains("锁定", stillLocked.Message, StringComparison.Ordinal);

        world.Clock.Now += AuthConstants.LoginLockout;
        var unlocked = await world.Auth.LoginAsync("admin", AuthConstants.DefaultAdminPassword);
        Assert.True(unlocked.Success);
        Assert.Equal(UserRole.Admin, unlocked.Account!.Role);
    }

    [Fact]
    public async Task Failed_login_count_clears_when_the_service_is_recreated()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        for (var attempt = 0; attempt < AuthConstants.MaxFailedLogins; attempt++)
        {
            Assert.False((await world.Auth.LoginAsync("admin", "wrong")).Success);
        }

        Assert.Contains("锁定", (await world.Auth.LoginAsync("admin", AuthConstants.DefaultAdminPassword)).Message, StringComparison.Ordinal);

        var restarted = world.Restart();
        var login = await restarted.LoginAsync("admin", AuthConstants.DefaultAdminPassword);
        Assert.True(login.Success);
    }

    [Fact]
    public async Task Unknown_user_gets_the_same_message_as_a_wrong_password()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);

        var unknown = await world.Auth.LoginAsync("nobody", "guess");

        Assert.False(unknown.Success);
        Assert.Equal("用户名或密码错误。", unknown.Message);
        Assert.DoesNotContain("不存在", unknown.Message);
    }

    [Fact]
    public async Task AC_05_1_default_admin_password_asks_for_a_change_until_it_is_replaced()
    {
        using var world = new Fixture();

        var padded = await world.Auth.LoginAsync("  admin  ", AuthConstants.DefaultAdminPassword);
        Assert.False(padded.Success);

        var first = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        Assert.True(first.Success);
        Assert.True(first.UsesDefaultPassword);
        Assert.Contains("初始密码", first.Message, StringComparison.Ordinal);

        var changed = await world.Auth.ChangeOwnPasswordAsync(AuthConstants.DefaultAdminPassword, "replaced");
        Assert.True(changed.Success);
        await world.Auth.LogoutAsync();

        var again = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, "replaced");
        Assert.True(again.Success);
        Assert.False(again.UsesDefaultPassword);
        Assert.DoesNotContain("初始密码", again.Message);

        var shortcut = await world.Auth.LoginWithoutPasswordAsync();
        Assert.True(shortcut.Success);
        Assert.False(shortcut.UsesDefaultPassword);
    }

    [Fact]
    public async Task AC_06_passwordless_login_signs_in_as_admin_and_writes_an_audit_entry()
    {
        using var world = new Fixture();
        var raised = 0;
        world.Auth.CurrentChanged += () => raised++;

        var login = await world.Auth.LoginWithoutPasswordAsync();

        Assert.True(login.Success);
        Assert.Equal(AuthConstants.BuiltInAdmin, login.Account!.UserName);
        Assert.Equal(UserRole.Admin, login.Account.Role);
        Assert.Equal(AuthConstants.BuiltInAdmin, world.Auth.Current!.UserName);
        Assert.True(world.Auth.HasPermission(Permission.ManageAccounts));
        Assert.False(File.Exists(Path.Combine(world.Root, "Data", "Auth", "settings.json")));
        var entry = Assert.Single(world.Log.Entries, item => item.Action.Contains("免密", StringComparison.Ordinal));
        Assert.True(entry.Success);
        Assert.Contains("快捷键", entry.Detail ?? "", StringComparison.Ordinal);
        Assert.Equal(1, raised);

        await world.Auth.LogoutAsync();
        Assert.Null(world.Auth.Current);
        Assert.False(world.Auth.HasPermission(Permission.ManageAccounts));
        Assert.Equal(2, raised);
    }

    [Fact]
    public async Task Placeholder_operation_log_does_not_block_login()
    {
        var root = Directory.CreateTempSubdirectory("agingtool-auth-").FullName;
        try
        {
            var auth = new AuthService(root, new Fixture.MutableClock(), new ThrowingLog());
            var login = await auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
            Assert.True(login.Success);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AC_08_1_only_an_admin_can_add_delete_or_reset_accounts()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        Assert.True((await world.Auth.AddAccountAsync("eng", "eng-pass", UserRole.Engineer)).Success);
        Assert.True((await world.Auth.AddAccountAsync("op", "op-pass", UserRole.Operator)).Success);

        await world.Auth.LogoutAsync();
        var engineer = await world.Auth.LoginAsync("eng", "eng-pass");
        Assert.True(engineer.Success);
        Assert.True(world.Auth.HasPermission(Permission.ManualDebug));
        Assert.True(world.Auth.HasPermission(Permission.EditRecipe));
        Assert.True(world.Auth.HasPermission(Permission.StartAging));
        Assert.False(world.Auth.HasPermission(Permission.ManageAccounts));
        Assert.Contains("管理员", (await world.Auth.AddAccountAsync("other", "secret", UserRole.Operator)).Message, StringComparison.Ordinal);

        await world.Auth.LogoutAsync();
        Assert.True((await world.Auth.LoginAsync("op", "op-pass")).Success);
        Assert.True(world.Auth.HasPermission(Permission.ViewStatus));
        Assert.True(world.Auth.HasPermission(Permission.ViewAuditLog));
        Assert.False(world.Auth.HasPermission(Permission.ManualDebug));
        Assert.False(world.Auth.HasPermission(Permission.ManageAccounts));
        Assert.False((await world.Auth.AddAccountAsync("other", "secret", UserRole.Operator)).Success);
        Assert.False((await world.Auth.DeleteAccountAsync("eng")).Success);
        Assert.False((await world.Auth.ResetPasswordAsync("eng", "hacked")).Success);

        var changed = await world.Auth.ChangeOwnPasswordAsync("op-pass", "op-next");
        Assert.True(changed.Success);
        await world.Auth.LogoutAsync();
        Assert.True((await world.Auth.LoginAsync("op", "op-next")).Success);
        Assert.False((await world.Auth.LoginAsync("op", "op-pass")).Success);
    }

    [Fact]
    public async Task AC_08_2_rejects_duplicate_names_current_user_built_in_admin_and_the_last_admin()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);

        Assert.True((await world.Auth.AddAccountAsync("  OpUser  ", "pw", UserRole.Operator)).Success);
        Assert.Equal("OpUser", (await world.Auth.ListAccountsAsync()).Single(account => account.Role == UserRole.Operator).UserName);
        var duplicate = await world.Auth.AddAccountAsync("opuser", "pw2", UserRole.Engineer);
        Assert.False(duplicate.Success);
        Assert.Contains("已存在", duplicate.Message, StringComparison.Ordinal);

        var tooLong = await world.Auth.AddAccountAsync(new string('a', AuthConstants.MaxUserNameLength + 1), "pw", UserRole.Operator);
        Assert.False(tooLong.Success);
        Assert.True((await world.Auth.AddAccountAsync(new string('b', AuthConstants.MaxUserNameLength), "pw", UserRole.Operator)).Success);
        Assert.False((await world.Auth.AddAccountAsync("lead", "pw", (UserRole)99)).Success);

        Assert.True((await world.Auth.AddAccountAsync("lead", "lead-pass", UserRole.Admin)).Success);
        Assert.True((await world.Auth.AddAccountAsync("extra", "extra-pass", UserRole.Admin)).Success);
        await world.Auth.LogoutAsync();
        Assert.True((await world.Auth.LoginAsync("lead", "lead-pass")).Success);

        var deleteSelf = await world.Auth.DeleteAccountAsync("LEAD");
        var deleteAdmin = await world.Auth.DeleteAccountAsync("admin");
        Assert.False(deleteSelf.Success);
        Assert.Contains("当前登录", deleteSelf.Message, StringComparison.Ordinal);
        Assert.False(deleteAdmin.Success);
        Assert.Contains("内置", deleteAdmin.Message, StringComparison.Ordinal);

        var stored = ReadAccounts(world.AccountsPath);
        foreach (var account in stored.Where(account => account.UserName is "admin" or "lead"))
        {
            account.Role = UserRole.Operator;
        }

        WriteAccounts(world.AccountsPath, stored);
        var deleteLast = await world.Auth.DeleteAccountAsync("extra");
        Assert.False(deleteLast.Success);
        Assert.Contains("至少", deleteLast.Message, StringComparison.Ordinal);
        Assert.Contains(await world.Auth.ListAccountsAsync(), account => account.UserName == "extra");
    }

    [Fact]
    public async Task AC_08_3_reset_password_lets_the_other_user_login_with_the_new_password()
    {
        using var world = new Fixture();
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        Assert.True((await world.Auth.AddAccountAsync("op", "old-pass", UserRole.Operator)).Success);

        var resetSelf = await world.Auth.ResetPasswordAsync("admin", "nope");
        Assert.False(resetSelf.Success);
        Assert.Contains("当前登录", resetSelf.Message, StringComparison.Ordinal);

        var reset = await world.Auth.ResetPasswordAsync("OP", "new-pass");
        Assert.True(reset.Success);
        await world.Auth.LogoutAsync();

        Assert.True((await world.Auth.LoginAsync("op", "new-pass")).Success);
        Assert.Equal(UserRole.Operator, world.Auth.Current!.Role);
        Assert.False((await world.Auth.LoginAsync("op", "old-pass")).Success);
    }

    private static string OriginalPbkdf2(string password, bool uppercase)
    {
        var salt = RandomNumberGenerator.GetBytes(AuthConstants.SaltLength);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            AuthConstants.Pbkdf2Iterations,
            HashAlgorithmName.SHA256,
            AuthConstants.HashLength);
        var saltHex = Convert.ToHexString(salt);
        var hashHex = Convert.ToHexString(hash);
        if (!uppercase)
        {
            saltHex = saltHex.ToLowerInvariant();
            hashHex = hashHex.ToLowerInvariant();
        }

        return $"PBKDF2${AuthConstants.Pbkdf2Iterations}${saltHex}${hashHex}";
    }

    private static string OriginalSignature(byte[] key, string userName, UserRole role, string passwordHash, bool uppercase)
    {
        var payload = $"AgingTool.Account.v1\n{userName}\n{(int)role}\n{passwordHash}";
        using var hmac = new HMACSHA256(key);
        var signature = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)));
        return uppercase ? signature : signature.ToLowerInvariant();
    }

    private static void RemoveSignatureProperties(string path) =>
        RewriteSignatures(path, omit: true, jsonNull: false);

    private static void SetSignatureProperties(string path, bool jsonNull) =>
        RewriteSignatures(path, omit: false, jsonNull);

    private static void RewriteSignatures(string path, bool omit, bool jsonNull)
    {
        var array = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
        foreach (var item in array)
        {
            var account = item!.AsObject();
            account.Remove("Signature");
            if (omit)
            {
                continue;
            }

            account["Signature"] = jsonNull ? JsonNode.Parse("null") : "";
        }

        File.WriteAllText(path, array.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static List<AccountRecord> ReadAccounts(string path) =>
        JsonSerializer.Deserialize<List<AccountRecord>>(File.ReadAllText(path), AccountJson.Options)
        ?? throw new InvalidDataException("accounts.json 不是数组。");

    private static void WriteAccounts(string path, List<AccountRecord> accounts) =>
        File.WriteAllText(path, JsonSerializer.Serialize(accounts, AccountJson.Options));

    private sealed class Fixture : IDisposable
    {
        public Fixture()
        {
            Root = Directory.CreateTempSubdirectory("agingtool-auth-").FullName;
            Clock = new MutableClock();
            Log = new RecordingLog();
            Auth = new AuthService(Root, Clock, Log);
        }

        public string Root { get; }

        public MutableClock Clock { get; }

        public RecordingLog Log { get; }

        public AuthService Auth { get; }

        public string AccountsPath => Path.Combine(Root, "Data", "Auth", "accounts.json");

        public string KeyPath => Path.Combine(Root, "Data", "Auth", "accounts.key");

        public AuthService Restart() => new(Root, Clock, Log);

        public void Dispose() => Directory.Delete(Root, recursive: true);

        public sealed class MutableClock : TimeProvider
        {
            public DateTimeOffset Now { get; set; } = new(2026, 12, 15, 8, 0, 0, TimeSpan.Zero);

            public override DateTimeOffset GetUtcNow() => Now;
        }

        public sealed class RecordingLog : IOperationLog
        {
            public List<OperationLogWrite> Entries { get; } = [];

            public void Record(OperationLogWrite entry) => Entries.Add(entry);

            public AuditQueryResult Query(AuditQuery query) => new([], AuditIntegrity.Ok);

            public Task<AuditQueryResult> QueryAsync(AuditQuery query, CancellationToken cancellationToken = default) =>
                Task.FromResult(Query(query));

            public Task<OperationResult> ExportCsvAsync(
                AuditQuery query,
                string filePath,
                CancellationToken cancellationToken = default) =>
                Task.FromResult(OperationResult.Ok());

            public AuditIntegrity Verify(DateOnly day) => AuditIntegrity.Ok;

            public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        }
    }

    private sealed class ThrowingLog : IOperationLog
    {
        public void Record(OperationLogWrite entry) => throw new NotImplementedException("IOperationLog 的业务实现尚未接入。");

        public AuditQueryResult Query(AuditQuery query) => throw new NotImplementedException();

        public Task<AuditQueryResult> QueryAsync(AuditQuery query, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public Task<OperationResult> ExportCsvAsync(
            AuditQuery query,
            string filePath,
            CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public AuditIntegrity Verify(DateOnly day) => throw new NotImplementedException();

        public Task FlushAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }
}
