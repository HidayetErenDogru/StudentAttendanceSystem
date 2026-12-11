using System.Drawing;
using System.Windows.Forms;
using StudentAttendanceSystem.Forms;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// Regression (audit O2): a session stayed open until the user signed out, so anyone could use a
/// window left open on a shared computer. After 15 minutes without input the session now locks.
/// </summary>
public class SessionLockTests : IDisposable
{
    private readonly TestDatabase _db = new(seedDemoData: true);
    private readonly string _prefs = Path.Combine(TestDatabase.TempFolder, $"prefs-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        if (File.Exists(_prefs)) File.Delete(_prefs);
        _db.Dispose();
    }

    private static (AuthService Auth, string Password) Admin()
    {
        var auth = TestAuth.CreateService();
        string password = TestAuth.NewPassword();
        Assert.True(auth.CreateFirstAdministrator("lock.admin", "Lock Administrator", password, password).Succeeded);
        Assert.True(auth.SignIn("lock.admin", password).Succeeded);
        return (auth, password);
    }

    private static StudentService Students(AuthService auth) =>
        new(new StudentRepository(), new Authorizer(new UserRepository(), new CourseRepository(), auth.Session, auth.Audit));

    private static List<AuditEntry> Audit(AuditAction action) =>
        new AuditLogRepository().ReadAll().Where(e => e.Action == action).ToList();

    // ---- service --------------------------------------------------------------------------------

    [Fact]
    public void A_locked_session_is_refused_by_every_service_until_the_password_is_entered()
    {
        var (auth, password) = Admin();
        var students = Students(auth);
        Assert.NotEmpty(students.GetAll());

        auth.LockSession(MainForm.IdleLockAfter);

        Assert.True(auth.Session.IsSignedIn);
        Assert.True(auth.Session.IsLocked);
        Assert.Throws<AccessDeniedException>(() => students.GetAll());
        var locked = Assert.Single(Audit(AuditAction.SessionLocked));
        Assert.Equal("No activity for 15 minutes", locked.Details);

        var wrong = auth.UnlockSession("not the password");
        Assert.False(wrong.Succeeded);
        Assert.False(wrong.SessionEnded);
        Assert.Equal("The password is incorrect.", wrong.Error);
        Assert.Equal("Enter your password.", auth.UnlockSession("").Error);
        Assert.True(auth.Session.IsLocked);

        Assert.True(auth.UnlockSession(password).Succeeded);
        Assert.False(auth.Session.IsLocked);
        Assert.NotEmpty(students.GetAll());
        Assert.Equal(0, new UserRepository().FindByUserName("lock.admin")!.FailedLoginCount);   // the wrong attempt is forgiven
        var unlocks = Audit(AuditAction.SessionUnlocked);
        Assert.Equal([AuditOutcome.Failure, AuditOutcome.Success], unlocks.Select(e => e.Outcome));
        Assert.DoesNotContain(new AuditLogRepository().ReadAll(), e => (e.Details ?? "").Contains(password, StringComparison.Ordinal));
    }

    [Fact]
    public void Wrong_passwords_while_locked_lead_to_the_lockout_and_sign_the_user_out()
    {
        var (auth, password) = Admin();
        auth.LockSession(MainForm.IdleLockAfter);

        UnlockResult result = UnlockResult.Success;
        for (int i = 0; i < AuthService.MaxFailedAttempts; i++)
            result = auth.UnlockSession("wrong password " + i);

        Assert.True(result.SessionEnded);
        Assert.StartsWith("Too many failed attempts", result.Error);
        Assert.False(auth.Session.IsSignedIn);
        Assert.Single(Audit(AuditAction.AccountLocked));
        Assert.StartsWith("Too many failed attempts", TestAuth.CreateService().SignIn("lock.admin", password).Error);
    }

    [Fact]
    public void An_account_deactivated_while_locked_can_not_unlock()
    {
        Admin();
        string password = TestAuth.NewPassword();
        var teacher = TestAuth.AddUser("lock.teacher", password, UserRole.Instructor);
        var auth = TestAuth.CreateService();
        Assert.True(auth.SignIn("lock.teacher", password).Succeeded);
        auth.LockSession(MainForm.IdleLockAfter);

        new UserRepository().Update(teacher.UserID, teacher.DisplayName, UserRole.Instructor, isActive: false);
        var result = auth.UnlockSession(password);

        Assert.True(result.SessionEnded);
        Assert.False(auth.Session.IsSignedIn);
    }

    // ---- lock window ----------------------------------------------------------------------------

