using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Forms;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>Backing up and restoring the database. Each test has its own database and backup folder.</summary>
public class BackupTests : IDisposable
{
    private readonly TestDatabase _db = new(seedDemoData: true);
    private readonly List<string> _otherFiles = new();
    private readonly FakeDialogs _dialogs = new();

    public BackupTests() => TestAccess.DatabaseAdmin();     // the administrator exists before any snapshot

    public void Dispose()
    {
        Database.UseKeyProtector(null);
        foreach (var file in _otherFiles) TestSql.DeleteDatabaseFiles(file);
        _db.Dispose();
    }

    private static BackupService Admin(TimeProvider? clock = null) => new(new BackupRepository(), TestAccess.DatabaseAdmin(), clock);

    private static List<AuditEntry> Entries(AuditAction action) =>
        new AuditLogRepository().ReadAll().Where(e => e.Action == action).ToList();

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    /// <summary>Every table except the audit log (a refused or failed attempt is itself recorded there).</summary>
    private static string Data()
    {
        using var conn = Database.GetConnection();
        conn.Open();
        var parts = new List<string>();
        foreach (var table in new[] { "Students", "Courses", "Attendance", "Enrollments", "Users", "Notifications" })
            parts.Add(table + "=" + new SqliteCommand($"SELECT COUNT(*) FROM {table};", conn).ExecuteScalar());
        using var names = new SqliteCommand("SELECT group_concat(FullName, ',') FROM (SELECT FullName FROM Students ORDER BY StudentID);", conn);
        parts.Add(names.ExecuteScalar() as string ?? "");
        return string.Join("|", parts);
    }

    private static bool ContainsText(string path, string text) =>
        File.ReadAllBytes(path).AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0;

    private string NewPath(string prefix)
    {
        string path = Path.Combine(TestDatabase.TempFolder, $"{prefix}-{Guid.NewGuid():N}.db");
        _otherFiles.Add(path);
        return path;
    }

    private void AddStudent(string number, string name) =>
        _db.Execute($"INSERT INTO Students (StudentNumber, FullName) VALUES ('{number}', '{name}');");

    // ---- creating --------------------------------------------------------------------------------

    [Fact]
    public void Back_up_now_writes_an_encrypted_checked_copy_to_the_backup_folder_and_audits_it()
    {
        var info = Admin().CreateBackup();

        Assert.Equal(Database.GetBackupFolder(), Path.GetDirectoryName(info.Path));
        Assert.EndsWith(".backup", info.Path);
        Assert.Equal(BackupKind.Manual, info.Kind);
        Assert.True(info.Encrypted);
        Assert.Equal(Migrations.All.Count, info.SchemaVersion);
        Assert.Equal(10, info.Rows("Students"));
        Assert.Equal(_db.Scalar("SELECT COUNT(*) FROM Attendance;"), info.Rows("Attendance"));

        Assert.Equal(DatabaseFileState.Encrypted, DatabaseEncryption.Probe(info.Path));
        Assert.False(ContainsText(info.Path, "Software Engineering"));
        Assert.Empty(Directory.GetFiles(Database.GetBackupFolder(), "*.writing"));

        var entry = Assert.Single(Entries(AuditAction.BackupCreated));
        Assert.Equal(AuditOutcome.Success, entry.Outcome);
        Assert.Contains(info.FileName, entry.Details);
    }

    [Fact]
    public void Back_up_to_a_chosen_file_replaces_an_older_file_of_that_name()
    {
        string target = Path.Combine(Path.GetDirectoryName(_db.Path)!, $"chosen-{Guid.NewGuid():N}.backup");
        _otherFiles.Add(target);
        File.WriteAllText(target, "old content");

        var info = Admin().CreateBackup(target);

        Assert.Equal(Path.GetFullPath(target), info.Path);
        Assert.Equal(info.RowCounts, Admin().Inspect(target).RowCounts);
        Assert.Throws<InvalidOperationException>(() => Admin().CreateBackup(_db.Path));      // never over the database
    }

