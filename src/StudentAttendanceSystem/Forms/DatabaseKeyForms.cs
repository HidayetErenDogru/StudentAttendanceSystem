using System;
using System.Drawing;
using System.Windows.Forms;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>
    /// Shows the database recovery key to an administrator. The key can be shown again later
    /// (Audit Log page), so "Remind me later" is allowed; "Continue" needs the confirmation.
    /// </summary>
    public sealed class DatabaseRecoveryKeyForm : AccountForm
    {
        public DatabaseRecoveryKeyForm(string recoveryKey, bool firstTime)
            : base("Database recovery key",
                   (firstTime ? "The database is now encrypted. " : "") +
                   "Its key is stored on this computer. If the computer breaks, Windows is reinstalled or the database " +
                   "is moved to another computer, only this recovery key opens it. Print it or store it in a password " +
                   "manager, away from this computer. Anyone with the recovery key and a copy of the database can read it.")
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
                AccessibleName = "Recovery key"
            };
            AddControl(KeyBox);

            Stored = new CheckBox { Text = "I have stored the recovery key in a safe place", AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
            AddControl(Stored);

            var copy = new AppButton("Copy", ButtonKind.Secondary);
            copy.Click += (s, e) => Clipboard.SetText(recoveryKey);
            ContinueButton = new AppButton("Continue", ButtonKind.Primary) { Enabled = false };
            ContinueButton.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            LaterButton = new AppButton(firstTime ? "Remind me later" : "Close", ButtonKind.Secondary);
            LaterButton.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            Stored.CheckedChanged += (s, e) => ContinueButton.Enabled = Stored.Checked;
            AddButtons(ContinueButton, copy, LaterButton);
            CancelButton = LaterButton;
            ActiveControl = Stored;
        }

        public TextBox KeyBox { get; }
        public CheckBox Stored { get; }
        public AppButton ContinueButton { get; }
        public AppButton LaterButton { get; }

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
        private readonly string _what;

        public UnlockDatabaseForm(string reason, Func<string, bool> unlock, string title = "Unlock the database", string what = "database")
            : base(title, reason + " Enter the recovery key that an administrator stored when the database was encrypted.")
        {
            _unlock = unlock ?? throw new ArgumentNullException(nameof(unlock));
            _what = what;
            KeyBox = AddField("Recovery key", Glyphs.Lock, maxLength: 80);
            UnlockButton = new AppButton("Unlock", ButtonKind.Primary);
            UnlockButton.Click += (s, e) => TryUnlock();
            var exit = new AppButton("Exit", ButtonKind.Secondary);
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
            ShowError($"This recovery key does not open the {_what}. Check each group of five characters.");
        }
    }
}
