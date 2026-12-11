using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using StudentAttendanceSystem.Localization;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>
    /// The application window: navigation menu on the left, the current page on the right.
    /// Every page is created once; switching pages asks the current page first, so unsaved
    /// work is never lost silently.
    /// </summary>
    public class MainForm : Form
    {
        public const string AppTitle = "Student Attendance Management System";

        private readonly PreferencesService _preferences;
        private readonly AuthService _auth;
        private readonly Dictionary<PageKey, Page> _pages = new();
        private readonly Dictionary<PageKey, NavButton> _nav = new();
        private readonly List<PageKey> _menuOrder = new();
        private Panel? _menu;
        private Control? _sidebar;
        private Control? _menuHeading;
        private readonly Panel _content;
        private readonly DatabaseSecurityService _security;
        private readonly NotificationService _notifications;
        private readonly System.Windows.Forms.Timer _dispatchTimer;

        /// <summary>How often waiting notifications are sent while the window is open.</summary>
        public static readonly TimeSpan BackgroundDispatchInterval = TimeSpan.FromMinutes(1);

        /// <summary>The last background round (for tests and diagnostics).</summary>
        public DispatchReport? LastBackgroundDispatch { get; private set; }

        /// <summary>Sends what is due in the outbox. Never throws: errors are kept in the report and tried again next round.</summary>
        public void RunBackgroundDispatch() => LastBackgroundDispatch = _notifications.DispatchInBackground();

        private Task? _dispatching;

        /// <summary>
        /// The timer's round: sends what is due on a worker thread, so a slow SMS service never freezes
        /// the window. A round still running is not started again. Messages are claimed in the database
        /// before they are sent, so a round started elsewhere at the same time never sends them twice.
        /// </summary>
        public Task DispatchInBackgroundAsync()
        {
            if (_dispatching is { IsCompleted: false }) return _dispatching;
            return _dispatching = RunDispatchOnWorkerAsync();
        }

        private async Task RunDispatchOnWorkerAsync()
        {
            var report = await Task.Run(_notifications.DispatchInBackground);     // never throws
            if (!IsDisposed) LastBackgroundDispatch = report;                    // back on the window's thread
        }

        // ---- automatic backup while the window is open ---------------------------------------------

        /// <summary>How often the main window checks whether the daily automatic backup is due.</summary>
        public static readonly TimeSpan AutomaticBackupCheckInterval = TimeSpan.FromHours(1);

        private readonly System.Windows.Forms.Timer _backupTimer;

        /// <summary>
        /// Makes the daily automatic backup if it is due (set by the composition root). It also runs at
        /// start-up; checking while the window is open keeps a daily backup for a program that stays
        /// open for days.
        /// </summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Func<AutomaticBackupResult>? AutomaticBackup { get; set; }

        /// <summary>The result of the last check while the window was open.</summary>
        public AutomaticBackupResult? LastAutomaticBackup { get; private set; }

        /// <summary>Runs <see cref="AutomaticBackup"/>. Never throws: a failure is in the result and in the audit log.</summary>
        public void RunAutomaticBackupCheck()
        {
            if (AutomaticBackup != null) LastAutomaticBackup = AutomaticBackup();
        }

        // ---- locking after inactivity ----------------------------------------------------------------

        /// <summary>The session locks after this long without keyboard or mouse input.</summary>
        public static readonly TimeSpan IdleLockAfter = TimeSpan.FromMinutes(15);

        /// <summary>How often inactivity is checked.</summary>
        public static readonly TimeSpan IdleCheckInterval = TimeSpan.FromSeconds(15);

        private readonly System.Windows.Forms.Timer _idleTimer;
        private DateTime _activeSinceUtc = DateTime.UtcNow;
        private bool _forceClose;

        /// <summary>True while the lock window is shown.</summary>
        public bool IsLocked { get; private set; }

        /// <summary>
        /// How long the user has been inactive: the time since the last keyboard or mouse input in
        /// Windows, but never more than the time since this window opened or was last unlocked.
        /// Replaceable in tests.
        /// </summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Func<TimeSpan> IdleTime { get; set; }

        /// <summary>Shows the lock window; true when the user unlocked, false to sign out. Replaceable in tests.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Func<IWin32Window, AuthService, bool> ShowLock { get; set; } = (owner, auth) =>
        {
            using var form = new SessionLockForm(auth, IdleLockAfter);
            return form.ShowDialog(owner) == DialogResult.OK;
        };

        /// <summary>Locks the session if the user has been inactive long enough. True when it locked.</summary>
        public bool CheckIdle()
        {
            if (IsLocked || IsDisposed || !Visible || IdleTime() < IdleLockAfter) return false;
            LockNow();
            return true;
        }

        /// <summary>
        /// Locks the session: the services refuse everything, the pages and the menu are hidden and
        /// the lock window asks for the password. Signing out from there ends the session without
        /// asking about unsaved changes, because whoever is at the computer has not proved who they are.
        /// </summary>
        public void LockNow()
        {
            if (IsLocked || IsDisposed || !_auth.Session.IsSignedIn) return;
            IsLocked = true;
            _auth.LockSession(IdleLockAfter);
            CurrentPage?.Toast.Dismiss();
            _content.Visible = false;
            if (_sidebar != null) _sidebar.Visible = false;

            // On top of a dialog that may be open.
            var owner = Application.OpenForms.Cast<Form>().LastOrDefault(f => f != this && f.Modal && f.Visible) ?? (Form)this;
            if (ShowLock(owner, _auth) && _auth.Session.IsSignedIn && !_auth.Session.IsLocked)
            {
                IsLocked = false;
                _activeSinceUtc = DateTime.UtcNow;
                if (_sidebar != null) _sidebar.Visible = true;
                _content.Visible = true;
                return;
            }
            ForceSignOut();
        }

        private void ForceSignOut()
        {
            _forceClose = true;
            SignedOut = true;
            // Dialogs left open under the lock window are cancelled; the window closes once they are gone.
            foreach (var dialog in Application.OpenForms.Cast<Form>().Where(f => f != this && f.Modal).ToList())
                dialog.DialogResult = DialogResult.Cancel;
            CloseWhenNoDialogs(attemptsLeft: 100);
        }

        private void CloseWhenNoDialogs(int attemptsLeft)
        {
            if (IsDisposed) return;
            bool dialogsOpen = Application.OpenForms.Cast<Form>().Any(f => f != this && f.Modal && f.Visible);
            if (dialogsOpen && attemptsLeft > 0)
                BeginInvoke(new Action(() => CloseWhenNoDialogs(attemptsLeft - 1)));
            else
                Close();
        }

        /// <summary>Time since the last keyboard or mouse input anywhere in Windows.</summary>
        public static TimeSpan SystemIdleTime()
        {
            var info = new NativeMethods.LastInputInfo { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.LastInputInfo>() };
            if (!NativeMethods.GetLastInputInfo(ref info)) return TimeSpan.Zero;
            // Both are milliseconds since start-up in 32 bits; the subtraction is right across the wrap-around.
            return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time));
        }

        private static class NativeMethods
        {
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
            internal struct LastInputInfo
            {
                public uint Size;
                public uint Time;
            }

            [System.Runtime.InteropServices.DllImport("user32.dll")]
            [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
            internal static extern bool GetLastInputInfo(ref LastInputInfo info);
        }

        public MainForm(PageFactory pages, PreferencesService preferences, AuthService auth)
        {
            ArgumentNullException.ThrowIfNull(pages);
            _security = pages.Security;
            _notifications = pages.Notifications;
            _dispatchTimer = new System.Windows.Forms.Timer { Interval = (int)BackgroundDispatchInterval.TotalMilliseconds };
            _dispatchTimer.Tick += (s, e) => _ = DispatchInBackgroundAsync();
            _backupTimer = new System.Windows.Forms.Timer { Interval = (int)AutomaticBackupCheckInterval.TotalMilliseconds };
            _backupTimer.Tick += (s, e) => RunAutomaticBackupCheck();
            _idleTimer = new System.Windows.Forms.Timer { Interval = (int)IdleCheckInterval.TotalMilliseconds };
            _idleTimer.Tick += (s, e) => CheckIdle();
            IdleTime = () =>
            {
                var sinceActive = DateTime.UtcNow - _activeSinceUtc;
                var system = SystemIdleTime();
                return system < sinceActive ? system : sinceActive;
            };
            _preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));
            _auth = auth ?? throw new ArgumentNullException(nameof(auth));
            User = auth.Session.RequireUser();

            SuspendLayout();
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            Text = L.T(AppTitle);
            Icon = Logo.LoadIcon() ?? Icon;
            Font = Theme.Body;
            Size = new Size(1320, 840);
            MinimumSize = new Size(1000, 640);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            _content = new Panel { Dock = DockStyle.Fill };
            foreach (var page in pages.CreateAll())
            {
                page.Visible = false;
                page.NavigationRequested += (s, request) => Navigate(request.Page, request.Argument);
                if (page is BackupPage backup) backup.Restored += (s, e) => SignOut();
                _pages[page.Key] = page;
                _content.Controls.Add(page);
            }

            var sidebar = BuildSidebar();
            Controls.Add(_content);
            Controls.Add(sidebar);
            ResumeLayout(true);

            Theme.Changed += Theme_Changed;
            Theme.Apply(this);
        }

        public Page? CurrentPage { get; private set; }
        public IReadOnlyDictionary<PageKey, Page> Pages => _pages;
        public IReadOnlyDictionary<PageKey, NavButton> NavButtons => _nav;
        public NavButton ThemeButton { get; private set; } = null!;

        /// <summary>Opens the list of interface languages.</summary>
        public NavButton LanguageButton { get; private set; } = null!;

        /// <summary>
        /// Set when the window closed to be built again in this language (see <see cref="ChangeLanguage"/>).
        /// The user stays signed in.
        /// </summary>
        public AppLanguage? RequestedLanguage { get; private set; }

        /// <summary>The signed-in user this window was opened for.</summary>
        public Models.UserSession User { get; }

        public NavButton ChangePasswordButton { get; private set; } = null!;
        public NavButton SignOutButton { get; private set; } = null!;

        /// <summary>True when the window closed because the user signed out (the sign-in window comes back).</summary>
        public bool SignedOut { get; private set; }

        /// <summary>Opens the change-password window; returns true when the password was changed. Replaceable in tests.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Func<IWin32Window, AuthService, bool> ChangePassword { get; set; } = (owner, auth) =>
        {
            using var form = new ChangePasswordForm(auth);
            return form.ShowDialog(owner) == DialogResult.OK;
        };

        /// <summary>
        /// Set by the application (not by tests): after the window opens, an administrator who has not yet
        /// confirmed storing the database recovery key is shown it.
        /// </summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool AskToStoreRecoveryKey { get; set; }

        /// <summary>Shows the recovery key the first time; replaceable in tests. True when the administrator confirmed storing it.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Func<IWin32Window, string, bool> PresentRecoveryKey { get; set; } = (owner, key) =>
        {
            using var form = new DatabaseRecoveryKeyForm(key, firstTime: true);
            return form.ShowDialog(owner) == DialogResult.OK;
        };

        /// <summary>Asks an administrator to store the recovery key until one confirms it. Instructors are never asked.</summary>
        public void PromptForRecoveryKey()
        {
            if (IsDisposed || !_security.RecoveryKeyNeedsConfirmation()) return;
            if (PresentRecoveryKey(this, _security.RevealRecoveryKey()))
            {
                _security.ConfirmRecoveryKeyStored();
                CurrentPage?.Toast.Show(MessageKind.Success, L.T("Thank you. The recovery key is confirmed as stored."));
            }
        }

        public T Page<T>() where T : Page => _pages.Values.OfType<T>().Single();

        private Control BuildSidebar()
        {
            var sidebar = new SidebarPanel { Dock = DockStyle.Left, Width = 228, Padding = new Padding(0, 20, 0, 16) };

            var items = new (PageKey Key, string Text, string Glyph)[]
            {
                (PageKey.Dashboard, L.T("Dashboard"), Glyphs.Dashboard),
                (PageKey.Students, L.T("Students"), Glyphs.Students),
                (PageKey.Courses, L.T("Courses"), Glyphs.Courses),
                (PageKey.Enrollments, L.T("Enrollments"), Glyphs.Enrollments),
                (PageKey.Attendance, L.T("Take Attendance"), Glyphs.Attendance),
                (PageKey.History, L.T("Attendance History"), Glyphs.History),
                (PageKey.Reports, L.T("Reports"), Glyphs.Reports),
                (PageKey.Users, L.T("Users"), Glyphs.Users),
                (PageKey.Notifications, L.T("Notifications"), Glyphs.Notifications),
                (PageKey.AuditLog, L.T("Audit Log"), Glyphs.AuditLog),
                (PageKey.Backup, L.T("Backup"), Glyphs.Backup),
            }.Where(item => _pages.ContainsKey(item.Key)).ToArray();

            _menuOrder.AddRange(items.Select(item => item.Key));
            var menu = new Panel { Dock = DockStyle.Top, Height = items.Length * 44 + 8, Padding = new Padding(8, 0, 8, 0) };
            _menu = menu;
            _sidebar = sidebar;
            sidebar.Resize += (s, e) => FitMenu();
            for (int i = items.Length - 1; i >= 0; i--)     // Dock.Top stacks the last added on top
            {
                var (key, text, glyph) = items[i];
                var button = new NavButton(text, glyph) { Height = 44, Shortcut = i < 9 ? $"Ctrl+{i + 1}" : i == 9 ? "Ctrl+0" : "" };
                button.Click += (s, e) => Navigate(key);
                _nav[key] = button;
                menu.Controls.Add(button);
            }

            var section = new TextLabel(L.T("MENU"), TextStyle.Small) { Dock = DockStyle.Top, AutoSize = false, Height = 28, Padding = new Padding(24, 6, 0, 0), Font = Theme.SmallBold };
            _menuHeading = section;

            var brand = new Panel { Dock = DockStyle.Top, Height = 76, Padding = new Padding(24, 4, 16, 12) };
            var brandTitle = new TextLabel(L.T("Attendance"), TextStyle.Heading) { Dock = DockStyle.Top, AutoSize = false, Height = 28, Padding = new Padding(40, 0, 0, 0) };
            var brandSub = new TextLabel(L.T("Management System"), TextStyle.Small) { Dock = DockStyle.Top, AutoSize = false, Height = 22, Padding = new Padding(40, 0, 0, 0) };
            var logo = new LogoBox { Location = new Point(22, 10), Size = new Size(30, 30) };
            brand.Controls.Add(brandSub);
            brand.Controls.Add(brandTitle);
            brand.Controls.Add(logo);
            logo.BringToFront();

            ThemeButton = new NavButton("", Glyphs.Moon) { Dock = DockStyle.Bottom, Height = 44 };
            ThemeButton.Click += (s, e) => ToggleTheme();
            var themeHost = new Panel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(8, 0, 8, 0) };
            themeHost.Controls.Add(ThemeButton);

            LanguageButton = new NavButton(L.NativeName(L.Language), Glyphs.Globe) { Dock = DockStyle.Bottom, Height = 44 };
            LanguageButton.AccessibleName = L.T("Language") + ": " + L.NativeName(L.Language);
            LanguageButton.Click += (s, e) => ShowLanguageMenu();
            _tips.SetToolTip(LanguageButton, L.T("Language"));
            var languageHost = new Panel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(8, 0, 8, 0) };
            languageHost.Controls.Add(LanguageButton);

            sidebar.Controls.Add(menu);
            sidebar.Controls.Add(section);
            sidebar.Controls.Add(brand);
            sidebar.Controls.Add(BuildAccountPanel());
            sidebar.Controls.Add(themeHost);
            sidebar.Controls.Add(languageHost);
            UpdateThemeButton();
            return sidebar;
        }

        /// <summary>
        /// Who is signed in (name and role) with two icon buttons, change password and sign out,
        /// in two short rows above the theme switch, so the menu still fits at the minimum window size.
        /// </summary>
        private Control BuildAccountPanel()
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 68, ColumnCount = 3, RowCount = 2, Padding = new Padding(8, 4, 8, 4) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40));
            row.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            string role = L.T(User.IsAdmin ? "Administrator" : "Instructor");
            var name = new TextLabel(User.DisplayName, TextStyle.Strong) { Dock = DockStyle.Fill, AutoSize = false, AutoEllipsis = true, Margin = new Padding(16, 0, 4, 0), TextAlign = ContentAlignment.BottomLeft };
            var detail = new TextLabel(role, TextStyle.Small) { Dock = DockStyle.Fill, AutoSize = false, AutoEllipsis = true, Margin = new Padding(16, 0, 4, 0), TextAlign = ContentAlignment.MiddleLeft };
            UserLabel = name;
            RoleLabel = detail;

            ChangePasswordButton = new NavButton(L.T("Change password"), Glyphs.Lock) { IconOnly = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
            ChangePasswordButton.Click += (s, e) => OpenChangePassword();
            SignOutButton = new NavButton(L.T("Sign out"), Glyphs.SignOut) { IconOnly = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
            SignOutButton.Click += (s, e) => SignOut();

            _tips.SetToolTip(name, $"{User.DisplayName} ({User.UserName}) · {role}");
            _tips.SetToolTip(ChangePasswordButton, L.T("Change password"));
            _tips.SetToolTip(SignOutButton, L.T("Sign out"));

            row.Controls.Add(name, 0, 0);
            row.SetColumnSpan(name, 3);
            row.Controls.Add(detail, 0, 1);
            row.Controls.Add(ChangePasswordButton, 1, 1);
            row.Controls.Add(SignOutButton, 2, 1);
            _tips.SetToolTip(detail, $"{User.DisplayName} ({User.UserName}) · {role}");
            return row;
        }

        private readonly ThemedToolTip _tips = new();

        public TextLabel RoleLabel { get; private set; } = null!;

        public TextLabel UserLabel { get; private set; } = null!;

        private void OpenChangePassword()
        {
            if (ChangePassword(this, _auth))
                CurrentPage?.Toast.Show(MessageKind.Success, L.T("Your password was changed."));
        }

        /// <summary>Closes the window and returns to the sign-in window (unless the current page keeps unsaved work).</summary>
        public void SignOut()
        {
            SignedOut = true;
            Close();
            if (!IsDisposed && Visible) SignedOut = false;     // the page asked to stay
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            // Never open larger than the screen (for example a laptop at 150% scaling).
            var area = Screen.FromControl(this).WorkingArea;
            if (StartPosition == FormStartPosition.CenterScreen && (Width > area.Width || Height > area.Height))
            {
                Size = new Size(Math.Max(MinimumSize.Width, Math.Min(Width, area.Width * 95 / 100)),
                                Math.Max(MinimumSize.Height, Math.Min(Height, area.Height * 95 / 100)));
                CenterToScreen();
            }
            if (CurrentPage == null && _pages.Count > 0) Navigate(_pages.Keys.Min());
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            FitMenu();
            if (AskToStoreRecoveryKey) BeginInvoke(new Action(PromptForRecoveryKey));
            _dispatchTimer.Start();
            _activeSinceUtc = DateTime.UtcNow;
            _idleTimer.Start();
            _backupTimer.Start();
        }

        /// <summary>
        /// Menu items are 44 (logical) pixels high, or down to 32 when the window is too low for
        /// all of them: the account panel with sign-out at the bottom must never be covered.
        /// </summary>
        /// <summary>Smallest menu item height (logical pixels) before the account panel would be covered.</summary>
        public const int MinMenuItemHeight = 28;

        private void FitMenu()
        {
            if (_menu == null || _sidebar == null || _nav.Count == 0 || !IsHandleCreated) return;
            int Free() => _sidebar.ClientSize.Height - _sidebar.Padding.Vertical - LogicalToDeviceUnits(8)
                - _sidebar.Controls.Cast<Control>().Where(c => c != _menu && c.Visible).Sum(c => c.Height);
            // Short windows: the "MENU" heading goes first, then items shrink to 28 px (comfortable is 32 to 44).
            if (_menuHeading != null)
                _menuHeading.Visible = (Free() + (_menuHeading.Visible ? 0 : _menuHeading.Height)) / _nav.Count >= LogicalToDeviceUnits(32);
            int item = Math.Clamp(Free() / _nav.Count, LogicalToDeviceUnits(MinMenuItemHeight), LogicalToDeviceUnits(44));
            foreach (var button in _nav.Values) button.Height = item;
            _menu.Height = item * _nav.Count + LogicalToDeviceUnits(8);
        }

        /// <summary>Height of a menu item now (for tests).</summary>
        public int MenuItemHeight => _nav.Values.FirstOrDefault()?.Height ?? 0;

        /// <summary>True if the account panel (name, password, sign-out) is fully below the menu.</summary>
        public bool AccountPanelVisible =>
            _menu != null && SignOutButton.Parent is Control account && account.Top >= _menu.Bottom;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyTitleBar(this);
        }

        /// <summary>Shows a page if the current page agrees to be left. Returns false when the user stays.</summary>
        public bool Navigate(PageKey key, object? argument = null)
        {
            // Pages the user may not open are not created, so they can not be reached by a link either.
            if (!_pages.TryGetValue(key, out var target)) return false;
            if (CurrentPage != null && CurrentPage != target && !CurrentPage.CanLeave())
                return false;

            if (CurrentPage != target)
            {
                CurrentPage?.Toast.Dismiss();
                target.Visible = true;
                target.BringToFront();
                if (CurrentPage != null) CurrentPage.Visible = false;
                CurrentPage = target;
                foreach (var (k, b) in _nav) b.Selected = k == key;
                Text = $"{target.Title} - {L.T(AppTitle)}";
            }
            target.OnNavigatedTo(argument);
            return true;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData) =>
            HandleShortcut(keyData) || base.ProcessCmdKey(ref msg, keyData);

        /// <summary>Ctrl+1 to Ctrl+9, and Ctrl+0 for the tenth, open the menu items in menu order (only the items of the user's role).</summary>
        public bool HandleShortcut(Keys keyData)
        {
            if ((keyData & Keys.Modifiers) != Keys.Control) return false;
            var code = keyData & Keys.KeyCode;
            int index = code == Keys.D0 ? 9 : code - Keys.D1;
            var keys = _menuOrder;
            if (index < 0 || index >= keys.Count) return false;
            Navigate(keys[index]);
            return true;
        }

        public void ToggleTheme()
        {
            var next = Theme.Current.Mode == ThemeMode.Dark ? ThemeMode.Light : ThemeMode.Dark;
            Theme.Set(next);
            if (!_preferences.TrySaveTheme(next))
                CurrentPage?.Toast.Show(MessageKind.Warning, L.T("The theme was changed, but it could not be saved for the next start."));
        }

        private void Theme_Changed(object? sender, EventArgs e)
        {
            UpdateThemeButton();
            Theme.Apply(this);
        }

        private void UpdateThemeButton()
        {
            bool dark = Theme.Current.Mode == ThemeMode.Dark;
            ThemeButton.Text = dark ? L.T("Light mode") : L.T("Dark mode");
            ThemeButton.Glyph = dark ? Glyphs.Sun : Glyphs.Moon;
            ThemeButton.AccessibleName = ThemeButton.Text;
            ThemeButton.Invalidate();
        }

        private void ShowLanguageMenu()
        {
            var menu = new ContextMenuStrip { Font = Theme.Body };
            foreach (var language in L.All)
            {
                var item = new ToolStripMenuItem(L.NativeName(language)) { Checked = language == L.Language };
                item.Click += (s, e) => BeginInvoke(new Action(() => ChangeLanguage(language)));
                menu.Items.Add(item);
            }
            menu.Closed += (s, e) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(LanguageButton, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
        }

        /// <summary>
        /// Closes the window so that it is built again in <paramref name="language"/>; the user stays signed in
        /// and the same page opens. Nothing happens when the current page keeps unsaved work.
        /// </summary>
        public void ChangeLanguage(AppLanguage language)
        {
            if (language == L.Language) return;
            RequestedLanguage = language;
            Close();
            if (!IsDisposed && Visible) RequestedLanguage = null;     // the page asked to stay
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // After a lock, nobody is asked about unsaved changes (see LockNow).
            if (!_forceClose && CurrentPage != null && !CurrentPage.CanLeave())
                e.Cancel = true;
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Theme.Changed -= Theme_Changed;
                _tips.Dispose();
                _dispatchTimer.Dispose();
                _idleTimer.Dispose();
                _backupTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        /// <summary>Background of the menu, with a line on its right edge.</summary>
        private sealed class SidebarPanel : Panel, IThemed
        {
            public SidebarPanel()
            {
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }

            public void ApplyTheme(Palette palette)
            {
                BackColor = palette.Sidebar;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                using var pen = new Pen(Theme.Current.Border);
                e.Graphics.DrawLine(pen, Width - 1, 0, Width - 1, Height);
            }
        }
    }
}