    private static T Shown<T>(T form) where T : Form
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-30000, -30000);
        form.ShowInTaskbar = false;
        form.Show();
        Application.DoEvents();
        return form;
    }

    [Fact]
    public void Lock_window_unlocks_with_the_password_and_offers_only_sign_out_after_the_lockout()
    {
        Sta.Run(() =>
        {
            var (auth, password) = Admin();
            auth.LockSession(MainForm.IdleLockAfter);
            using (var form = Shown(new SessionLockForm(auth, MainForm.IdleLockAfter)))
            {
                Assert.False(form.ControlBox);
                string description = Sta.All<Control>(form).Select(c => c.Text).Single(t => t.Contains("locked after", StringComparison.Ordinal));
                Assert.Contains("15 minutes", description);
                Assert.Contains("Lock Administrator", description);

                form.Password.Value = "wrong password";
                form.UnlockButton.PerformClick();
                Assert.True(form.Visible);
                Assert.Equal("The password is incorrect.", form.Error.Text);
                Assert.Equal("", form.Password.Value);

                form.Password.Value = password;
                form.UnlockButton.PerformClick();
                Assert.Equal(DialogResult.OK, form.DialogResult);
                Assert.False(auth.Session.IsLocked);
            }

            auth.LockSession(MainForm.IdleLockAfter);
            using (var form = Shown(new SessionLockForm(auth, MainForm.IdleLockAfter)))
            {
                for (int i = 0; i < AuthService.MaxFailedAttempts; i++)
                {
                    form.Password.Value = "wrong password " + i;
                    form.UnlockButton.PerformClick();
                }
                Assert.False(auth.Session.IsSignedIn);
                Assert.False(form.UnlockButton.Enabled);
                Assert.StartsWith("Too many failed attempts", form.Error.Text);
                form.SignOutButton.PerformClick();
                Assert.Equal(DialogResult.Cancel, form.DialogResult);
            }
        });
    }

    // ---- main window ----------------------------------------------------------------------------

    private MainForm OpenMainWindow(AuthService auth, FakeDialogs dialogs)
    {
        var main = Program.CreateMainForm(dialogs, new JsonPreferencesRepository(_prefs), auth);
        Shown(main);
        return main;
    }

    [Fact]
    public void Main_window_locks_after_fifteen_minutes_without_input_and_hides_the_data()
    {
        Sta.Run(() =>
        {
            var (auth, password) = Admin();
            using var main = OpenMainWindow(auth, new FakeDialogs());
            var page = main.CurrentPage!;

            main.IdleTime = () => TimeSpan.FromMinutes(14);
            Assert.False(main.CheckIdle());

            bool? dataVisibleWhileLocked = null, deniedWhileLocked = null;
            main.IdleTime = () => MainForm.IdleLockAfter;
            main.ShowLock = (owner, a) =>
            {
                dataVisibleWhileLocked = page.Visible || main.NavButtons.Values.Any(b => b.Visible);
                deniedWhileLocked = a.Session.IsLocked && !Students(a).GetAllowed();
                return a.UnlockSession(password).Succeeded;
            };
            Assert.True(main.CheckIdle());

            Assert.False(dataVisibleWhileLocked);
            Assert.True(deniedWhileLocked);
            Assert.False(main.IsLocked);
            Assert.True(page.Visible);
            Assert.True(main.Visible);
            Assert.False(main.SignedOut);
            Assert.True(auth.Session.IsSignedIn);
        });
    }

    [Fact]
    public void Signing_out_from_the_lock_window_discards_unsaved_work_without_asking()
    {
        Sta.Run(() =>
        {
            var (auth, _) = Admin();
            var dialogs = new FakeDialogs { Answer = false };     // would mean "stay on the page"
            var main = OpenMainWindow(auth, dialogs);
            main.Navigate(PageKey.Attendance);
            var page = main.Page<AttendancePage>();
            page.SetStatus(page.Sheet!.Entries.Take(1), AttendanceStatus.Absent);
            Assert.True(page.IsDirty);

            main.ShowLock = (owner, a) => false;
            main.LockNow();
            Application.DoEvents();

            Assert.True(main.SignedOut);
            Assert.True(main.IsDisposed || !main.Visible);
            Assert.Empty(dialogs.Questions);
            main.Dispose();
        });
    }

    [Fact]
    public void The_lock_window_opens_over_an_open_dialog_and_signing_out_closes_both()
    {
        Sta.Run(() =>
        {
            var (auth, _) = Admin();
            var main = OpenMainWindow(auth, new FakeDialogs());
            IWin32Window? lockOwner = null;
            DialogResult? dialogResult = null;
            main.ShowLock = (owner, a) => { lockOwner = owner; return false; };

            using var dialog = new Form { Text = "An open dialog", ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-30000, -30000) };
            main.BeginInvoke(new Action(() =>
            {
                main.BeginInvoke(new Action(main.LockNow));       // runs inside the dialog's message loop
                dialogResult = dialog.ShowDialog(main);
            }));

            var timeout = DateTime.UtcNow.AddSeconds(15);
            while (!main.IsDisposed && main.Visible && DateTime.UtcNow < timeout)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }

            Assert.Same(dialog, lockOwner);
            Assert.Equal(DialogResult.Cancel, dialogResult);
            Assert.True(main.SignedOut);
            Assert.True(main.IsDisposed || !main.Visible);
            main.Dispose();
        });
    }

    [Fact]
    public void A_window_that_just_opened_is_never_idle_long_enough_to_lock()
    {
        // Test runs and CI machines may have had no keyboard or mouse input for hours.
        Sta.Run(() =>
        {
            var (auth, _) = Admin();
            using var main = OpenMainWindow(auth, new FakeDialogs());
            Assert.True(main.IdleTime() < TimeSpan.FromMinutes(1));
            Assert.False(main.CheckIdle());
        });
    }
}

internal static class LockTestExtensions
{
    /// <summary>True if the service lets the current user list students.</summary>
    public static bool GetAllowed(this StudentService students)
    {
        try { students.GetAll(); return true; }
        catch (AccessDeniedException) { return false; }
    }
}
