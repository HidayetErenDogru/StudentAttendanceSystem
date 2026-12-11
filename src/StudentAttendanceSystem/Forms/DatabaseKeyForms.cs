using System;
using System.Drawing;
using System.Windows.Forms;

using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>
    /// Shows the database recovery key to an administrator. The key can be shown again later
    /// (Audit Log page), so "Remind me later" is allowed; "Continue" needs the confirmation.
    /// </summary>
    public sealed class DatabaseRecoveryKeyForm : AccountForm
    {
        public DatabaseRecoveryKeyForm(string recoveryKey, bool firstTime)
            : base(L.T("Database recovery key"),
                   (firstTime ? L.T("The database is now encrypted.") + " " : "") +
                   L.T("Its key is stored on this computer. If the computer breaks, Windows is reinstalled or the database is moved to another computer, only this recovery key opens it. Print it or store it in a password manager, away from this computer. Anyone with the recovery key and a copy of the database can read it."))
        {
            KeyBox = new TextBox
            {
                Text = TwoLines(recoveryKey),
                ReadOnly = true,
                Multiline = true,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 12f),
                TextAlign = HorizontalAlignment.Center,
                Width = FieldWidth,
                Height = 54,
                Margin = new Padding(0, 0, 0, 12),
                AccessibleName = L.T("Recovery key")
            };
            AddControl(KeyBox);
            SecretClipboard.Protect(KeyBox, () => recoveryKey);

            Stored = new CheckBox { Text = L.T("I have stored the recovery key in a safe place"), AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
            AddControl(Stored);

            CopyButton = new AppButton(L.T("Copy"), ButtonKind.Secondary);
            CopyButton.Click += (s, e) => SecretClipboard.Current.Copy(recoveryKey);
            ContinueButton = new AppButton(L.T("Continue"), ButtonKind.Primary) { Enabled = false };
            ContinueButton.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            LaterButton = new AppButton(firstTime ? L.T("Remind me later") : L.T("Close"), ButtonKind.Secondary);
            LaterButton.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            Stored.CheckedChanged += (s, e) => ContinueButton.Enabled = Stored.Checked;
            AddButtons(ContinueButton, CopyButton, LaterButton);
            CancelButton = LaterButton;
            ActiveControl = Stored;
        }

        public TextBox KeyBox { get; }
        public CheckBox Stored { get; }
        public AppButton ContinueButton { get; }
        public AppButton LaterButton { get; }

        /// <summary>Copies the recovery key, kept out of the clipboard history (see <see cref="SecretClipboard"/>).</summary>
        public AppButton CopyButton { get; }

        /// <summary>Six groups on the first line, five on the second.</summary>
        private static string TwoLines(string key)
        {
            var groups = key.Split('-');
            int half = (groups.Length + 1) / 2;
            return string.Join("-", groups[..half]) + "-" + Environment.NewLine + string.Join("-", groups[half..]);
        }
    }

    /// <summary>
    /// At start-up, when the database key can not be read on this computer: asks for the recovery
    /// key. The check itself is a callback, so this window does not touch the database.
    /// </summary>
    public sealed class UnlockDatabaseForm : AccountForm
    {
        private readonly Func<string, bool> _unlock;
        private readonly string _wrongKey;

        public UnlockDatabaseForm(string reason, Func<string, bool> unlock, string? title = null, string? wrongKeyMessage = null)
            : base(title ?? L.T("Unlock the database"), reason + " " + L.T("Enter the recovery key that an administrator stored when the database was encrypted."))
        {
            _unlock = unlock ?? throw new ArgumentNullException(nameof(unlock));
            _wrongKey = wrongKeyMessage ?? L.T("This recovery key does not open the database. Check each group of five characters.");
            KeyBox = AddField(L.T("Recovery key"), Glyphs.Lock, maxLength: 80);
            UnlockButton = new AppButton(L.T("Unlock"), ButtonKind.Primary);
            UnlockButton.Click += (s, e) => TryUnlock();
            var exit = new AppButton(L.T("Exit"), ButtonKind.Secondary);
            exit.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            AddButtons(UnlockButton, exit);
            AcceptButton = UnlockButton;
            CancelButton = exit;
            ActiveControl = KeyBox.Box;
        }

        public InputBox KeyBox { get; }
        public AppButton UnlockButton { get; }

        /// <summary>Wrong attempts so far.</summary>
        public int FailedAttempts { get; private set; }

        private void TryUnlock()
        {
            if (_unlock(KeyBox.Box.Text))
            {
                DialogResult = DialogResult.OK;
                Close();
                return;
            }
            FailedAttempts++;
            KeyBox.Box.SelectAll();
            ShowError(_wrongKey);
        }
    }
}
