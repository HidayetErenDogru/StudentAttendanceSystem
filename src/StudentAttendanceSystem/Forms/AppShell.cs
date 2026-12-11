using System;
using System.Windows.Forms;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>
    /// Decides which window is shown: first-run setup, sign-in, the required password change,
    /// then the main window. Signing out closes the main window and shows the sign-in window
    /// again; closing any of them without continuing ends the application.
    /// </summary>
    public sealed class AppShell : ApplicationContext
    {
        private readonly AuthService _auth;
        private readonly Func<MainForm> _createMainForm;
        private readonly Action<Form>? _beforeShow;

        /// <param name="createMainForm">Creates the main window for the user who has just signed in.</param>
        /// <param name="beforeShow">Called with each window before it is shown (tests move it off-screen).</param>
        public AppShell(AuthService auth, Func<MainForm> createMainForm, Action<Form>? beforeShow = null)
        {
            _auth = auth ?? throw new ArgumentNullException(nameof(auth));
            _createMainForm = createMainForm ?? throw new ArgumentNullException(nameof(createMainForm));
            _beforeShow = beforeShow;

            if (_auth.IsSetupRequired()) ShowSetup();
            else ShowLogin(null);
        }

        /// <summary>The window shown at the moment (for tests).</summary>
        public Form? Current { get; private set; }

        private void ShowSetup()
        {
            var form = new SetupForm(_auth);
            form.FormClosed += (s, e) =>
            {
                if (form.CreatedUserName is string name) ShowLogin(name);
                else Exit();
            };
            Show(form);
        }

        private void ShowLogin(string? userName)
        {
            var form = new LoginForm(_auth, userName);
            form.FormClosed += (s, e) =>
            {
                if (form.Result?.Session is not { } session)
                {
                    Exit();
                    return;
                }
                if (form.Result.MustChangePassword && !ChangeRequiredPassword())
                {
                    _auth.SignOut();
                    ShowLogin(session.UserName);
                    return;
                }
                ShowMain();
            };
            Show(form);
        }

        private bool ChangeRequiredPassword()
        {
            using var form = new ChangePasswordForm(_auth, required: true);
            return form.ShowDialog() == DialogResult.OK;
        }

        private void ShowMain()
        {
            var main = _createMainForm();
            main.FormClosed += (s, e) =>
            {
                _auth.SignOut();
                if (main.SignedOut) ShowLogin(main.User.UserName);
                else Exit();
            };
            Show(main);
        }

        private void Show(Form form)
        {
            Current = form;
            _beforeShow?.Invoke(form);
            form.Show();
            form.Activate();
        }

        private void Exit()
        {
            Current = null;
            _auth.SignOut();
            ExitThread();
        }
    }
}
