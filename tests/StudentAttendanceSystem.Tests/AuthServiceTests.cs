using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// Integration tests of sign-in, setup, lockout, password change and recovery against a
/// temporary database with the real repository.
/// </summary>
public class AuthServiceTests : IDisposable
{
    private readonly TestDatabase _db = new();
    private readonly ManualClock _clock = new();
    private readonly AuthService _auth;
    private readonly UserRepository _users = new();

    public AuthServiceTests()
    {
        _auth = TestAuth.CreateService(_clock);
    }

    public void Dispose() => _db.Dispose();

    private (string Password, string RecoveryCode) SetUpAdmin(string userName = "head.admin")
    {
        string password = TestAuth.NewPassword();
        var result = _auth.CreateFirstAdministrator(userName, "Head Administrator", password, password);
        Assert.True(result.Succeeded, result.Result.Message);
        return (password, result.RecoveryCode!);
    }

    // ---- first start ----------------------------------------------------------------------------

    [Fact]
    public void New_database_has_no_accounts_and_requires_setup()
    {
        Assert.True(_auth.IsSetupRequired());
        Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM Users;"));
    }

    [Fact]
    public void Setup_creates_one_active_administrator_with_a_hashed_password_and_recovery_code()
    {
        var (password, code) = SetUpAdmin();

        Assert.False(_auth.IsSetupRequired());
        var admin = _users.FindByUserName("head.admin")!;
        Assert.Equal(UserRole.Admin, admin.Role);
        Assert.True(admin.IsActive);
        Assert.False(admin.MustChangePassword);
        Assert.Equal(_clock.Now.UtcDateTime, admin.CreatedAt);
        Assert.StartsWith("PBKDF2-SHA256$", admin.PasswordHash);
        Assert.StartsWith("PBKDF2-SHA256$", admin.RecoveryCodeHash);
        Assert.DoesNotContain(password, admin.PasswordHash);
        Assert.Matches("^[A-Z2-9]{5}(-[A-Z2-9]{5}){3}$", code);
    }

