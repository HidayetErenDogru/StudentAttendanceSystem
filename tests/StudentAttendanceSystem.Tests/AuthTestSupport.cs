using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Tests;

/// <summary>A clock the tests can move forward (lockouts, timestamps).</summary>
public sealed class ManualClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 4, 6, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now += by;
}

/// <summary>
/// Sign-in helpers. Passwords are generated per test run, so no password is written in the
/// test sources either. The hasher uses few iterations to keep the tests fast; the production
/// setting is tested separately.
/// </summary>
public static class TestAuth
{
    public const int FastIterations = PasswordHasher.MinimumIterations;

    public static PasswordHasher FastHasher() => new(FastIterations);

    /// <summary>A random password that satisfies the policy.</summary>
    public static string NewPassword() => "Tq-" + Guid.NewGuid().ToString("N")[..16] + "-Zx";

    public static AuthService CreateService(ManualClock? clock = null, PasswordHasher? hasher = null)
    {
        var session = new SessionContext();
        return new(new UserRepository(), hasher ?? FastHasher(), session, new AuditTrail(new AuditLogRepository(), session, clock), clock);
    }

    /// <summary>Creates the first administrator and signs in as that user.</summary>
    public static AuthService SignedInAdmin(string userName = "admin.test", string displayName = "Test Administrator")
    {
        var auth = CreateService();
        string password = NewPassword();
        var setup = auth.CreateFirstAdministrator(userName, displayName, password, password);
        if (!setup.Succeeded) throw new InvalidOperationException(setup.Result.Message);
        var signIn = auth.SignIn(userName, password);
        if (!signIn.Succeeded) throw new InvalidOperationException(signIn.Error);
        return auth;
    }

    /// <summary>Adds an account directly (for states the setup screen can not produce).</summary>
    public static UserAccount AddUser(string userName, string password, UserRole role = UserRole.Instructor,
        bool active = true, bool mustChange = false, PasswordHasher? hasher = null)
    {
        var user = new UserAccount
        {
            UserName = userName,
            DisplayName = "User " + userName,
            Role = role,
            PasswordHash = (hasher ?? FastHasher()).Hash(password),
            IsActive = active,
            MustChangePassword = mustChange,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        };
        new UserRepository().Add(user);
        return user;
    }
}
