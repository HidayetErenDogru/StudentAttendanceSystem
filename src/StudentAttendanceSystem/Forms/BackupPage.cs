using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using StudentAttendanceSystem.Localization;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>A row of the backups grid.</summary>
    public sealed record BackupRow(string Path, string Created, string Kind, string Version, string Students, string Courses, string Attendance, string Size, string File);

    /// <summary>
    /// Backing up and restoring the database, and the recovery key (administrators only).
    /// Restoring replaces all data, so the user is signed out afterwards.
    /// </summary>
    public sealed class BackupPage : Page
    {
        private readonly BackupService _backups;
        private readonly DatabaseSecurityService _security;
        private readonly AppButton _refresh;

        public AppGrid Grid { get; }
        public TextLabel FolderLabel { get; }
        public TextLabel UnusableLabel { get; }
        public AppButton BackupNow { get; }
        public AppButton BackupTo { get; }
        public AppButton RestoreFromFile { get; }
        public AppButton RestoreSelected { get; }
        public AppButton RecoveryKeyButton { get; }

        public IReadOnlyList<BackupRow> Shown => (Grid.DataSource as List<BackupRow>) ?? new List<BackupRow>();

        /// <summary>Raised after a successful restore: the main window signs the user out.</summary>
        public event EventHandler? Restored;

        public BackupPage(BackupService backups, DatabaseSecurityService security, IUserDialogs dialogs)
            : base(PageKey.Backup, L.T("Backup and Restore"),
                   L.T("Copies of the whole database, encrypted like the database. Restoring replaces all data and signs you out."), dialogs)
        {
            _backups = backups ?? throw new ArgumentNullException(nameof(backups));
            _security = security ?? throw new ArgumentNullException(nameof(security));

            BackupNow = new AppButton(L.T("Back up now"), ButtonKind.Primary, Glyphs.Save);
            BackupNow.Click += (s, e) => CreateBackup(null);
            BackupTo = new AppButton(L.T("Back up to…"), ButtonKind.Secondary);
            BackupTo.Click += (s, e) =>
            {
                string? target = ChooseDestination(FindForm() ?? (IWin32Window)this, DefaultName());
                if (target != null) CreateBackup(target);
            };
            RecoveryKeyButton = new AppButton(L.T("Recovery key"), ButtonKind.Secondary, Glyphs.Key);
            RecoveryKeyButton.Click += (s, e) => ShowRecoveryKey();
            _refresh = new AppButton(L.T("Refresh"), ButtonKind.Ghost, Glyphs.Refresh);
            _refresh.Click += (s, e) => OnNavigatedTo(null);
            Actions.Controls.Add(BackupNow);
            Actions.Controls.Add(RecoveryKeyButton);

            FolderLabel = new TextLabel("", TextStyle.Muted) { Margin = new Padding(0, 0, 0, 8), AutoSize = true };
            UnusableLabel = new TextLabel("", TextStyle.Body) { Colour = p => p.Danger, Visible = false, Margin = new Padding(0, 0, 0, 8), AutoSize = true };

            Grid = new AppGrid { EmptyText = L.T("No backups yet. Use \"Back up now\".") };
            Grid.AddText("Created", L.T("Created"), nameof(BackupRow.Created), fit: true);
            Grid.AddText("Kind", L.T("Kind"), nameof(BackupRow.Kind), fit: true);
            Grid.AddText("Version", L.T("Version"), nameof(BackupRow.Version), fit: true, align: DataGridViewContentAlignment.MiddleRight);
            Grid.AddText("Students", L.T("Students"), nameof(BackupRow.Students), fit: true, align: DataGridViewContentAlignment.MiddleRight);
            Grid.AddText("Courses", L.T("Courses"), nameof(BackupRow.Courses), fit: true, align: DataGridViewContentAlignment.MiddleRight);
            Grid.AddText("Attendance", L.T("Attendance"), nameof(BackupRow.Attendance), fit: true, align: DataGridViewContentAlignment.MiddleRight);
            Grid.AddText("Size", L.T("Size"), nameof(BackupRow.Size), fit: true, align: DataGridViewContentAlignment.MiddleRight);
            Grid.AddText("File", L.T("File"), nameof(BackupRow.File), 100, 160);
            Grid.SelectionChanged += (s, e) => RestoreSelected!.Enabled = SelectedRow() != null;
            Grid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) RestoreSelectedBackup(); };

            RestoreSelected = new AppButton(L.T("Restore selected…"), ButtonKind.Danger) { Enabled = false };
            RestoreSelected.Click += (s, e) => RestoreSelectedBackup();
            RestoreFromFile = new AppButton(L.T("Restore from file…"), ButtonKind.Secondary);
            RestoreFromFile.Click += (s, e) =>
            {
                string? file = ChooseBackupFile(FindForm() ?? (IWin32Window)this);
                if (file != null) Restore(file);
            };

            var content = new TableLayoutPanel { ColumnCount = 1, RowCount = 4 };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            // Long paths wrap inside the card instead of widening it.
            content.Resize += (s, e) =>
            {
                var max = new System.Drawing.Size(Math.Max(Scale(200), content.ClientSize.Width - Scale(8)), 0);
                FolderLabel.MaximumSize = max;
                UnusableLabel.MaximumSize = max;
            };
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            content.Controls.Add(FolderLabel, 0, 0);
            content.Controls.Add(Toolbar(RestoreSelected, RestoreFromFile, BackupTo, _refresh), 0, 1);
            content.Controls.Add(UnusableLabel, 0, 2);
            content.Controls.Add(Grid, 0, 3);
            Body.Controls.Add(CardWith(null, content));
        }

        // ---- replaceable in tests ----------------------------------------------------------------

        /// <summary>Asks where to save a backup; null when cancelled.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Func<IWin32Window, string, string?> ChooseDestination { get; set; } = (owner, name) =>
        {
            using var dialog = new SaveFileDialog
            {
                Title = L.T("Save the backup"),
                FileName = name,
                Filter = L.T("Attendance backups (*.backup)|*.backup"),
                DefaultExt = "backup",
                OverwritePrompt = true
            };
            return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
        };

        /// <summary>Asks for a backup file to restore; null when cancelled.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Func<IWin32Window, string?> ChooseBackupFile { get; set; } = owner =>
        {
            using var dialog = new OpenFileDialog
            {
                Title = L.T("Restore a backup"),
                Filter = L.T("Attendance backups (*.backup)|*.backup|All files (*.*)|*.*"),
                CheckFileExists = true
            };
            return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
        };

        /// <summary>The time zone backup times are shown in: the computer's. Replaceable in tests.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public TimeZoneInfo TimeZone { get; set; } = TimeZoneInfo.Local;

        private DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZone);

        /// <summary>
        /// Asks for the recovery key of a backup made with another database's key. The callback
        /// checks a typed key; returns true when one was accepted.
        /// </summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Func<IWin32Window, Func<string, bool>, bool> AskRecoveryKey { get; set; } = (owner, check) =>
        {
            using var form = new UnlockDatabaseForm(
                L.T("This backup was encrypted with the key of another database (another computer or installation)."), check,
                title: L.T("Unlock the backup"), wrongKeyMessage: L.T("This recovery key does not open the backup. Check each group of five characters."));
            return form.ShowDialog(owner) == DialogResult.OK;
        };

        /// <summary>Shows the recovery key; returns true when the administrator confirmed storing it.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Func<IWin32Window, string, bool> PresentRecoveryKey { get; set; } = (owner, key) =>
        {
            using var form = new DatabaseRecoveryKeyForm(key, firstTime: false);
            return form.ShowDialog(owner) == DialogResult.OK;
        };

        // ---- loading -----------------------------------------------------------------------------

        public override void OnNavigatedTo(object? argument)
        {
            BackupListing? listing = null;
            if (!TryRun(L.T("Could not read the backups"), L.T("The backup folder could not be read."), () => listing = _backups.List()) || listing == null)
                return;

            FolderLabel.Text = L.F("Backup folder: {0}", listing.Folder) + "\n" +
                               L.F("An automatic backup is made once a day, at start-up or while the application is open; the newest {0} are kept. Copy backups to another drive regularly: a backup on the same disk does not survive a disk failure.",
                                   BackupService.AutomaticBackupsKept);
            UnusableLabel.Text = listing.Unusable.Count == 0 ? "" :
                L.Plural(listing.Unusable.Count, "{0} file in the folder can not be restored:", "{0} files in the folder can not be restored:") + " " +
                string.Join("; ", listing.Unusable.Select(u => $"{u.FileName} ({Describe(u.Problem)})"));
            UnusableLabel.Visible = listing.Unusable.Count > 0;
            Grid.DataSource = listing.Backups.Select(ToRow).ToList();
            RestoreSelected.Enabled = SelectedRow() != null;
        }

        private BackupRow ToRow(BackupInfo b) => new(
            b.Path,
            Local(b.CreatedUtc).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            b.Kind switch { BackupKind.Automatic => L.T("Automatic"), BackupKind.BeforeRestore => L.T("Before restore"), _ => L.T("Manual") },
            b.SchemaVersion.ToString(CultureInfo.InvariantCulture),
            b.Rows("Students").ToString("N0", CultureInfo.InvariantCulture),
            b.Rows("Courses").ToString("N0", CultureInfo.InvariantCulture),
            b.Rows("Attendance").ToString("N0", CultureInfo.InvariantCulture),
            FormatSize(b.SizeBytes),
            b.FileName);

        private static string FormatSize(long bytes) =>
            bytes >= 1024 * 1024 ? (bytes / 1024d / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " MB"
                                 : Math.Max(1, bytes / 1024).ToString(CultureInfo.InvariantCulture) + " KB";

        private static string Describe(BackupProblem problem) => problem switch
        {
            BackupProblem.NeedsRecoveryKey => L.T("another database's key"),
            BackupProblem.NewerVersion => L.T("newer version"),
            BackupProblem.NotThisApplication => L.T("not a backup of this application"),
            _ => L.T("damaged")
        };

        private BackupRow? SelectedRow() => Grid.CurrentRow?.DataBoundItem as BackupRow;

        private static string DefaultName() =>
            "attendance-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".backup";

        // ---- actions -----------------------------------------------------------------------------

        public void CreateBackup(string? destination)
        {
            BackupInfo? info = null;
            if (!TryRun(L.T("Backup failed"), L.T("No backup was made. The database is unchanged."), () => info = _backups.CreateBackup(destination)) || info == null)
                return;
            OnNavigatedTo(null);
            Notify(MessageKind.Success, L.F("Backup saved: {0}", info.FileName));
        }

        public void RestoreSelectedBackup()
        {
            if (SelectedRow() is BackupRow row) Restore(row.Path);
        }

        /// <summary>Checks the backup, asks for its recovery key if needed, asks for confirmation and restores it.</summary>
        public void Restore(string path)
        {
            var owner = FindForm() ?? (IWin32Window)this;
            string? recoveryKey = null;
            BackupInfo info;
            try
            {
                info = _backups.Inspect(path);
            }
            catch (BackupException ex) when (ex.Problem == BackupProblem.NeedsRecoveryKey)
            {
                BackupInfo? unlocked = null;
                bool accepted = AskRecoveryKey(owner, typed =>
                {
                    try
                    {
                        unlocked = _backups.Inspect(path, typed);
                        recoveryKey = typed;
                        return true;
                    }
                    catch (BackupException wrong) when (wrong.Problem == BackupProblem.WrongRecoveryKey)
                    {
                        return false;
                    }
                });
                if (!accepted || unlocked == null) return;
                info = unlocked;
            }
            catch (BackupException ex)
            {
                Dialogs.Show(MessageKind.Error, L.T("This backup can not be restored"), ex.Message);
                return;
            }

            string details = L.F("Backup of {0:yyyy-MM-dd HH:mm} ({1}): {2} students, {3} courses, {4} attendance records, {5} user accounts.", Local(info.CreatedUtc), info.FileName,
                    info.Rows("Students"), info.Rows("Courses"), info.Rows("Attendance"), info.Rows("Users")) + "\n\n" +
                L.T("All current data is replaced by the backup, including user accounts and the audit log. Changes made after the backup are lost. The current database is backed up first, so this can be undone by restoring that backup.") + "\n\n" +
                L.T("You will be signed out and must sign in with an account of the backup.");
            if (!Dialogs.Confirm(L.T("Restore this backup?"), details, L.T("Restore and sign out"), destructive: true))
                return;

            RestoreReport? report = null;
            try
            {
                using (Busy()) report = _backups.Restore(path, recoveryKey);
            }
            catch (BackupException ex)
            {
                Dialogs.Show(MessageKind.Error, L.T("This backup can not be restored"), ex.Message + "\n\n" + L.T("The database is unchanged."));
                return;
            }
            catch (Exception ex)
            {
                Dialogs.Show(MessageKind.Error, L.T("Restore failed"), L.T("The backup could not be restored. The database is unchanged; if it is not, restore the \"Before restore\" backup.") + "\n\n" + L.F("Details: {0}", ex.Message));
                return;
            }

            Dialogs.Show(MessageKind.Success, L.T("Backup restored"),
                L.F("The database now holds the data of {0}. The previous database was saved as {1}.", report.Restored.FileName, report.SafetyBackup.FileName) + "\n\n" + L.T("Sign in again."));
            Restored?.Invoke(this, EventArgs.Empty);
        }

        public void ShowRecoveryKey()
        {
            string? key = null;
            if (!TryRun(L.T("Could not show the recovery key"), L.T("The database key could not be read."), () => key = _security.RevealRecoveryKey()) || key == null)
                return;
            if (PresentRecoveryKey(FindForm() ?? (IWin32Window)this, key))
                TryRun(L.T("Could not save the confirmation"), L.T("The key file could not be updated."), _security.ConfirmRecoveryKeyStored);
        }
    }
}
