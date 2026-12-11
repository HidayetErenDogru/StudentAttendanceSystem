using System;
using System.Windows.Forms;
using StudentAttendanceSystem.Localization;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>
    /// Decides which window is shown: first-run setup, sign-in, the required password change,
    /// then the main window. Signing out closes the main window and shows the sign-in window
    /// again; closing any of them without continuing ends the application.
    /// Choosing another language closes the sign-in or main window and opens it again, built in
    /// that language; the user stays signed in.
    /// </summary>
    public sealed class AppShell : ApplicationContext
    {
        private readonly AuthService _auth;
        private readonly Func<MainForm> _createMainForm;
        private readonly Action<Form>? _beforeShow;
        private readonly PreferencesService? _preferences;
        private readonly Func<bool>? _addDemoData;

        /// <param name="createMainForm">Creates the main window for the user who has just signed in.</param>
        /// <param name="beforeShow">Called with each window before it is shown (tests move it off-screen).</param>
        /// <param name="preferences">Where a chosen language is saved for the next start (none in some tests).</param>
        public AppShell(AuthService auth, Func<MainForm> createMainForm, Action<Form>? beforeShow = null, PreferencesService? preferences = null,
                        Func<bool>? addDemoData = null)
        {
            _addDemoData = addDemoData;
            _preferences = preferences;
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
            var form = new SetupForm(_auth, _addDemoData);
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
                if (form.ChosenLanguage is AppLanguage language)
                {
                    UseLanguage(language);
                    ShowLogin(form.UserName.Value);
                    return;
                }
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

        private void ShowMain(MainForm? previous = null)
        {
            var main = _createMainForm();
            bool languageNotSaved = false;
            if (previous != null)
            {
                // The same window again, in another language: same place, same page, no start-up prompts.
                main.AskToStoreRecoveryKey = false;
                main.StartPosition = FormStartPosition.Manual;
                main.Bounds = previous.WindowState == FormWindowState.Normal ? previous.Bounds : previous.RestoreBounds;
                main.WindowState = previous.WindowState == FormWindowState.Maximized ? FormWindowState.Maximized : FormWindowState.Normal;
                if (previous.CurrentPage is Page page) main.Navigate(page.Key);
                languageNotSaved = previous.Tag is LanguageNotSaved;
            }
            main.FormClosed += (s, e) =>
            {
                if (main.RequestedLanguage is AppLanguage language)
                {
                    if (!UseLanguage(language)) main.Tag = new LanguageNotSaved();
                    ShowMain(main);
                    return;
                }
                _auth.SignOut();
                if (main.SignedOut) ShowLogin(main.User.UserName);
                else Exit();
            };
            Show(main);
            if (languageNotSaved)
                main.CurrentPage?.Toast.Show(MessageKind.Warning, L.T("The language was changed, but it could not be saved for the next start."));
        }

        private void Show(Form form)
        {
            Current = form;
            _beforeShow?.Invoke(form);
            form.Show();
            form.Activate();
        }

        /// <summary>Switches the interface language and saves it for the next start. False when it could not be saved.</summary>
        private bool UseLanguage(AppLanguage language)
        {
            L.Use(language);
            return _preferences?.TrySaveLanguage(language) ?? true;
        }

        private sealed class LanguageNotSaved { }

        private void Exit()
        {
            Current = null;
            _auth.SignOut();
            ExitThread();
        }
    }
}