    /// <summary>
    /// Regression (audit D5): only the database itself was refused as a destination, so "back up to
    /// a file" could replace the key file (the database could then only be opened with the recovery
    /// key), the preferences or any document. Only names ending in .backup are accepted now.
    /// </summary>
    [Theory]
    [InlineData("key")]
    [InlineData("preferences.json")]
    [InlineData("report.xlsx")]
    public void A_backup_never_replaces_a_file_that_is_not_a_backup(string target)
    {
        string folder = Path.Combine(TestDatabase.TempFolder, $"targets-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            string path = target == "key" ? Database.KeyFilePath(_db.Path) : Path.Combine(folder, target);
            if (target != "key") File.WriteAllText(path, "someone's file");
            string before = Hash(path);

            var error = Assert.Throws<InvalidOperationException>(() => Admin().CreateBackup(path));

            Assert.Contains("must end in .backup", error.Message);
            Assert.Equal(before, Hash(path));
            Assert.False(File.Exists(path + ".writing"));
            Assert.Equal("Failed: InvalidOperationException", Assert.Single(Entries(AuditAction.BackupCreated)).Details);
            Assert.Equal(10, new StudentRepository().GetAll().Count);       // the database still opens with its key
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void A_failed_backup_is_audited_and_reported()
    {
        string folderInTheWay = Path.Combine(Path.GetDirectoryName(_db.Path)!, $"blocked-{Guid.NewGuid():N}.backup");
        _otherFiles.Add(folderInTheWay);
        Directory.CreateDirectory(folderInTheWay);
        try
        {
            Assert.ThrowsAny<Exception>(() => Admin().CreateBackup(folderInTheWay));
            Assert.Equal(AuditOutcome.Failure, Assert.Single(Entries(AuditAction.BackupCreated)).Outcome);
        }
        finally { Directory.Delete(folderInTheWay, recursive: true); }
    }

    // ---- failures in the audit log (regression, audit D11) -------------------------------------------

    private const string PrivateFolder = @"C:\Users\some.person\Documents\Backups";

    /// <summary>
    /// The audit log kept the error message of a failed backup or restore. Such a message can hold a
    /// full path with the Windows user name, or text in the interface language; only the kind of
    /// error is kept now.
    /// </summary>
    [Fact]
    public void Failed_backups_and_restores_record_the_kind_of_error_but_not_its_message()
    {
        var denied = new UnauthorizedAccessException($"Access to the path '{PrivateFolder}' is denied.");
        var service = new BackupService(new FailingBackups(denied), TestAccess.DatabaseAdmin());
        Assert.Throws<UnauthorizedAccessException>(() => service.CreateBackup(Path.Combine(PrivateFolder, "copy.backup")));
        BackupService.RunAutomaticBackup(new FailingBackups(new IOException($"Could not find a part of the path '{PrivateFolder}'.")), TestAccess.DatabaseAdmin().Audit);

        string junk = NewPath("junk");
        File.WriteAllText(junk, "not a database");
        Localization.L.Use(Localization.AppLanguage.Turkish);
        try { Assert.Throws<BackupException>(() => Admin().Restore(junk)); }
        finally { Localization.L.Use(Localization.AppLanguage.English); }

        var created = Entries(AuditAction.BackupCreated).Select(e => e.Details).ToList();
        Assert.Equal(["Failed: UnauthorizedAccessException", "Automatic backup failed: IOException"], created);
        var restore = Assert.Single(Entries(AuditAction.BackupRestored));
        Assert.Equal($"{Path.GetFileName(junk)}: BackupException (Damaged)", restore.Details);
        Assert.DoesNotContain(new AuditLogRepository().ReadAll(), e => (e.Details ?? "").Contains("some.person", StringComparison.Ordinal));
    }

    // ---- restoring -------------------------------------------------------------------------------

    [Fact]
    public void Restore_brings_back_the_backup_and_saves_the_current_database_first()
    {
        var backup = Admin().CreateBackup();
        AddStudent("9101", "Added After Backup");
        Assert.Equal(11, _db.Scalar("SELECT COUNT(*) FROM Students;"));
        string keyFile = File.ReadAllText(Database.KeyFilePath(_db.Path));

        var report = Admin().Restore(backup.Path);

        Assert.Equal(10, _db.Scalar("SELECT COUNT(*) FROM Students;"));
        Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM Students WHERE FullName = 'Added After Backup';"));
        Assert.Equal(keyFile, File.ReadAllText(Database.KeyFilePath(_db.Path)));      // same key, same key file
        Assert.Equal(DatabaseFileState.Encrypted, DatabaseEncryption.Probe(_db.Path));
        Assert.Equal("ok", _db.ScalarText("PRAGMA integrity_check;"));
        Assert.False(File.Exists(_db.Path + ".restoring"));

        // The database as it was before the restore is kept and can itself be restored.
        Assert.Equal(BackupKind.BeforeRestore, report.SafetyBackup.Kind);
        Assert.Equal(11, report.SafetyBackup.Rows("Students"));
        Admin().Restore(report.SafetyBackup.Path);
        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM Students WHERE FullName = 'Added After Backup';"));
    }

    [Fact]
    public void The_restore_is_recorded_in_the_restored_audit_log_which_stays_intact()
    {
        var backup = Admin().CreateBackup();
        var report = Admin().Restore(backup.Path);

        var restored = Assert.Single(Entries(AuditAction.BackupRestored));
        Assert.Equal(AuditOutcome.Success, restored.Outcome);
        Assert.Contains(backup.FileName, restored.Details);
        Assert.Contains(report.SafetyBackup.FileName, restored.Details);
        Assert.True(new AuditLogService(new AuditLogRepository(), TestAccess.DatabaseAdmin()).VerifyIntegrity().IsIntact);
    }

    [Fact]
    public void A_backup_of_another_installation_needs_its_recovery_key_and_is_re_encrypted_with_this_key()
    {
        // Another installation: its own database, key and backup.
        string other = NewPath("other");
        Database.UseDatabasePath(other);
        Database.InitializeDatabase(seedDemoData: false);
        new SqliteCommand("INSERT INTO Students (StudentNumber, FullName) VALUES ('8001', 'Other Install');", Open()).ExecuteNonQuery();
        string otherRecovery = Database.GetRecoveryKey();
        var otherBackup = DatabaseBackup.Create(BackupKind.Manual, DateTime.UtcNow);

        Database.UseDatabasePath(_db.Path);
        string myRecovery = Database.GetRecoveryKey();
        string before = Data();

        var needs = Assert.Throws<BackupException>(() => Admin().Inspect(otherBackup.Path));
        Assert.Equal(BackupProblem.NeedsRecoveryKey, needs.Problem);
        Assert.Equal(BackupProblem.WrongRecoveryKey, Assert.Throws<BackupException>(() => Admin().Inspect(otherBackup.Path, myRecovery)).Problem);
        Assert.Equal(BackupProblem.WrongRecoveryKey, Assert.Throws<BackupException>(() => Admin().Inspect(otherBackup.Path, "12345")).Problem);
        Assert.Equal(BackupProblem.NeedsRecoveryKey, Assert.Throws<BackupException>(() => Admin().Restore(otherBackup.Path)).Problem);
        Assert.Equal(before, Data());

        Admin().Restore(otherBackup.Path, otherRecovery);

        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM Students WHERE FullName = 'Other Install';"));
        Assert.Equal(myRecovery, Database.GetRecoveryKey());          // this database keeps its own key
        Assert.True(DatabaseEncryption.KeyOpens(_db.Path, DatabaseKey.TryParseRecoveryKey(myRecovery)!));
        Assert.False(DatabaseEncryption.KeyOpens(_db.Path, DatabaseKey.TryParseRecoveryKey(otherRecovery)!));

        static SqliteConnection Open() { var c = Database.GetConnection(); c.Open(); return c; }
    }

    [Fact]
    public void An_unencrypted_copy_from_an_earlier_version_is_restored_encrypted_and_upgraded()
    {
        string old = NewPath("old-copy");
        using (var conn = new SqliteConnection(DatabaseEncryption.ConnectionString(old, null, foreignKeys: false)))
        {
            conn.Open();
            new SqliteCommand(LegacyDatabase.Schema + "INSERT INTO Students (StudentNumber, FullName) VALUES ('7101', 'Old Copy Person');", conn).ExecuteNonQuery();
        }
        string oldHash = Hash(old);

        var info = Admin().Inspect(old);
        Assert.False(info.Encrypted);
        Assert.Equal(0, info.SchemaVersion);

        var report = Admin().Restore(old);

        Assert.Equal(0, report.FromVersion);
        Assert.Equal(Migrations.All.Count, report.ToVersion);
        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM Students WHERE FullName = 'Old Copy Person';"));
        Assert.Equal(DatabaseFileState.Encrypted, DatabaseEncryption.Probe(_db.Path));
        Assert.False(ContainsText(_db.Path, "Old Copy Person"));
        Assert.Equal(oldHash, Hash(old));                               // the chosen file is not changed
        Assert.False(File.Exists(_db.Path + ".restoring-plain"));
    }

    [Theory]
    [InlineData("garbage", BackupProblem.NeedsRecoveryKey)]   // random bytes look like another key's encryption
    [InlineData("text", BackupProblem.Damaged)]
    [InlineData("foreign", BackupProblem.NotThisApplication)]
    [InlineData("newer", BackupProblem.NewerVersion)]
    [InlineData("missing", BackupProblem.NotFound)]
    [InlineData("empty", BackupProblem.Damaged)]
    public void Unusable_files_are_refused_and_nothing_changes(string kind, BackupProblem expected)
    {
        string file = NewPath("bad-" + kind);
        switch (kind)
        {
            case "garbage": File.WriteAllBytes(file, RandomNumberGenerator.GetBytes(8192)); break;
            case "text": File.WriteAllText(file, "This is a text file, not a backup."); break;
            case "empty": File.WriteAllBytes(file, []); break;
            case "foreign":
                using (var c = new SqliteConnection(DatabaseEncryption.ConnectionString(file, null))) { c.Open(); new SqliteCommand("CREATE TABLE Invoices (x);", c).ExecuteNonQuery(); }
                break;
            case "newer":
                var made = Admin().CreateBackup(Path.ChangeExtension(file, ".newer.backup"));
                using (var c = new SqliteConnection(Database.ConnectionStringFor(made.Path))) { c.Open(); new SqliteCommand($"PRAGMA user_version = {Migrations.All.Count + 1};", c).ExecuteNonQuery(); }
                File.Move(made.Path, file, overwrite: true);
                break;
        }
        string before = Data();
        int backupsBefore = Directory.GetFiles(DatabaseBackup.Folder()).Length;

        Assert.Equal(expected, Assert.Throws<BackupException>(() => Admin().Restore(file)).Problem);

        Assert.Equal(before, Data());
        Assert.Equal(backupsBefore, Directory.GetFiles(DatabaseBackup.Folder()).Length);   // no safety backup for a refused file
        Assert.Equal(AuditOutcome.Failure, Assert.Single(Entries(AuditAction.BackupRestored)).Outcome);
    }

    [Fact]
    public void Tampered_backup_is_detected_as_damaged()
    {
        var info = Admin().CreateBackup();
        var bytes = File.ReadAllBytes(info.Path);
        bytes[bytes.Length / 2] ^= 0x10;
        File.WriteAllBytes(info.Path, bytes);

        var problem = Assert.Throws<BackupException>(() => Admin().Inspect(info.Path)).Problem;
        Assert.True(problem is BackupProblem.Damaged or BackupProblem.NeedsRecoveryKey, problem.ToString());
    }

    [Fact]
    public void A_failure_while_restoring_leaves_the_database_unchanged()
    {
        var backup = Admin().CreateBackup();
        AddStudent("9102", "Must Survive");
        string before = Data();
        Directory.CreateDirectory(_db.Path + ".restoring");            // the working copy can not be written
        try
        {
            Assert.ThrowsAny<Exception>(() => Admin().Restore(backup.Path));
        }
        finally { Directory.Delete(_db.Path + ".restoring"); }

        Assert.Equal(before, Data());
        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM Students WHERE FullName = 'Must Survive';"));
        Assert.Equal(AuditOutcome.Failure, Assert.Single(Entries(AuditAction.BackupRestored)).Outcome);
    }

    // ---- listing and automatic backups ----------------------------------------------------------

    [Fact]
    public void The_list_shows_backups_newest_first_and_names_files_that_can_not_be_restored()
    {
        var clock = new ManualClock();
        var first = Admin(clock).CreateBackup();
        clock.Advance(TimeSpan.FromHours(2));
        var second = Admin(clock).CreateBackup();
        File.WriteAllText(Path.Combine(Database.GetBackupFolder(), "junk.backup"), "not a database");

        var listing = Admin().List();

        Assert.Equal(new[] { second.Path, first.Path }, listing.Backups.Select(b => b.Path));
        Assert.Equal(clock.Now.UtcDateTime, listing.Backups[0].CreatedUtc, TimeSpan.FromSeconds(1));
        var junk = Assert.Single(listing.Unusable);
        Assert.Equal("junk.backup", junk.FileName);
        Assert.Equal(BackupProblem.Damaged, junk.Problem);
    }

    [Fact]
    public void Automatic_backup_runs_once_a_day_keeps_ten_and_never_deletes_manual_backups()
    {
        var clock = new ManualClock();
        var trail = new AuditTrail(new AuditLogRepository(), new SessionContext());
        var manual = Admin(clock).CreateBackup();

        Assert.NotNull(BackupService.RunAutomaticBackup(new BackupRepository(), trail, clock).Created);
        clock.Advance(TimeSpan.FromHours(23));
        Assert.Null(BackupService.RunAutomaticBackup(new BackupRepository(), trail, clock).Created);   // not due yet

        for (int day = 0; day < 12; day++)
        {
            clock.Advance(TimeSpan.FromDays(1));
            var result = BackupService.RunAutomaticBackup(new BackupRepository(), trail, clock);
            Assert.Equal(BackupKind.Automatic, result.Created!.Kind);
        }

        var listing = Admin().List();
        Assert.Equal(BackupService.AutomaticBackupsKept, listing.Backups.Count(b => b.Kind == BackupKind.Automatic));
        Assert.Contains(listing.Backups, b => b.Path == manual.Path);
        Assert.Equal(clock.Now.UtcDateTime, listing.Backups.Where(b => b.Kind == BackupKind.Automatic).Max(b => b.CreatedUtc), TimeSpan.FromSeconds(1));
        Assert.Equal(13, Entries(AuditAction.BackupCreated).Count(e => e.UserID == null && e.Outcome == AuditOutcome.Success));
    }

    /// <summary>
    /// Regression (audit D7): the daily automatic backup only ran at start-up, so a program left
    /// open for days made no new backup. The main window now checks every hour whether it is due.
    /// </summary>
    [Fact]
    public void The_main_window_makes_the_daily_backup_while_the_program_stays_open()
    {
        Sta.Run(() =>
        {
            string password = TestAuth.NewPassword();
            TestAuth.AddUser("open.admin", password, UserRole.Admin);
            var auth = TestAuth.CreateService();
            Assert.True(auth.SignIn("open.admin", password).Succeeded);
            using var form = Program.CreateMainForm(_dialogs, new JsonPreferencesRepository(NewPath("prefs") + ".json"), auth);
            Assert.Equal(TimeSpan.FromHours(1), MainForm.AutomaticBackupCheckInterval);
            List<string> Automatic() => Directory.GetFiles(DatabaseBackup.Folder(), "*-auto.backup").ToList();

            form.RunAutomaticBackupCheck();
            string first = Assert.Single(Automatic());
            Assert.Equal(first, form.LastAutomaticBackup!.Created!.Path);

            form.RunAutomaticBackupCheck();         // an hour later: not due yet
            Assert.Single(Automatic());
            Assert.Null(form.LastAutomaticBackup!.Created);

            // The same window a day later: the newest automatic backup is 25 hours old.
            File.Move(first, Path.Combine(DatabaseBackup.Folder(), DatabaseBackup.DefaultFileName(BackupKind.Automatic, DateTime.UtcNow.AddHours(-25))));
            form.RunAutomaticBackupCheck();
            Assert.Equal(2, Automatic().Count);
            Assert.NotNull(form.LastAutomaticBackup!.Created);
            Assert.Equal(2, Entries(AuditAction.BackupCreated).Count(e => e.UserID == null && e.Outcome == AuditOutcome.Success));
        });
    }

    [Fact]
    public void A_failing_automatic_backup_is_audited_and_does_not_stop_the_application()
    {
        var trail = new AuditTrail(new AuditLogRepository(), new SessionContext());

        var result = BackupService.RunAutomaticBackup(new FailingBackups(), trail);

        Assert.Null(result.Created);
        Assert.Contains("disk full", result.Error);
        var entry = Assert.Single(Entries(AuditAction.BackupCreated));
        Assert.Equal(AuditOutcome.Failure, entry.Outcome);
    }

    /// <summary>A backup repository whose every call fails ("disk full" unless another error is given).</summary>
    private sealed class FailingBackups(Exception? error = null) : IBackupRepository
    {
        private Exception Error => error ?? new IOException("disk full");
        public BackupListing List() => throw Error;
        public BackupInfo Inspect(string path, string? recoveryKey) => throw Error;
        public BackupInfo Create(BackupKind kind, DateTime nowUtc, string? destination) => throw Error;
        public BackupInfo? CreateAutomaticIfDue(DateTime nowUtc, TimeSpan interval, int keep) => throw Error;
        public RestoreReport Restore(string path, DateTime nowUtc, string? recoveryKey) => throw Error;
    }

    // ---- access ----------------------------------------------------------------------------------

    [Fact]
    public void Instructors_can_not_back_up_list_or_restore()
    {
        var backup = Admin().CreateBackup();
        var teacher = TestAuth.AddUser("backup.teacher", TestAuth.NewPassword());
        var service = new BackupService(new BackupRepository(), TestAccess.For(TestAccess.Session(teacher)));
        string before = Data();

        Assert.Throws<AccessDeniedException>(() => service.List());
        Assert.Throws<AccessDeniedException>(() => service.CreateBackup());
        Assert.Throws<AccessDeniedException>(() => service.Inspect(backup.Path));
        Assert.Throws<AccessDeniedException>(() => service.Restore(backup.Path));

        Assert.Equal(before, Data());
        Assert.Single(Admin().List().Backups);
        Assert.False(RolePermissions.Has(UserRole.Instructor, Permission.ManageBackups));
        Assert.Equal(4, Entries(AuditAction.AccessDenied).Count(e => e.Details!.Contains("ManageBackups")));
    }

    // ---- page ------------------------------------------------------------------------------------

    private BackupPage Page() =>
        new(Admin(), new DatabaseSecurityService(new DatabaseKeyRepository(), TestAccess.DatabaseAdmin()), _dialogs);

    [Fact]
    public void Page_backs_up_lists_and_restores_after_confirmation()
    {
        Sta.Run(() =>
        {
            using var page = Page();
            page.OnNavigatedTo(null);
            Assert.Empty(page.Shown);
            Assert.Contains(Database.GetBackupFolder(), page.FolderLabel.Text);

            page.CreateBackup(null);
            var row = Assert.Single(page.Shown);
            Assert.Equal("Manual", row.Kind);
            Assert.Equal("10", row.Students);

            AddStudent("9103", "Gone After Restore");
            int restored = 0;
            page.Restored += (s, e) => restored++;

            _dialogs.Answer = false;
            page.Restore(row.Path);
            Assert.Equal(0, restored);
            Assert.Equal(11, _db.Scalar("SELECT COUNT(*) FROM Students;"));
            Assert.Contains("10 students", _dialogs.Questions.Last().Message);

            _dialogs.Answer = true;
            page.Restore(row.Path);
            Assert.Equal(1, restored);
            Assert.Equal(10, _db.Scalar("SELECT COUNT(*) FROM Students;"));
            Assert.Equal((MessageKind.Success, "Backup restored"), (_dialogs.Messages.Last().Kind, _dialogs.Messages.Last().Title));
        });
    }

    /// <summary>
    /// Regression (audit D15): the list and the restore question showed the backup time in UTC,
    /// hours away from the clock of the person choosing a backup. They now use local time.
    /// </summary>
    [Fact]
    public void Page_shows_backup_times_in_local_time_in_the_list_and_the_restore_question()
    {
        Sta.Run(() =>
        {
            using var page = Page();
            page.TimeZone = TimeZoneInfo.CreateCustomTimeZone("Test+03", TimeSpan.FromHours(3), "Test+03", "Test+03");
            var created = new DateTime(2026, 3, 9, 22, 30, 0, DateTimeKind.Utc);
            var backup = DatabaseBackup.Create(BackupKind.Manual, created);

            page.OnNavigatedTo(null);
            Assert.Equal("2026-03-10 01:30", page.Shown.Single().Created);
            Assert.Equal("Created", page.Grid.Columns["Created"]!.HeaderText);

            _dialogs.Answer = false;
            page.Restore(backup.Path);
            string question = _dialogs.Questions.Last().Message;
            Assert.StartsWith($"Backup of 2026-03-10 01:30 ({Path.GetFileName(backup.Path)}):", question);
            Assert.DoesNotContain("UTC", question);
        });
    }

    [Fact]
    public void Page_asks_for_the_recovery_key_of_a_backup_from_another_installation()
    {
        Sta.Run(() =>
        {
            string other = NewPath("other-page");
            Database.UseDatabasePath(other);
            Database.InitializeDatabase(seedDemoData: false);
            string otherRecovery = Database.GetRecoveryKey();
            var otherBackup = DatabaseBackup.Create(BackupKind.Manual, DateTime.UtcNow);
            Database.UseDatabasePath(_db.Path);

            using var page = Page();
            var answers = new List<bool>();
            page.AskRecoveryKey = (owner, check) =>
            {
                answers.Add(check("AAAAA-BBBBB"));
                answers.Add(check(otherRecovery));
                return answers.Last();
            };
            int restored = 0;
            page.Restored += (s, e) => restored++;

            page.Restore(otherBackup.Path);

            Assert.Equal(new[] { false, true }, answers);
            Assert.Equal(1, restored);
            Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM Students;"));
        });
    }

    [Fact]
    public void Page_explains_why_a_file_can_not_be_restored()
    {
        Sta.Run(() =>
        {
            string junk = NewPath("junk");
            File.WriteAllText(junk, "hello");
            using var page = Page();

            page.Restore(junk);

            var message = _dialogs.Messages.Last();
            Assert.Equal(MessageKind.Error, message.Kind);
            Assert.Equal("This backup can not be restored", message.Title);
            Assert.Empty(_dialogs.Questions);
        });
    }

    [Fact]
    public void Restoring_from_the_main_window_signs_the_user_out()
    {
        Sta.Run(() =>
        {
            string password = TestAuth.NewPassword();
            TestAuth.AddUser("restore.admin", password, UserRole.Admin);
            var auth = TestAuth.CreateService();
            Assert.True(auth.SignIn("restore.admin", password).Succeeded);
            using var form = Program.CreateMainForm(_dialogs, new JsonPreferencesRepository(NewPath("prefs") + ".json"), auth);
            form.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
            form.Location = new System.Drawing.Point(-30000, -30000);
            form.ShowInTaskbar = false;
            form.Show();
            Assert.True(form.Navigate(PageKey.Backup));
            var page = form.Page<BackupPage>();
            page.CreateBackup(null);

            page.Restore(page.Shown.Single().Path);

            Assert.True(form.SignedOut);
            Assert.False(form.Visible);
        });
    }
}