    [Fact]
    public void Neither_the_password_nor_the_recovery_code_is_stored_anywhere_in_the_database_file()
    {
        var (password, code) = SetUpAdmin();
        SqliteConnection.ClearAllPools();

        string content = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(_db.Path));
        Assert.DoesNotContain(password, content);
        Assert.DoesNotContain(RecoveryCode.Normalize(code), content);
        Assert.DoesNotContain(code, content);
    }

    [Fact]
    public void Setup_is_refused_once_an_account_exists()
    {
        SetUpAdmin();
        string password = TestAuth.NewPassword();

        var second = _auth.CreateFirstAdministrator("second.admin", "Second", password, password);

        Assert.False(second.Succeeded);
        Assert.Null(second.RecoveryCode);
        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM Users;"));
    }

    [Fact]
    public void First_user_insert_is_atomic_even_when_the_check_was_passed_before()
    {
        // Two windows both saw an empty table; only the first insert may succeed.
        var hasher = TestAuth.FastHasher();
        UserAccount Make(string name) => new()
        {
            UserName = name, DisplayName = name, Role = UserRole.Admin,
            PasswordHash = hasher.Hash(TestAuth.NewPassword()), CreatedAt = DateTime.UtcNow
        };

        Assert.True(_users.TryAddFirstUser(Make("first.window")));
        Assert.False(_users.TryAddFirstUser(Make("second.window")));
        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM Users;"));
    }

    [Theory]
    [InlineData("", "Full Name", "user name is required")]
    [InlineData("ab", "Full Name", "3-32 characters")]
    [InlineData("has space", "Full Name", "3-32 characters")]
    [InlineData("robert'); DROP TABLE Users;--", "Full Name", "3-32 characters")]
    [InlineData("valid.name", "", "full name is required")]
    public void Setup_validates_the_account_details(string userName, string displayName, string expected)
    {
        string password = TestAuth.NewPassword();

        var result = _auth.CreateFirstAdministrator(userName, displayName, password, password);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Result.Errors, e => e.Contains(expected, StringComparison.OrdinalIgnoreCase));
        Assert.True(_auth.IsSetupRequired());
    }

    [Fact]
    public void Setup_requires_a_strong_and_confirmed_password()
    {
        var weak = _auth.CreateFirstAdministrator("head.admin", "Head", "short", "short");
        var mismatch = _auth.CreateFirstAdministrator("head.admin", "Head", TestAuth.NewPassword(), TestAuth.NewPassword());

        Assert.Contains(weak.Result.Errors, e => e.Contains("at least 12"));
        Assert.Contains(mismatch.Result.Errors, e => e.Contains("do not match"));
        Assert.True(_auth.IsSetupRequired());
    }

    // ---- sign-in ----------------------------------------------------------------------------

    [Fact]
    public void Correct_password_signs_in_and_starts_the_session()
    {
        var (password, _) = SetUpAdmin();

        var result = _auth.SignIn("head.admin", password);

        Assert.True(result.Succeeded);
        Assert.Null(result.Error);
        Assert.Equal(new UserSession(result.Session!.UserID, "head.admin", "Head Administrator", UserRole.Admin), _auth.Session.User);
        Assert.True(_auth.Session.User!.IsAdmin);
        Assert.Equal(_clock.Now.UtcDateTime, _users.FindByUserName("head.admin")!.LastLoginAt);
    }

    [Fact]
    public void User_name_is_case_insensitive_and_trimmed()
    {
        var (password, _) = SetUpAdmin();

        Assert.True(_auth.SignIn("  HEAD.Admin ", password).Succeeded);
    }

    [Fact]
    public void Wrong_password_and_unknown_user_give_the_same_message()
    {
        var (password, _) = SetUpAdmin();

        var wrong = _auth.SignIn("head.admin", password + "!");
        var unknown = _auth.SignIn("nobody.here", password);
        var injection = _auth.SignIn("' OR '1'='1", "' OR '1'='1");

        Assert.False(wrong.Succeeded);
        Assert.Equal(AuthService.InvalidCredentials, wrong.Error);
        Assert.Equal(wrong.Error, unknown.Error);
        Assert.Equal(wrong.Error, injection.Error);
        Assert.False(_auth.Session.IsSignedIn);
    }

    [Fact]
    public void Empty_fields_are_refused_without_touching_the_account()
    {
        SetUpAdmin();

        Assert.False(_auth.SignIn("", "").Succeeded);
        Assert.False(_auth.SignIn("head.admin", "").Succeeded);
        Assert.Equal(0, _users.FindByUserName("head.admin")!.FailedLoginCount);
    }

    [Fact]
    public void Deactivated_account_can_not_sign_in_and_gets_the_generic_message()
    {
        string password = TestAuth.NewPassword();
        TestAuth.AddUser("former.teacher", password, active: false);

        var result = _auth.SignIn("former.teacher", password);

        Assert.False(result.Succeeded);
        Assert.Equal(AuthService.InvalidCredentials, result.Error);
    }

    [Fact]
    public void Five_wrong_passwords_lock_the_account_for_fifteen_minutes()
    {
        var (password, _) = SetUpAdmin();

        for (int i = 1; i < AuthService.MaxFailedAttempts; i++)
        {
            Assert.Equal(AuthService.InvalidCredentials, _auth.SignIn("head.admin", "wrong-" + i).Error);
            Assert.Equal(i, _users.FindByUserName("head.admin")!.FailedLoginCount);
        }
        var fifth = _auth.SignIn("head.admin", "wrong-5");

        Assert.Contains("Too many failed attempts", fifth.Error);
        Assert.Contains("15 minutes", fifth.Error);
        Assert.Equal(_clock.Now.UtcDateTime + AuthService.LockoutDuration, _users.FindByUserName("head.admin")!.LockoutUntil);

        // Even the correct password is refused while locked, without checking it.
        _clock.Advance(TimeSpan.FromMinutes(14));
        var locked = _auth.SignIn("head.admin", password);
        Assert.False(locked.Succeeded);
        Assert.Contains("1 minute.", locked.Error);
        Assert.False(_auth.Session.IsSignedIn);

        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(_auth.SignIn("head.admin", password).Succeeded);
        var after = _users.FindByUserName("head.admin")!;
        Assert.Equal(0, after.FailedLoginCount);
        Assert.Null(after.LockoutUntil);
    }

    [Fact]
    public void Successful_sign_in_resets_the_failed_attempt_counter()
    {
        var (password, _) = SetUpAdmin();
        for (int i = 0; i < AuthService.MaxFailedAttempts - 1; i++) _auth.SignIn("head.admin", "wrong");

        Assert.True(_auth.SignIn("head.admin", password).Succeeded);
        _auth.SignOut();
        for (int i = 0; i < AuthService.MaxFailedAttempts - 1; i++) _auth.SignIn("head.admin", "wrong");

        Assert.True(_auth.SignIn("head.admin", password).Succeeded);
    }

    [Fact]
    public void After_a_lockout_expires_a_new_series_of_attempts_starts()
    {
        SetUpAdmin();
        for (int i = 0; i < AuthService.MaxFailedAttempts; i++) _auth.SignIn("head.admin", "wrong");
        _clock.Advance(AuthService.LockoutDuration);

        Assert.Equal(AuthService.InvalidCredentials, _auth.SignIn("head.admin", "wrong").Error);
        Assert.Equal(1, _users.FindByUserName("head.admin")!.FailedLoginCount);
    }

    [Fact]
    public void Old_hashes_are_upgraded_to_the_current_iterations_at_sign_in()
    {
        string password = TestAuth.NewPassword();
        TestAuth.AddUser("old.hash", password, hasher: new PasswordHasher(PasswordHasher.MinimumIterations));
        var stronger = TestAuth.CreateService(_clock, new PasswordHasher(PasswordHasher.MinimumIterations * 3));

        Assert.True(stronger.SignIn("old.hash", password).Succeeded);

        string stored = _users.FindByUserName("old.hash")!.PasswordHash;
        Assert.StartsWith($"PBKDF2-SHA256${PasswordHasher.MinimumIterations * 3}$", stored);
        Assert.True(stronger.SignIn("old.hash", password).Succeeded);
    }

    [Fact]
    public void A_damaged_password_hash_in_the_database_can_not_be_used_to_sign_in()
    {
        var (password, _) = SetUpAdmin();
        _db.Execute("UPDATE Users SET PasswordHash = 'PBKDF2-SHA256$1000$broken$broken';");

        Assert.False(_auth.SignIn("head.admin", password).Succeeded);
    }

    [Fact]
    public void Sign_out_ends_the_session()
    {
        var (password, _) = SetUpAdmin();
        int changes = 0;
        _auth.Session.Changed += (s, e) => changes++;

        _auth.SignIn("head.admin", password);
        _auth.SignOut();
        _auth.SignOut();

        Assert.False(_auth.Session.IsSignedIn);
        Assert.Throws<InvalidOperationException>(() => _auth.Session.RequireUser());
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Must_change_password_flag_is_reported_at_sign_in()
    {
        string password = TestAuth.NewPassword();
        TestAuth.AddUser("reset.teacher", password, mustChange: true);

        var result = _auth.SignIn("reset.teacher", password);

        Assert.True(result.Succeeded);
        Assert.True(result.MustChangePassword);
        Assert.Equal(UserRole.Instructor, result.Session!.Role);
    }

    /// <summary>
    /// Regression (audit D4): a locked account was answered before any password was hashed, much
    /// faster than an unknown user name (which runs a dummy check), so its existence could be told
    /// by the response time. Both now spend the time of a password check. (The lockout message
    /// itself still tells that the account exists; see docs/SECURITY.md.)
    /// </summary>
    [Fact]
    public void A_locked_account_takes_as_long_to_answer_as_an_unknown_user_name()
    {
        var user = TestAuth.AddUser("timed.user", TestAuth.NewPassword());
        new UserRepository().SetRecoveryCodeHash(user.UserID, TestAuth.FastHasher().Hash("AAAAA-BBBBB-CCCCC-DDDDD"));
        for (int i = 0; i < AuthService.MaxFailedAttempts; i++) _auth.SignIn("timed.user", "wrong " + i);
        var slow = TestAuth.CreateService(_clock, new PasswordHasher(100_000));     // a check takes tens of milliseconds
        Assert.StartsWith("Too many failed attempts", slow.SignIn("timed.user", "anything").Error);

        static TimeSpan Median(Action action)
        {
            var times = new List<TimeSpan>();
            for (int i = 0; i < 3; i++)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                action();
                times.Add(watch.Elapsed);
            }
            return times.Order().ElementAt(1);
        }

        var unknown = Median(() => slow.SignIn("nobody.here", "anything"));
        var locked = Median(() => slow.SignIn("timed.user", "anything"));
        Assert.True(locked >= unknown / 2, $"sign-in: locked {locked.TotalMilliseconds:0} ms, unknown {unknown.TotalMilliseconds:0} ms");

        unknown = Median(() => slow.ResetPasswordWithRecoveryCode("nobody.here", "AAAAA-BBBBB-CCCCC-DDDDD", "x", "x"));
        locked = Median(() => slow.ResetPasswordWithRecoveryCode("timed.user", "AAAAA-BBBBB-CCCCC-DDDDD", "x", "x"));
        Assert.True(locked >= unknown / 2, $"recovery: locked {locked.TotalMilliseconds:0} ms, unknown {unknown.TotalMilliseconds:0} ms");
    }

    // ---- password change ----------------------------------------------------------------------

    [Fact]
    public void Password_change_needs_the_current_password_and_a_valid_new_one()
    {
        var (password, _) = SetUpAdmin();
        _auth.SignIn("head.admin", password);
        string next = TestAuth.NewPassword();

        Assert.Contains("incorrect", _auth.ChangePassword("wrong", next, next).Message);
        Assert.Contains("at least 12", _auth.ChangePassword(password, "short", "short").Message);
        Assert.Contains("do not match", _auth.ChangePassword(password, next, next + "x").Message);
        Assert.Contains("different", _auth.ChangePassword(password, password, password).Message);

        Assert.True(_auth.ChangePassword(password, next, next).Succeeded);
        _auth.SignOut();
        Assert.False(_auth.SignIn("head.admin", password).Succeeded);
        Assert.True(_auth.SignIn("head.admin", next).Succeeded);
    }

    [Fact]
    public void Password_change_clears_the_must_change_flag()
    {
        string password = TestAuth.NewPassword();
        TestAuth.AddUser("reset.teacher", password, mustChange: true);
        _auth.SignIn("reset.teacher", password);
        string next = TestAuth.NewPassword();

        Assert.True(_auth.ChangePassword(password, next, next).Succeeded);

        Assert.False(_users.FindByUserName("reset.teacher")!.MustChangePassword);
    }

    [Fact]
    public void Password_change_requires_a_signed_in_user()
    {
        Assert.Throws<InvalidOperationException>(() => _auth.ChangePassword("a", "b", "b"));
    }

    // ---- recovery ----------------------------------------------------------------------------

    [Fact]
    public void Recovery_code_sets_a_new_password_and_is_replaced_by_a_new_code()
    {
        var (oldPassword, code) = SetUpAdmin();
        string next = TestAuth.NewPassword();

        var result = _auth.ResetPasswordWithRecoveryCode("head.admin", code.ToLowerInvariant().Replace("-", " "), next, next);

        Assert.True(result.Succeeded, result.Result.Message);
        Assert.NotEqual(code, result.RecoveryCode);
        Assert.False(_auth.SignIn("head.admin", oldPassword).Succeeded);
        Assert.True(_auth.SignIn("head.admin", next).Succeeded);

        // The used code is no longer valid; the new one is.
        _auth.SignOut();
        string another = TestAuth.NewPassword();
        Assert.False(_auth.ResetPasswordWithRecoveryCode("head.admin", code, another, another).Succeeded);
        Assert.True(_auth.ResetPasswordWithRecoveryCode("head.admin", result.RecoveryCode, another, another).Succeeded);
    }

    [Fact]
    public void Recovery_also_unlocks_a_locked_account()
    {
        var (_, code) = SetUpAdmin();
        for (int i = 0; i < AuthService.MaxFailedAttempts; i++) _auth.SignIn("head.admin", "wrong");
        Assert.NotNull(_users.FindByUserName("head.admin")!.LockoutUntil);

        // While locked, the code is not checked either.
        string next = TestAuth.NewPassword();
        Assert.Contains("Too many", _auth.ResetPasswordWithRecoveryCode("head.admin", code, next, next).Message());

        _clock.Advance(AuthService.LockoutDuration);
        Assert.True(_auth.ResetPasswordWithRecoveryCode("head.admin", code, next, next).Succeeded);
        Assert.Null(_users.FindByUserName("head.admin")!.LockoutUntil);
    }

    [Fact]
    public void Wrong_recovery_codes_count_towards_the_lockout()
    {
        SetUpAdmin();
        string next = TestAuth.NewPassword();

        for (int i = 1; i < AuthService.MaxFailedAttempts; i++)
            Assert.Equal(AuthService.InvalidRecovery, _auth.ResetPasswordWithRecoveryCode("head.admin", "AAAAA-BBBBB-CCCCC-DDDDD", next, next).Message());

        Assert.Contains("Too many", _auth.ResetPasswordWithRecoveryCode("head.admin", "AAAAA-BBBBB-CCCCC-DDDDD", next, next).Message());
    }

    [Fact]
    public void Recovery_for_unknown_users_and_instructors_gives_the_generic_message()
    {
        SetUpAdmin();
        string password = TestAuth.NewPassword();
        TestAuth.AddUser("plain.teacher", password);            // instructors have no recovery code

        Assert.Equal(AuthService.InvalidRecovery, _auth.ResetPasswordWithRecoveryCode("nobody.here", "AAAAA", password, password).Message());
        Assert.Equal(AuthService.InvalidRecovery, _auth.ResetPasswordWithRecoveryCode("plain.teacher", "AAAAA", password, password).Message());
    }

    [Fact]
    public void A_weak_new_password_after_a_correct_code_is_refused_without_using_up_the_code()
    {
        var (_, code) = SetUpAdmin();

        var weak = _auth.ResetPasswordWithRecoveryCode("head.admin", code, "short", "short");
        string next = TestAuth.NewPassword();

        Assert.Contains("at least 12", weak.Message());
        Assert.Equal(0, _users.FindByUserName("head.admin")!.FailedLoginCount);
        Assert.True(_auth.ResetPasswordWithRecoveryCode("head.admin", code, next, next).Succeeded);
    }

    // ---- schema ----------------------------------------------------------------------------

    [Fact]
    public void Users_table_enforces_unique_names_known_roles_and_hashed_passwords()
    {
        TestAuth.AddUser("same.name", TestAuth.NewPassword());

        Assert.Throws<DuplicateUserNameException>(() => TestAuth.AddUser("SAME.NAME", TestAuth.NewPassword()));
        Assert.Throws<SqliteException>(() => _db.Execute(
            "INSERT INTO Users (UserName, DisplayName, PasswordHash, Role, CreatedAt) VALUES ('x.user', 'X', 'PBKDF2-SHA256$1', 'Student', '2026-01-01T00:00:00Z');"));
        Assert.Throws<SqliteException>(() => _db.Execute(
            "INSERT INTO Users (UserName, DisplayName, PasswordHash, Role, CreatedAt) VALUES ('y.user', 'Y', 'plain text', 'Admin', '2026-01-01T00:00:00Z');"));
    }

    [Fact]
    public void New_database_is_at_the_latest_version_with_a_users_table()
    {
        Assert.Equal(8, Migrations.All.Count);
        Assert.Equal(Migrations.All.Count, _db.Scalar("PRAGMA user_version;"));
        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'Users';"));
    }

    [Fact]
    public void Upgrading_an_older_database_with_data_adds_an_empty_users_table_and_asks_for_setup()
    {
        using var legacy = new LegacyDatabase(
            "INSERT INTO Students (StudentNumber, FullName) VALUES ('1', 'Old Student');");
        legacy.Execute("PRAGMA user_version = 0;");

        var report = Database.InitializeDatabase(seedDemoData: false);

        Assert.Equal(0, report.FromVersion);
        Assert.Equal(Migrations.All.Count, report.ToVersion);
        Assert.NotNull(report.BackupPath);
        Assert.Equal(0, legacy.Scalar("SELECT COUNT(*) FROM Users;"));
        Assert.Equal(1, legacy.Scalar("SELECT COUNT(*) FROM Students;"));
        Assert.True(TestAuth.CreateService().IsSetupRequired());
    }
}

internal static class RecoveryResultExtensions
{
    public static string Message(this RecoveryCodeResult result) => result.Result.Message;
}
