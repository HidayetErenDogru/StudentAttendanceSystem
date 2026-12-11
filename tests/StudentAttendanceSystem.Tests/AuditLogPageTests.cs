using System.Drawing;
using System.Windows.Forms;
using StudentAttendanceSystem.Forms;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// The Audit Log page, including the regression of Phase 8.3: setting the filter combo boxes'
/// first value in the constructor raised SelectedIndexChanged before the other controls existed,
/// and LoadEntries threw a NullReferenceException.
/// </summary>
public class AuditLogPageTests : IDisposable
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

    private MainForm Open(AuthService auth)
    {
        var form = Program.CreateMainForm(_dialogs, new JsonPreferencesRepository(_prefs), auth);
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-30000, -30000);
        form.ShowInTaskbar = false;
        form.Show();
        Application.DoEvents();
        return form;
    }

    private static (FakeAuditLogRepository Log, AuditLogService Service) FakeService()
    {
        var log = new FakeAuditLogRepository();
        var trail = new AuditTrail(log, new SessionContext());
        trail.RecordFor(1, "ann.admin", AuditAction.SignIn, AuditOutcome.Success, "User", 1);
        trail.RecordFor(2, "bob.teacher", AuditAction.AccessDenied, AuditOutcome.Denied, "Course", 3, "Missing permission: ManageCourses");
        return (log, new AuditLogService(log, TestAccess.FakeAdmin()));
    }

    // ---- regression: construction order ----------------------------------------------------------

    [Fact]
    public void Constructor_builds_every_control_before_any_filter_event_and_reads_nothing()
    {
        Sta.Run(() =>
        {
            var (log, service) = FakeService();
            using var page = new AuditLogPage(service, _dialogs);    // threw NullReferenceException

            Assert.Equal(0, log.Reads);             // the first load is OnNavigatedTo's job
            Assert.Empty(page.Shown);
            Assert.Equal(0, page.ActionFilter.SelectedIndex);
            Assert.Equal(0, page.Outcome.SelectedIndex);
            Assert.Empty(_dialogs.Messages);
        });
    }

    [Fact]
    public void Every_filter_works_before_and_after_the_first_load()
    {
        Sta.Run(() =>
        {
            var (log, service) = FakeService();
            using var page = new AuditLogPage(service, _dialogs);

            // Changing filters before the page was ever shown must not throw either.
            page.ActionFilter.SelectedIndex = 1;
            page.Outcome.SelectedIndex = 1;
            page.UseFrom.Checked = true;
            page.UseTo.Checked = true;
            page.Search.Value = "x";
            Assert.True(log.Reads > 0);

            page.OnNavigatedTo(null);
            Assert.Equal(3, page.User.Items.Count);            // All users + 2 names
            page.User.SelectedIndex = 2;
            page.From.Value = page.From.Value.AddDays(-1);
            page.To.Value = page.To.Value.AddDays(1);
            Assert.Empty(_dialogs.Messages);
        });
    }

    [Fact]
    public void Ui_thread_exceptions_fail_the_test_instead_of_hanging_it()
    {
        // Before this fix, an exception inside an event handler opened Windows Forms' modal error
        // window (off-screen) and the whole test run waited forever.
        var error = Assert.Throws<Xunit.Sdk.XunitException>(() => Sta.Run(() =>
        {
            using var form = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-30000, -30000) };
            form.Show();
            form.BeginInvoke(() => throw new InvalidOperationException("raised in the message loop"));
            Application.DoEvents();
        }));
        Assert.Contains("raised in the message loop", error.Message);
    }

    // ---- in the main window ----------------------------------------------------------------------

    [Fact]
    public void Administrator_opens_the_audit_log_from_the_menu_and_sees_the_sign_in()
    {
        Sta.Run(() =>
        {
            using var form = Open(TestAuth.SignedInAdmin());
            Assert.True(form.Pages.ContainsKey(PageKey.AuditLog));
            Assert.Equal("Ctrl+0", form.NavButtons[PageKey.AuditLog].Shortcut);

            Assert.True(form.HandleShortcut(Keys.Control | Keys.D0));
            var page = Assert.IsType<AuditLogPage>(form.CurrentPage);
            Application.DoEvents();

            var signIn = Assert.Single(page.Shown, r => r.Action == "Sign in");
            Assert.Equal(("admin.test", "Success", "User #1"), (signIn.User, signIn.Outcome, signIn.Record));
            Assert.Matches(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d$", signIn.Time);
            Assert.Contains("admin.test", page.User.Items.Cast<object>().Select(o => o.ToString()));
        });
    }

    [Fact]
    public void Eleven_menu_items_never_cover_the_account_panel_with_sign_out()
    {
        Sta.Run(() =>
        {
            using var form = Open(TestAuth.SignedInAdmin());
            Assert.Equal(11, form.NavButtons.Count);
            foreach (var size in new[] { form.MinimumSize, new Size(form.MinimumSize.Width, form.MinimumSize.Height + 60), new Size(1400, 1000) })
            {
                form.Size = size;
                Application.DoEvents();
                Assert.True(form.AccountPanelVisible, $"Account panel covered at {size}");
                Assert.InRange(form.MenuItemHeight, form.LogicalToDeviceUnits(MainForm.MinMenuItemHeight), form.LogicalToDeviceUnits(44));
                Assert.True(form.SignOutButton.Visible);
            }
        });
    }

    [Fact]
    public void Filters_on_the_page_narrow_the_list()
    {
        Sta.Run(() =>
        {
            var auth = TestAuth.SignedInAdmin();
            TestAuth.CreateService().SignIn("admin.test", "Wrong-Password-1");
            using var form = Open(auth);
            form.Navigate(PageKey.AuditLog);
            var page = form.Page<AuditLogPage>();

            int all = page.Shown.Count;
            Assert.True(page.Outcome.SelectValue(AuditOutcome.Failure));
            var failure = Assert.Single(page.Shown);
            Assert.Equal("Wrong password", failure.Details);

            page.Outcome.SelectedIndex = 0;
            page.ActionFilter.SelectedIndex = page.ActionFilter.Items.Cast<object>().ToList().FindIndex(o => o.ToString() == "First administrator created");
            Assert.Single(page.Shown);

            page.ActionFilter.SelectedIndex = 0;
            page.Search.Value = "wrong pass";
            Assert.Single(page.Shown);
            page.Search.Value = "";
            Assert.Equal(all, page.Shown.Count);
            Assert.Equal($"{all} entries", page.Count.Text);
        });
    }

    [Fact]
    public void Verify_integrity_reports_an_intact_log()
    {
        Sta.Run(() =>
        {
            using var form = Open(TestAuth.SignedInAdmin());
            form.Navigate(PageKey.AuditLog);
            var page = form.Page<AuditLogPage>();
            page.Verify.PerformClick();

            var message = Assert.Single(_dialogs.Messages);
            Assert.Equal((MessageKind.Success, "Audit log intact"), (message.Kind, message.Title));
            Assert.Equal("Audit log verified", page.Shown[0].Action);
        });
    }

    [Fact]
    public void Instructors_have_no_audit_log_page_or_shortcut()
    {
        Sta.Run(() =>
        {
            string password = TestAuth.NewPassword();
            TestAuth.AddUser("plain.teacher", password);
            var auth = TestAuth.CreateService();
            Assert.True(auth.SignIn("plain.teacher", password).Succeeded);
            using var form = Open(auth);

            Assert.False(form.Pages.ContainsKey(PageKey.AuditLog));
            Assert.False(form.NavButtons.ContainsKey(PageKey.AuditLog));
            Assert.False(form.Navigate(PageKey.AuditLog));
            Assert.DoesNotContain(new AuditLogRepository().ReadAll(), e => e.Action == AuditAction.AccessDenied);   // hiding a page is not an attempt
        });
    }

    [Fact]
    public void Page_follows_the_dark_theme()
    {
        Sta.Run(() =>
        {
            using var form = Open(TestAuth.SignedInAdmin());
            form.Navigate(PageKey.AuditLog);
            var page = form.Page<AuditLogPage>();

            Theme.Set(ThemeMode.Dark);
            Application.DoEvents();

            Assert.Equal(Theme.Dark.Surface, page.Grid.BackgroundColor);
            Assert.Equal(Theme.Dark.Input, page.Search.Box.BackColor);
            Assert.Equal((Theme.Dark.PresentBack, Theme.Dark.PresentFore), StatusColors.Badge("Success", Theme.Dark));
            Assert.Equal((Theme.Dark.AbsentBack, Theme.Dark.AbsentFore), StatusColors.Badge("Denied", Theme.Dark));
            Assert.Equal((Theme.Dark.ExcusedBack, Theme.Dark.ExcusedFore), StatusColors.Badge("Failure", Theme.Dark));
        });
    }

    [Fact]
    public void Action_names_read_as_text()
    {
        Assert.Equal("Sign in", AuditLogPage.ActionText(AuditAction.SignIn));
        Assert.Equal("User role changed", AuditLogPage.ActionText(AuditAction.UserRoleChanged));
        Assert.Equal(AuditLogPage.NoUser, AuditLogPage.ToRow(new AuditEntry(1, DateTime.UtcNow, null, null, AuditAction.SignIn,
            AuditOutcome.Failure, null, null, null, AuditChain.Genesis, AuditChain.Genesis)).User);
    }
}
