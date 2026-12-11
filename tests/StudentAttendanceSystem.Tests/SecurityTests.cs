using System.Text.RegularExpressions;
using StudentAttendanceSystem.Forms;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>Checks of the source code itself: no built-in credentials, no secrets, no password logging.</summary>
public class SecurityTests
{
    /// <summary>All C# files of the application (not the tests).</summary>
    private static List<(string File, string Code)> AppSources()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "StudentAttendanceSystem.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        string src = Path.Combine(dir!.FullName, "src", "StudentAttendanceSystem");
        return Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Select(f => (Path.GetRelativePath(src, f), File.ReadAllText(f)))
            .ToList();
    }

    [Fact]
    public void Source_contains_no_hard_coded_passwords_keys_or_tokens()
    {
        // An assignment of a non-empty literal to anything called password, secret, key or token,
        // or a password inside a connection string.
        var assignment = new Regex(
            @"(?i)\b\w*(password|passwd|pwd|secret|api_?key|token)\w*\s*(=|:)\s*""[^""\r\n]+""");
        var connectionPassword = new Regex(@"(?i)""[^""\r\n]*\b(Password|Pwd)\s*=[^""\r\n]*""");

        var offenders = AppSources()
            .SelectMany(f => assignment.Matches(f.Code).Concat(connectionPassword.Matches(f.Code))
                .Select(m => $"{f.File}: {m.Value}"))
            .ToList();

        Assert.Empty(offenders);
    }

    // Regression (audit O1): Clipboard.SetText put the recovery key into the clipboard history.
    [Fact]
    public void Only_the_secret_clipboard_writes_to_the_clipboard()
    {
        var writes = new Regex(@"\bClipboard\.Set\w*\(");
        var offenders = AppSources()
            .Where(f => f.File != Path.Combine("Forms", "SecretClipboard.cs") && writes.IsMatch(f.Code))
            .Select(f => f.File)
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void Accounts_are_created_only_by_first_run_setup_and_user_management()
    {
        // Seed data and migrations must not add users; only AuthService (first administrator) and
        // UserService (administrators only, checked by the Authorizer) create accounts.
        var offenders = AppSources()
            .Where(f => Regex.IsMatch(f.Code, @"INSERT\s+INTO\s+Users", RegexOptions.IgnoreCase)
                        && !f.File.EndsWith("UserRepository.cs", StringComparison.Ordinal))
            .Select(f => f.File)
            .ToList();
        Assert.Empty(offenders);

        var callers = AppSources()
            .Where(f => Regex.IsMatch(f.Code, @"_users\.(TryAddFirstUser|Add)\("))
            .Select(f => f.File)
            .ToList();
        Assert.Equal(["Services" + Path.DirectorySeparatorChar + "AuthService.cs", "Services" + Path.DirectorySeparatorChar + "UserService.cs"], callers.Order());

        // User management starts every operation with the administrator check.
        string users = AppSources().Single(f => f.File.EndsWith("UserService.cs", StringComparison.Ordinal)).Code;
        users = users[users.IndexOf("public class UserService", StringComparison.Ordinal)..];
        int publicMethods = Regex.Matches(users, @"\n        public (?!const|UserService\(|static string \w+ =>)[^\n]*\(").Count;
        Assert.Equal(7, publicMethods);
        Assert.Equal(publicMethods, Regex.Matches(users, @"_access\.Require\(Permission\.ManageUsers\)").Count);
    }

    [Fact]
    public void Nothing_is_written_to_logs_or_the_console()
    {
        var offenders = AppSources()
            .Where(f => Regex.IsMatch(f.Code, @"\b(Console\.Write|Debug\.Write|Trace\.Write|File\.AppendAllText)"))
            .Select(f => f.File)
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_password_field_is_masked_and_can_not_be_copied()
    {
        Sta.Run(() =>
        {
            var auth = TestAuth.CreateService();
            var forms = new AccountForm[]
            {
                new SetupForm(auth), new LoginForm(auth), new ChangePasswordForm(auth), new RecoveryForm(auth)
            };
            try
            {
                foreach (var form in forms)
                {
                    var passwordBoxes = Sta.All<InputBox>(form).Where(i => (i.AccessibleName ?? "").Contains("password", StringComparison.OrdinalIgnoreCase)).ToList();
                    Assert.NotEmpty(passwordBoxes);
                    Assert.All(passwordBoxes, i =>
                    {
                        Assert.True(i.Box.UseSystemPasswordChar, $"{form.GetType().Name}: {i.AccessibleName}");
                        Assert.False(i.Box.ShortcutsEnabled);
                        Assert.True(i.Box.MaxLength <= PasswordPolicy.MaximumLength);
                    });
                }
            }
            finally
            {
                foreach (var form in forms) form.Dispose();
            }
        });
    }

    /// <summary>
    /// Regression (audit D8): backups and the files written before a rename (".writing",
    /// ".restoring", ".encrypting", "attendance.db.key.tmp") were not excluded from Git, although
    /// the README says database files and backups are.
    /// </summary>
    [Theory]
    [InlineData("attendance.db")]
    [InlineData("attendance.db-wal")]
    [InlineData("attendance.db.key")]
    [InlineData("attendance.db.key.tmp")]
    [InlineData("attendance.db.v7-20260101-120000.bak")]
    [InlineData("attendance.db.restoring")]
    [InlineData("attendance.db.encrypting")]
    [InlineData("attendance-20260101-120000.backup")]
    [InlineData("attendance-20260101-120000.backup.writing")]
    [InlineData("course-summary.xlsx.writing")]
    [InlineData("preferences.json")]
    [InlineData("preferences.json.tmp")]
    public void Git_ignores_every_file_with_data_that_the_application_writes(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "StudentAttendanceSystem.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);

        // File name patterns only (no folders, no negation), as used for these files.
        var patterns = File.ReadAllLines(Path.Combine(dir!.FullName, ".gitignore"))
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#') && !l.EndsWith('/') && !l.StartsWith('!'))
            .ToList();
        static Regex Glob(string pattern) =>
            new("^" + Regex.Replace(Regex.Escape(pattern), @"\\\*|\\\[([^\]]+)\]", m => m.Value == @"\*" ? "[^/]*" : "[" + m.Groups[1].Value + "]") + "$");

        Assert.Contains(patterns, p => Glob(p).IsMatch(fileName));
    }
}
