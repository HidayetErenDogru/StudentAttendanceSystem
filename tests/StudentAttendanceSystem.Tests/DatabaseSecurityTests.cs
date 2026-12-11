using System.Drawing;
using System.Windows.Forms;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Forms;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>The recovery key through the service layer and the windows (administrators only, audited).</summary>
public class DatabaseSecurityTests : IDisposable
{
    private readonly TestDatabase _db = new(seedDemoData: true);
    private readonly string _prefs = Path.Combine(TestDatabase.TempFolder, $"prefs-{Guid.NewGuid():N}.json");
    private readonly FakeDialogs _dialogs = new();

    public void Dispose()
    {
        Theme.Set(ThemeMode.Light);
        if (File.Exists(_prefs)) File.Delete(_prefs);
        _db.Dispose();
    }

    private static DatabaseSecurityService Service(Authorizer access) => new(new DatabaseKeyRepository(), access);

    private static List<AuditEntry> Entries(AuditAction action) =>
        new AuditLogRepository().ReadAll().Where(e => e.Action == action).ToList();

    private static Authorizer Instructor()
    {
        var teacher = TestAuth.AddUser("key.teacher", TestAuth.NewPassword());
        return TestAccess.For(TestAccess.Session(teacher));
    }

    private MainForm Open(AuthService auth)
    {
        var form = Program.CreateMainForm(_dialogs, new JsonPreferencesRepository(_prefs), auth);
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-30000, -30000);
        form.ShowInTaskbar = false;
        return form;
    }

    // ---- service -----------------------------------------------------------------------------------

    [Fact]
    public void Administrator_sees_the_recovery_key_and_each_view_is_audited_without_the_key()
    {
        var service = Service(TestAccess.DatabaseAdmin());

        Assert.True(service.CanManage);
        Assert.True(service.RecoveryKeyNeedsConfirmation());
        string key = service.RevealRecoveryKey();

        Assert.Equal(Database.GetRecoveryKey(), key);
        var viewed = Assert.Single(Entries(AuditAction.RecoveryKeyViewed));
        Assert.Equal("db.admin", viewed.UserName);
        var everything = string.Join("|", new AuditLogRepository().ReadAll().Select(e => e.Details + e.EntityType));
        Assert.DoesNotContain(key, everything);
        Assert.DoesNotContain(key.Replace("-", ""), everything);
    }

    [Fact]
    public void Confirming_storage_is_remembered_and_audited()
    {
        var service = Service(TestAccess.DatabaseAdmin());
        service.ConfirmRecoveryKeyStored();

        Assert.False(service.RecoveryKeyNeedsConfirmation());
        Assert.True(Database.IsRecoveryKeyConfirmed());
        Assert.Single(Entries(AuditAction.RecoveryKeyConfirmed));
    }

    [Fact]
    public void Instructor_can_not_see_the_recovery_key_and_is_never_asked()
    {
        var service = Service(Instructor());

        Assert.False(service.CanManage);
        Assert.False(service.RecoveryKeyNeedsConfirmation());
        Assert.Throws<AccessDeniedException>(() => service.RevealRecoveryKey());
        Assert.Throws<AccessDeniedException>(() => service.ConfirmRecoveryKeyStored());

        Assert.False(Database.IsRecoveryKeyConfirmed());
        Assert.Empty(Entries(AuditAction.RecoveryKeyViewed));
        Assert.Equal(2, Entries(AuditAction.AccessDenied).Count(e => e.Details!.Contains("ManageDatabaseSecurity")));
    }

    [Fact]
    public void Instructors_do_not_have_the_permission_and_administrators_do()
    {
        Assert.True(RolePermissions.Has(UserRole.Admin, Permission.ManageDatabaseSecurity));
        Assert.False(RolePermissions.Has(UserRole.Instructor, Permission.ManageDatabaseSecurity));
    }

    [Fact]
    public void Start_up_events_are_audited_without_a_user()
    {
        var session = new SessionContext();
        var trail = new AuditTrail(new AuditLogRepository(), session);

        DatabaseSecurityService.RecordStartup(trail, encryptedExistingDatabase: false, encryptedBackups: 0, unlockedWithRecoveryKey: false);
        Assert.Empty(Entries(AuditAction.DatabaseEncrypted));

        DatabaseSecurityService.RecordStartup(trail, encryptedExistingDatabase: true, encryptedBackups: 2, unlockedWithRecoveryKey: true);
        var encrypted = Assert.Single(Entries(AuditAction.DatabaseEncrypted));
        Assert.Null(encrypted.UserID);
        Assert.Contains("backups encrypted: 2", encrypted.Details);
        Assert.Single(Entries(AuditAction.DatabaseUnlockedWithRecoveryKey));
        Assert.True(new AuditLogService(new AuditLogRepository(), TestAccess.DatabaseAdmin()).VerifyIntegrity().IsIntact);
    }

    // ---- windows -----------------------------------------------------------------------------------

    [Fact]
    public void Main_window_asks_an_administrator_until_the_recovery_key_is_confirmed()
    {
        Sta.Run(() =>
        {
            var auth = TestAuth.SignedInAdmin();
            var shownKeys = new List<string>();
            using (var form = Open(auth))
            {
                form.PresentRecoveryKey = (owner, key) => { shownKeys.Add(key); return false; };    // "Remind me later"
                form.PromptForRecoveryKey();
            }
            Assert.Equal(new[] { Database.GetRecoveryKey() }, shownKeys);
            Assert.False(Database.IsRecoveryKeyConfirmed());

            using (var form = Open(auth))
            {
                form.PresentRecoveryKey = (owner, key) => { shownKeys.Add(key); return true; };
                form.PromptForRecoveryKey();
                form.PresentRecoveryKey = (owner, key) => throw new InvalidOperationException("asked again");
                form.PromptForRecoveryKey();                                              // confirmed: not asked again
            }
            Assert.Equal(2, shownKeys.Count);
            Assert.True(Database.IsRecoveryKeyConfirmed());
        });
    }

    [Fact]
    public void Main_window_prompts_only_when_the_application_asks_it_to()
    {
        Sta.Run(() =>
        {
            using var form = Open(TestAuth.SignedInAdmin());
            bool asked = false;
            form.PresentRecoveryKey = (owner, key) => { asked = true; return false; };
            form.Show();
            Application.DoEvents();
            Assert.False(form.AskToStoreRecoveryKey);
            Assert.False(asked);
        });
    }

    [Fact]
    public void Instructor_main_window_never_shows_the_recovery_key()
    {
        Sta.Run(() =>
        {
            string password = TestAuth.NewPassword();
            TestAuth.AddUser("key.teacher2", password);
            var auth = TestAuth.CreateService();
            Assert.True(auth.SignIn("key.teacher2", password).Succeeded);
            using var form = Open(auth);
            form.PresentRecoveryKey = (owner, key) => throw new InvalidOperationException("shown to an instructor");
            form.PromptForRecoveryKey();
            Assert.Empty(Entries(AuditAction.AccessDenied));
        });
    }

    [Fact]
    public void Backup_page_offers_the_recovery_key_and_instructors_have_no_backup_page()
    {
        Sta.Run(() =>
        {
            using (var admin = Open(TestAuth.SignedInAdmin()))
            {
                var page = admin.Page<BackupPage>();
                string? shown = null;
                page.PresentRecoveryKey = (owner, key) => { shown = key; return true; };
                page.ShowRecoveryKey();
                Assert.Equal(Database.GetRecoveryKey(), shown);
                Assert.True(Database.IsRecoveryKeyConfirmed());
            }

            string password = TestAuth.NewPassword();
            TestAuth.AddUser("key.teacher3", password);
            var auth = TestAuth.CreateService();
            Assert.True(auth.SignIn("key.teacher3", password).Succeeded);
            using var teacher = Open(auth);
            Assert.False(teacher.Pages.ContainsKey(PageKey.Backup));
        });
    }

    [Fact]
    public void Recovery_key_window_needs_the_confirmation_to_continue_but_can_be_closed_for_later()
    {
        Sta.Run(() =>
        {
            string key = DatabaseKey.ToRecoveryKey(DatabaseKey.Generate());
            using var form = new DatabaseRecoveryKeyForm(key, firstTime: true);
            Assert.Equal(key, form.KeyBox.Text.Replace(Environment.NewLine, ""));
            Assert.Equal(2, form.KeyBox.Lines.Length);
            Assert.False(form.ContinueButton.Enabled);
            form.Stored.Checked = true;
            Assert.True(form.ContinueButton.Enabled);
            Assert.Equal("Remind me later", form.LaterButton.Text);
            Assert.Same(form.LaterButton, form.CancelButton);
        });
    }

    [Fact]
    public void Unlock_window_accepts_only_a_key_the_callback_accepts()
    {
        Sta.Run(() =>
        {
            var tried = new List<string>();
            using var form = new UnlockDatabaseForm("The key is missing.", text => { tried.Add(text); return text == "right"; });
            form.Show();
            form.KeyBox.Box.Text = "wrong";
            form.UnlockButton.PerformClick();
            Assert.Equal(1, form.FailedAttempts);
            Assert.True(form.Error.Visible);
            Assert.True(form.Visible);

            form.KeyBox.Box.Text = "right";
            form.UnlockButton.PerformClick();
            Assert.Equal(DialogResult.OK, form.DialogResult);
            Assert.Equal(new[] { "wrong", "right" }, tried);
        });
    }
}
