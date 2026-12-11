using System.Drawing;
using System.Windows.Forms;
using StudentAttendanceSystem.Forms;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// The real setup, sign-in, password and recovery windows and the application shell, shown
/// off-screen against a temporary database. Dialogs that would block are replaced.
/// </summary>
public class AccountFormTests : IDisposable
{
    private readonly TestDatabase _db = new(seedDemoData: true);
    private readonly string _prefs = Path.Combine(TestDatabase.TempFolder, $"prefs-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        Theme.Set(ThemeMode.Light);
        if (File.Exists(_prefs)) File.Delete(_prefs);
        _db.Dispose();
    }

    private static T OffScreen<T>(T form) where T : Form
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-30000, -30000);
        form.ShowInTaskbar = false;
        return form;
    }

    private static T Shown<T>(T form) where T : Form
    {
        OffScreen(form).Show();
        Application.DoEvents();
        return form;
    }

    private static (AuthService Auth, string Password, string Code) Admin()
    {
        var auth = TestAuth.CreateService();
        string password = TestAuth.NewPassword();
        var setup = auth.CreateFirstAdministrator("head.admin", "Head Administrator", password, password);
        return (auth, password, setup.RecoveryCode!);
    }

    // ---- setup ----------------------------------------------------------------------------------

    [Fact]
    public void Setup_window_shows_errors_inline_and_creates_nothing_for_invalid_input()
    {
        Sta.Run(() =>
        {
            var auth = TestAuth.CreateService();
            using var form = Shown(new SetupForm(auth));
            form.ShowRecoveryCode = (owner, code) => throw new InvalidOperationException("must not be shown");

            form.FullName.Value = "Head Administrator";
            form.UserName.Value = "head.admin";
            form.Password.Value = "too short";
            form.Confirm.Value = "too short";
            form.CreateButton.PerformClick();

            Assert.True(form.Error.Visible);
            Assert.Contains("at least 12", form.Error.Text);
            Assert.True(form.Visible);
            Assert.True(auth.IsSetupRequired());
            Assert.True(form.Password.Box.UseSystemPasswordChar);
            Assert.True(form.Confirm.Box.UseSystemPasswordChar);
        });
    }

    [Fact]
    public void Setup_window_creates_the_administrator_and_shows_the_recovery_code_once()
    {
        Sta.Run(() =>
        {
            var auth = TestAuth.CreateService();
            using var form = Shown(new SetupForm(auth));
            var shownCodes = new List<string>();
            form.ShowRecoveryCode = (owner, code) => shownCodes.Add(code);
            string password = TestAuth.NewPassword();

            form.FullName.Value = "Head Administrator";
            form.UserName.Value = " head.admin ";
            form.Password.Value = password;
            form.Confirm.Value = password;
            form.CreateButton.PerformClick();

            Assert.Equal(DialogResult.OK, form.DialogResult);
            Assert.Equal("head.admin", form.CreatedUserName);
            Assert.Matches("^[A-Z2-9]{5}(-[A-Z2-9]{5}){3}$", Assert.Single(shownCodes));
            Assert.Equal("", form.Password.Value);
            Assert.Equal("", form.Confirm.Value);
            Assert.False(auth.IsSetupRequired());
            Assert.True(auth.SignIn("head.admin", password).Succeeded);
        });
    }

    // ---- sign-in -------------------------------------------------------------------------------

    [Fact]
    public void Sign_in_window_masks_the_password_and_clears_it_after_a_failed_attempt()
    {
        Sta.Run(() =>
        {
            var (auth, password, _) = Admin();
            using var form = Shown(new LoginForm(auth));

            Assert.True(form.Password.Box.UseSystemPasswordChar);
            Assert.False(form.Password.Box.ShortcutsEnabled);
            Assert.Equal(form.SignInButton, form.AcceptButton);

            form.UserName.Value = "head.admin";
            form.Password.Value = password + "-wrong";
            form.SignInButton.PerformClick();

            Assert.True(form.Visible);
            Assert.Null(form.Result);
            Assert.Equal(AuthService.InvalidCredentials, form.Error.Text);
            Assert.True(form.Error.Visible);
            Assert.Equal("", form.Password.Value);
            Assert.Equal("head.admin", form.UserName.Value);
            Assert.False(auth.Session.IsSignedIn);
        });
    }

    [Fact]
    public void Sign_in_window_signs_in_with_the_correct_password()
    {
        Sta.Run(() =>
        {
            var (auth, password, _) = Admin();
            using var form = Shown(new LoginForm(auth, "head.admin"));

            Assert.Equal(form.Password.Box, form.ActiveControl);     // user name was filled in already
            form.Password.Value = password;
            form.SignInButton.PerformClick();

            Assert.Equal(DialogResult.OK, form.DialogResult);
            Assert.True(form.Result!.Succeeded);
            Assert.Equal("head.admin", auth.Session.User!.UserName);
            Assert.Equal("", form.Password.Value);
        });
    }

    [Fact]
    public void Sign_in_window_shows_the_lockout_message()
    {
        Sta.Run(() =>
        {
            var (auth, _, _) = Admin();
            using var form = Shown(new LoginForm(auth, "head.admin"));

            for (int i = 0; i < AuthService.MaxFailedAttempts; i++)
            {
                form.Password.Value = "wrong-" + i;
                form.SignInButton.PerformClick();
            }

            Assert.Contains("Too many failed attempts", form.Error.Text);
        });
    }

    [Fact]
    public void Forgot_password_resets_with_the_recovery_code_and_shows_the_new_code()
    {
        Sta.Run(() =>
        {
            var (auth, _, code) = Admin();
            using var form = Shown(new LoginForm(auth));
            string next = TestAuth.NewPassword();
            string? newCode = null;
            form.RecoverPassword = (owner, a, userName) =>
            {
                using var recovery = Shown(new RecoveryForm(a, "head.admin"));
                string name = recovery.UserName.Value;
                recovery.Code.Value = code;
                recovery.NewPassword.Value = next;
                recovery.Confirm.Value = next;
                recovery.ResetButton.PerformClick();
                return (name, recovery.NewRecoveryCode!);
            };
            form.ShowRecoveryCode = (owner, c) => newCode = c;

            form.ForgotButton.PerformClick();
            form.Password.Value = next;
            form.SignInButton.PerformClick();

            Assert.NotNull(newCode);
            Assert.NotEqual(code, newCode);
            Assert.True(form.Result!.Succeeded);
        });
    }

    [Fact]
    public void Recovery_window_shows_errors_inline()
    {
        Sta.Run(() =>
        {
            var (auth, _, _) = Admin();
            using var form = Shown(new RecoveryForm(auth, "head.admin"));
            string next = TestAuth.NewPassword();

            form.Code.Value = "AAAAA-BBBBB-CCCCC-DDDDD";
            form.NewPassword.Value = next;
            form.Confirm.Value = next;
            form.ResetButton.PerformClick();

            Assert.Equal(AuthService.InvalidRecovery, form.Error.Text);
            Assert.Null(form.NewRecoveryCode);
            Assert.True(form.Visible);
        });
    }

    // ---- recovery code ---------------------------------------------------------------------------

    [Fact]
    public void Recovery_code_window_does_not_close_before_the_code_was_stored()
    {
        Sta.Run(() =>
        {
            using var form = Shown(new RecoveryCodeForm("ABCDE-FGHJK-MNPQR-STUVW"));

            Assert.Equal("ABCDE-FGHJK-MNPQR-STUVW", form.CodeBox.Text);
            Assert.True(form.CodeBox.ReadOnly);
            Assert.False(form.ContinueButton.Enabled);

            form.Close();
            Assert.True(form.Visible);
            Assert.Contains("Confirm that you have stored", form.Error.Text);

            form.Stored.Checked = true;
            Assert.True(form.ContinueButton.Enabled);
            form.ContinueButton.PerformClick();
            Assert.Equal(DialogResult.OK, form.DialogResult);
        });
    }

    // ---- password change ----------------------------------------------------------------------

    [Fact]
    public void Change_password_window_changes_the_password()
    {
        Sta.Run(() =>
        {
            var (auth, password, _) = Admin();
            auth.SignIn("head.admin", password);
            using var form = Shown(new ChangePasswordForm(auth));
            string next = TestAuth.NewPassword();

            form.Current.Value = "wrong";
            form.NewPassword.Value = next;
            form.Confirm.Value = next;
            form.SaveButton.PerformClick();
            Assert.Contains("current password is incorrect", form.Error.Text);

            form.Current.Value = password;
            form.SaveButton.PerformClick();
            Assert.Equal(DialogResult.OK, form.DialogResult);
            Assert.Equal("", form.NewPassword.Value);

            auth.SignOut();
            Assert.True(auth.SignIn("head.admin", next).Succeeded);
        });
    }

    [Fact]
    public void Required_password_change_offers_sign_out_instead_of_cancel()
    {
        Sta.Run(() =>
        {
            var (auth, password, _) = Admin();
            auth.SignIn("head.admin", password);
            using var form = Shown(new ChangePasswordForm(auth, required: true));

            Assert.Equal("New password", form.Heading.Text);
            Assert.Equal("Sign out", ((Button)form.CancelButton!).Text);
        });
    }

    // ---- main window and shell -------------------------------------------------------------------

    [Fact]
    public void Main_window_shows_the_signed_in_user_and_can_change_the_password()
    {
        Sta.Run(() =>
        {
            var auth = TestAuth.SignedInAdmin("head.admin", "Head Administrator");
            using var main = Shown(Program.CreateMainForm(new FakeDialogs(), new JsonPreferencesRepository(_prefs), auth));
            int opened = 0;
            main.ChangePassword = (owner, a) => { opened++; return true; };

            Assert.Equal("Head Administrator", main.UserLabel.Text);
            Assert.Equal("head.admin", main.User.UserName);
            main.ChangePasswordButton.PerformClick();

            Assert.Equal(1, opened);
            Assert.True(main.CurrentPage!.Toast.Visible);
        });
    }

    [Fact]
    public void Main_window_can_only_be_opened_for_a_signed_in_user()
    {
        Sta.Run(() =>
        {
            var auth = TestAuth.CreateService();
            Assert.Throws<InvalidOperationException>(() =>
                Program.CreateMainForm(new FakeDialogs(), new JsonPreferencesRepository(_prefs), auth));
        });
    }

    [Fact]
    public void Shell_starts_with_setup_on_a_new_database()
    {
        Sta.Run(() =>
        {
            var auth = TestAuth.CreateService();
            using var shell = new AppShell(auth, () => throw new InvalidOperationException(), f => OffScreen(f));

            var setup = Assert.IsType<SetupForm>(shell.Current);
            setup.Close();

            Assert.Null(shell.Current);       // closing setup ends the application
        });
    }

    [Fact]
    public void Shell_goes_from_sign_in_to_the_main_window_and_back_after_sign_out()
    {
        Sta.Run(() =>
        {
            var (auth, password, _) = Admin();
            var dialogs = new FakeDialogs();
            using var shell = new AppShell(auth,
                () => Program.CreateMainForm(dialogs, new JsonPreferencesRepository(_prefs), auth), f => OffScreen(f));

            var login = Assert.IsType<LoginForm>(shell.Current);
            login.UserName.Value = "head.admin";
            login.Password.Value = password;
            login.SignInButton.PerformClick();

            var main = Assert.IsType<MainForm>(shell.Current);
            Application.DoEvents();
            Assert.True(auth.Session.IsSignedIn);

            main.SignOutButton.PerformClick();

            Assert.True(main.SignedOut);
            Assert.False(auth.Session.IsSignedIn);
            var again = Assert.IsType<LoginForm>(shell.Current);
            Assert.Equal("head.admin", again.UserName.Value);
            Assert.Equal("", again.Password.Value);

            again.Close();
            Assert.Null(shell.Current);
        });
    }

    [Fact]
    public void Sign_out_is_cancelled_when_the_page_keeps_unsaved_work()
    {
        Sta.Run(() =>
        {
            var (auth, password, _) = Admin();
            var dialogs = new FakeDialogs { Answer = false };      // "stay on the page"
            using var shell = new AppShell(auth,
                () => Program.CreateMainForm(dialogs, new JsonPreferencesRepository(_prefs), auth), f => OffScreen(f));
            var login = (LoginForm)shell.Current!;
            login.UserName.Value = "head.admin";
            login.Password.Value = password;
            login.SignInButton.PerformClick();
            var main = (MainForm)shell.Current!;
            Application.DoEvents();

            // Unsaved attendance: change one status on the Take Attendance page.
            main.Navigate(PageKey.Attendance);
            var page = main.Page<AttendancePage>();
            page.SetStatus(page.Sheet!.Entries.Take(1), StudentAttendanceSystem.Models.AttendanceStatus.Absent);
            Assert.True(page.IsDirty);

            main.SignOut();

            Assert.False(main.SignedOut);
            Assert.Same(main, shell.Current);
            Assert.True(auth.Session.IsSignedIn);
            Assert.NotEmpty(dialogs.Questions);

            dialogs.Answer = true;
            main.Close();
        });
    }
}
