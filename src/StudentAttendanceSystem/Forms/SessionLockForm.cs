using System;
using System.Windows.Forms;
using StudentAttendanceSystem.Localization;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>
    /// Shown over the main window when the session was locked after inactivity. Only the signed-in
    /// user's password unlocks it. Result OK: unlocked. Cancel: the user is signed out (chosen, or
    /// after too many wrong passwords, in which case the service has already ended the session).
    /// </summary>
    public sealed class SessionLockForm : AccountForm
    {
        private readonly AuthService _auth;

        public SessionLockForm(AuthService auth, TimeSpan idle)
            : base(L.T("Session locked"), Describe(auth, idle))
        {
            _auth = auth;
            ControlBox = false;     // unlock or sign out: nothing else

            Password = AddField(L.T("Password"), Glyphs.Lock, password: true);
            AddText(L.T("Signing out discards changes that were not saved."), TextStyle.Small);

            UnlockButton = new AppButton(L.T("Unlock"), ButtonKind.Primary);
            UnlockButton.Click += (s, e) => TryUnlock();
            SignOutButton = new AppButton(L.T("Sign out"), ButtonKind.Secondary);
            SignOutButton.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            AddButtons(UnlockButton, SignOutButton);
            AcceptButton = UnlockButton;
            ActiveControl = Password.Box;
        }

        private static string Describe(AuthService auth, TimeSpan idle)
        {
            ArgumentNullException.ThrowIfNull(auth);
            return L.F("The session was locked after {0} minutes without activity. Enter the password of {1} to continue.",
                (int)Math.Round(idle.TotalMinutes), auth.Session.RequireUser().DisplayName);
        }

        public InputBox Password { get; }
        public AppButton UnlockButton { get; }
        public AppButton SignOutButton { get; }

        private void TryUnlock()
        {
            var result = _auth.UnlockSession(Password.Box.Text);
            Password.Box.Clear();
            if (result.Succeeded)
            {
                DialogResult = DialogResult.OK;
                Close();
                return;
            }
            ShowError(result.Error ?? "");
            if (result.SessionEnded)
            {
                // Signed out by the service (account locked or no longer active): only signing out is left.
                Password.Enabled = UnlockButton.Enabled = false;
                AcceptButton = SignOutButton;
                SignOutButton.Focus();
                return;
            }
            Password.Box.Focus();
        }
    }
}
