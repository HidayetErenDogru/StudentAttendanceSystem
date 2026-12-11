using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using StudentAttendanceSystem.Localization;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>
    /// Base of the sign-in windows: logo, heading and a column of fields on a card, an inline
    /// error line and a row of buttons. Errors are shown in the window (no message boxes), so
    /// the forms can be tested like the pages.
    /// </summary>
    public abstract class AccountForm : DialogForm
    {
        /// <summary>Width of the fields at 100 % scaling.</summary>
        protected const int FieldWidth = 340;

        private readonly TableLayoutPanel _fields;
        private readonly FlowLayoutPanel _buttons;
        private readonly Card _card;
        private readonly LogoBox _logo;

        /// <summary>Space around the card at 100 % scaling.</summary>
        private const int Gap = 28;

        protected AccountForm(string title, string subtitle)
        {
            Text = $"{title} - {L.T(MainForm.AppTitle)}";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var card = _card = new Card { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0), Location = new Point(Gap, Gap) };
            // The padding is on the table: a panel does not apply its padding to children that are not docked.
            _fields = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Margin = new Padding(0), Padding = new Padding(28, 24, 28, 20) };
            _fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var header = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 18) };
            header.Controls.Add(_logo = new LogoBox { Size = new Size(40, 40), Margin = new Padding(0, 2, 12, 0) }, 0, 0);
            header.SetRowSpan(header.GetControlFromPosition(0, 0)!, 2);
            Heading = new TextLabel(title, TextStyle.Title) { Margin = new Padding(0) };
            header.Controls.Add(Heading, 1, 0);
            header.Controls.Add(new TextLabel(L.T(MainForm.AppTitle), TextStyle.Small) { Margin = new Padding(2, 0, 0, 0) }, 1, 1);
            _fields.Controls.Add(header);

            if (subtitle.Length > 0)
                AddText(subtitle, TextStyle.Muted);

            Error = new TextLabel("", TextStyle.Body)
            {
                Colour = p => p.Danger,
                Visible = false,
                Margin = new Padding(0, 0, 0, 12),
                AccessibleRole = AccessibleRole.Alert
            };

            _buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 8, 0, 0) };

            card.Controls.Add(_fields);
            Controls.Add(card);
        }

        public TextLabel Heading { get; }

        /// <summary>Inline error or hint (red), hidden when empty.</summary>
        public TextLabel Error { get; }

        /// <summary>Fields are added in the order they appear.</summary>
        protected InputBox AddField(string label, string glyph, bool password = false, int maxLength = 128)
        {
            _fields.Controls.Add(new TextLabel(label, TextStyle.Strong) { Margin = new Padding(0, 0, 0, 4) });
            var input = new InputBox("", glyph) { Width = FieldWidth, AccessibleName = label, Margin = new Padding(0, 0, 0, 14) };
            input.Box.MaxLength = maxLength;
            input.Box.AccessibleName = label;
            if (password)
            {
                input.Box.UseSystemPasswordChar = true;
                input.Box.ShortcutsEnabled = false;     // no copying a password out of the box
            }
            _fields.Controls.Add(input);
            return input;
        }

        protected TextLabel AddText(string text, TextStyle style)
        {
            var label = new TextLabel(text, style) { MaximumSize = new Size(FieldWidth, 0), Margin = new Padding(0, 0, 0, 14) };
            _fields.Controls.Add(label);
            return label;
        }

        protected void AddControl(Control control) => _fields.Controls.Add(control);

        /// <summary>Call after the fields: adds the error line and the buttons below them.</summary>
        protected void AddButtons(params AppButton[] buttons)
        {
            _fields.Controls.Add(Error);
            foreach (var b in buttons) _buttons.Controls.Add(b);
            _fields.Controls.Add(_buttons);
        }

        protected void ShowErrors(IEnumerable<string> errors) => ShowError(string.Join("\n", errors));

        protected void ShowError(string message)
        {
            Error.Text = message;
            Error.Visible = message.Length > 0;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            // A window that sizes itself to its content is not scaled by Windows Forms at high DPI
            // (only its fonts are), so sizes, margins and paddings are scaled here, once.
            if (DeviceDpi != 96 && _logo.Width == 40)
            {
                float factor = DeviceDpi / 96f;
                _fields.Scale(new SizeF(factor, factor));
            }
            int gap = LogicalToDeviceUnits(Gap);
            _card.Location = new Point(gap, gap);
            Padding = new Padding(0, 0, gap, gap);

            // Wrapping texts follow the field width in device pixels.
            int width = LogicalToDeviceUnits(FieldWidth);
            foreach (Control c in _fields.Controls)
                if (c is TextLabel label && label.MaximumSize.Width > 0) label.MaximumSize = new Size(width, 0);
            Error.MaximumSize = new Size(width, 0);
        }
    }

    /// <summary>First start: creates the administrator account. There is no default account.</summary>
    public sealed class SetupForm : AccountForm
    {
        private readonly AuthService _auth;
        private readonly Func<bool>? _addDemoData;

        /// <param name="addDemoData">Adds the fictional demo data to the empty database; null offers none.</param>
        public SetupForm(AuthService auth, Func<bool>? addDemoData = null)
            : base(L.T("Welcome"), L.T("Create the administrator account to start. There is no default user name or password."))
        {
            _addDemoData = addDemoData;
            _auth = auth ?? throw new ArgumentNullException(nameof(auth));
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;

            FullName = AddField(L.T("Full name"), Glyphs.User, maxLength: 100);
            UserName = AddField(L.T("User name"), Glyphs.User, maxLength: 32);
            Password = AddField(L.T("Password"), Glyphs.Lock, password: true);
            Confirm = AddField(L.T("Confirm password"), Glyphs.Lock, password: true);
            AddText(L.F("Use at least {0} characters. A passphrase of several unrelated words is easy to remember and hard to guess.", PasswordPolicy.MinimumLength), TextStyle.Small);
            if (addDemoData != null)
            {
                // Ticked, so the application can be tried at once; untick it to start with real data only.
                DemoData = new CheckBox { Text = L.T("Add fictional demo data to try the application (10 students, 4 courses)"), Checked = true, AutoSize = true, Margin = new Padding(0, 4, 0, 8) };
                AddControl(DemoData);
            }

            CreateButton = new AppButton(L.T("Create account"), ButtonKind.Primary);
            CreateButton.Click += (s, e) => Create();
            AddButtons(CreateButton);
            AcceptButton = CreateButton;
            ActiveControl = FullName.Box;
        }

        public InputBox FullName { get; }
        public InputBox UserName { get; }
        public InputBox Password { get; }
        public InputBox Confirm { get; }
        public AppButton CreateButton { get; }

        /// <summary>Whether to add the demo data; null when none is offered.</summary>
        public CheckBox? DemoData { get; }

        /// <summary>True when the demo data was added.</summary>
        public bool DemoDataAdded { get; private set; }

        /// <summary>Says that the demo data could not be added. Tests replace it, so no window opens.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Action<IWin32Window, string> ShowDemoDataError { get; set; } = (owner, details) =>
            MessageBox.Show(owner, L.T("The demo data could not be added. The application works without it.") + "\n\n" + L.F("Details: {0}", details),
                L.T("Demo data"), MessageBoxButtons.OK, MessageBoxIcon.Warning);

        /// <summary>Set after the account was created; the recovery code is shown before closing.</summary>
        public string? CreatedUserName { get; private set; }

        /// <summary>Shows the recovery code. Tests replace it, so no window opens.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Action<IWin32Window, string> ShowRecoveryCode { get; set; } = RecoveryCodeForm.ShowFor;

        public void Create()
        {
            var result = _auth.CreateFirstAdministrator(UserName.Value, FullName.Value, Password.Value, Confirm.Value);
            if (!result.Succeeded)
            {
                ShowErrors(result.Result.Errors);
                return;
            }

            Password.Value = "";
            Confirm.Value = "";
            CreatedUserName = UserName.Value.Trim();
            ShowRecoveryCode(this, result.RecoveryCode!);
            // After the recovery code, so a failure here can never keep it from being shown.
            if (DemoData?.Checked == true)
            {
                try { DemoDataAdded = _addDemoData!(); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { ShowDemoDataError(this, ex.Message); }
            }
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    /// <summary>The sign-in window.</summary>
    public sealed class LoginForm : AccountForm
    {
        private readonly AuthService _auth;

        public LoginForm(AuthService auth, string? userName = null)
            : base(L.T("Sign in"), "")
        {
            _auth = auth ?? throw new ArgumentNullException(nameof(auth));
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;

            UserName = AddField(L.T("User name"), Glyphs.User, maxLength: 32);
            Password = AddField(L.T("Password"), Glyphs.Lock, password: true);

            SignInButton = new AppButton(L.T("Sign in"), ButtonKind.Primary);
            SignInButton.Click += (s, e) => SignIn();
            ForgotButton = new AppButton(L.T("Forgot password?"), ButtonKind.Ghost);
            ForgotButton.Click += (s, e) => Recover();
            AddButtons(SignInButton, ForgotButton);
            AcceptButton = SignInButton;

            Language = new AppComboBox { Width = 160, AccessibleName = L.T("Language"), Margin = new Padding(0, 16, 0, 0) };
            foreach (var language in L.All) Language.Items.Add(new Choice(language, L.NativeName(language)));
            Language.SelectValue(L.Language);
            Language.SelectedIndexChanged += (s, e) =>
            {
                if (Language.Selected is not AppLanguage chosen || chosen == L.Language) return;
                ChosenLanguage = chosen;
                Close();
            };
            AddControl(Language);

            UserName.Value = userName ?? "";
            ActiveControl = UserName.Value.Length > 0 ? Password.Box : UserName.Box;
        }

        public InputBox UserName { get; }
        public InputBox Password { get; }
        public AppButton SignInButton { get; }
        public AppButton ForgotButton { get; }

        /// <summary>The interface language. Choosing another one closes the window so that it opens again in it.</summary>
        public AppComboBox Language { get; }

        /// <summary>The language chosen in <see cref="Language"/> when the window closed for it, otherwise null.</summary>
        public AppLanguage? ChosenLanguage { get; private set; }

        /// <summary>The successful sign-in, or null.</summary>
        public SignInResult? Result { get; private set; }

        /// <summary>Opens the recovery window and returns the new recovery code, or null. Replaceable in tests.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Func<IWin32Window, AuthService, string, (string UserName, string Code)?> RecoverPassword { get; set; } = RecoveryForm.ShowFor;

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Action<IWin32Window, string> ShowRecoveryCode { get; set; } = RecoveryCodeForm.ShowFor;

        public void SignIn()
        {
            var result = _auth.SignIn(UserName.Value, Password.Value);
            Password.Value = "";            // never keep a typed password longer than needed
            if (!result.Succeeded)
            {
                ShowError(result.Error ?? AuthService.InvalidCredentials);
                Password.Box.Focus();
                return;
            }

            Result = result;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void Recover()
        {
            if (RecoverPassword(this, _auth, UserName.Value) is not { } recovered) return;
            ShowRecoveryCode(this, recovered.Code);
            UserName.Value = recovered.UserName;
            ShowError("");
            Password.Box.Focus();
        }
    }

    /// <summary>Changes the signed-in user's password (also the forced change after a reset).</summary>
    public sealed class ChangePasswordForm : AccountForm
    {
        private readonly AuthService _auth;

        public ChangePasswordForm(AuthService auth, bool required = false)
            : base(required ? L.T("New password") : L.T("Change password"),
                   required ? L.T("An administrator reset your password. Choose a new password to continue.") : "")
        {
            _auth = auth ?? throw new ArgumentNullException(nameof(auth));
            if (required)
            {
                StartPosition = FormStartPosition.CenterScreen;
                ShowInTaskbar = true;
            }

            Current = AddField(required ? L.T("Temporary password") : L.T("Current password"), Glyphs.Lock, password: true);
            NewPassword = AddField(L.T("New password"), Glyphs.Lock, password: true);
            Confirm = AddField(L.T("Confirm new password"), Glyphs.Lock, password: true);
            AddText(L.F("Use at least {0} characters.", PasswordPolicy.MinimumLength), TextStyle.Small);

            SaveButton = new AppButton(L.T("Save password"), ButtonKind.Primary);
            SaveButton.Click += (s, e) => Save();
            var cancel = new AppButton(required ? L.T("Sign out") : L.T("Cancel"), ButtonKind.Secondary) { DialogResult = DialogResult.Cancel };
            AddButtons(SaveButton, cancel);
            AcceptButton = SaveButton;
            CancelButton = cancel;
            ActiveControl = Current.Box;
        }

        public InputBox Current { get; }
        public InputBox NewPassword { get; }
        public InputBox Confirm { get; }
        public AppButton SaveButton { get; }

        public void Save()
        {
            var result = _auth.ChangePassword(Current.Value, NewPassword.Value, Confirm.Value);
            if (!result.Succeeded)
            {
                ShowErrors(result.Errors);
                return;
            }
            Current.Value = NewPassword.Value = Confirm.Value = "";
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    /// <summary>Sets a new password with the administrator's recovery code.</summary>
    public sealed class RecoveryForm : AccountForm
    {
        private readonly AuthService _auth;

        public RecoveryForm(AuthService auth, string? userName = null)
            : base(L.T("Reset password"), L.T("Enter the recovery code you saved when the administrator account was created."))
        {
            _auth = auth ?? throw new ArgumentNullException(nameof(auth));

            UserName = AddField(L.T("User name"), Glyphs.User, maxLength: 32);
            Code = AddField(L.T("Recovery code"), Glyphs.Lock, maxLength: 40);
            NewPassword = AddField(L.T("New password"), Glyphs.Lock, password: true);
            Confirm = AddField(L.T("Confirm new password"), Glyphs.Lock, password: true);

            ResetButton = new AppButton(L.T("Reset password"), ButtonKind.Primary);
            ResetButton.Click += (s, e) => Reset();
            var cancel = new AppButton(L.T("Cancel"), ButtonKind.Secondary) { DialogResult = DialogResult.Cancel };
            AddButtons(ResetButton, cancel);
            AcceptButton = ResetButton;
            CancelButton = cancel;

            UserName.Value = userName ?? "";
            ActiveControl = UserName.Value.Length > 0 ? Code.Box : UserName.Box;
        }

        public InputBox UserName { get; }
        public InputBox Code { get; }
        public InputBox NewPassword { get; }
        public InputBox Confirm { get; }
        public AppButton ResetButton { get; }

        /// <summary>The replacement recovery code after a successful reset.</summary>
        public string? NewRecoveryCode { get; private set; }

        public void Reset()
        {
            var result = _auth.ResetPasswordWithRecoveryCode(UserName.Value, Code.Value, NewPassword.Value, Confirm.Value);
            if (!result.Succeeded)
            {
                ShowErrors(result.Result.Errors);
                return;
            }
            Code.Value = NewPassword.Value = Confirm.Value = "";
            NewRecoveryCode = result.RecoveryCode;
            DialogResult = DialogResult.OK;
            Close();
        }

        public static (string UserName, string Code)? ShowFor(IWin32Window owner, AuthService auth, string userName)
        {
            using var form = new RecoveryForm(auth, userName);
            return form.ShowDialog(owner) == DialogResult.OK && form.NewRecoveryCode != null
                ? (form.UserName.Value.Trim(), form.NewRecoveryCode)
                : null;
        }
    }

    /// <summary>Shows a new recovery code once. The window stays open until the user confirms saving it.</summary>
    public sealed class RecoveryCodeForm : AccountForm
    {
        public RecoveryCodeForm(string code)
            : this(code, L.T("Recovery code"), L.T("If you forget your password, this code lets you choose a new one. It is shown only now. Write it down or store it in a password manager, away from this computer."),
                   L.T("I have stored the recovery code in a safe place"), L.T("Recovery code"))
        {
        }

        /// <summary>Shows a one-time secret (a recovery code or a temporary password) that must be stored before closing.</summary>
        public RecoveryCodeForm(string code, string title, string description, string confirmText, string codeName)
            : base(title, description)
        {
            _codeName = codeName;
            CodeBox = new TextBox
            {
                Text = code,
                ReadOnly = true,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 14f),
                TextAlign = HorizontalAlignment.Center,
                Width = FieldWidth,
                Margin = new Padding(0, 0, 0, 12),
                AccessibleName = codeName
            };
            AddControl(CodeBox);
            SecretClipboard.Protect(CodeBox, () => code);

            Stored = new CheckBox { Text = confirmText, AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
            AddControl(Stored);

            CopyButton = new AppButton(L.T("Copy"), ButtonKind.Secondary);
            CopyButton.Click += (s, e) => SecretClipboard.Current.Copy(code);
            ContinueButton = new AppButton(L.T("Continue"), ButtonKind.Primary) { Enabled = false };
            ContinueButton.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            Stored.CheckedChanged += (s, e) => ContinueButton.Enabled = Stored.Checked;
            AddButtons(ContinueButton, CopyButton);
            ActiveControl = Stored;
        }

        private readonly string _codeName;

        public TextBox CodeBox { get; }
        public CheckBox Stored { get; }
        public AppButton ContinueButton { get; }

        /// <summary>Copies the code, kept out of the clipboard history (see <see cref="SecretClipboard"/>).</summary>
        public AppButton CopyButton { get; }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // The code can not be shown again, so the window does not close before it was saved.
            if (!Stored.Checked && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                ShowError(L.F("Confirm that you have stored the {0} before you continue.", _codeName.ToLower(L.Culture)));
            }
            base.OnFormClosing(e);
        }

        public static void ShowFor(IWin32Window owner, string code)
        {
            using var form = new RecoveryCodeForm(code);
            form.ShowDialog(owner);
        }
    }
}
