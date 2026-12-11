using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Data;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// "Another computer": can only unprotect what it protected itself, as DPAPI with the
/// LocalMachine scope behaves on a different computer.
/// </summary>
public sealed class OtherComputerProtector : IKeyProtector
{
    private static readonly byte[] Marker = Encoding.ASCII.GetBytes("OTHER-PC");

    public string Name => "Test-OtherComputer";

    public byte[] Protect(byte[] data) => Marker.Concat(data.Select(b => (byte)(b ^ 0x5A))).ToArray();

    public byte[] Unprotect(byte[] data)
    {
        if (data.Length < Marker.Length || !data.AsSpan(0, Marker.Length).SequenceEqual(Marker))
            throw new CryptographicException("Key not valid for use in specified state.");
        return data.Skip(Marker.Length).Select(b => (byte)(b ^ 0x5A)).ToArray();
    }
}

/// <summary>Encryption at rest, the key file and the recovery key. Each test uses its own temporary files.</summary>
public class DatabaseEncryptionTests : IDisposable
{
    private readonly List<string> _files = new();

    public void Dispose()
    {
        Database.UseKeyProtector(null);
        Database.UseDatabasePath(null);
        foreach (var file in _files) TestSql.DeleteDatabaseFiles(file);
    }

    private string NewPath()
    {
        Directory.CreateDirectory(TestDatabase.TempFolder);
        string path = Path.Combine(TestDatabase.TempFolder, $"enc-{Guid.NewGuid():N}.db");
        _files.Add(path);
        return path;
    }

    /// <summary>A new encrypted database with the demo data, opened.</summary>
    private string NewDatabase()
    {
        string path = NewPath();
        Database.UseDatabasePath(path);
        Database.InitializeDatabase(seedDemoData: true);
        return path;
    }

    private static byte[] CurrentKey() => DatabaseKey.TryParseRecoveryKey(Database.GetRecoveryKey())!;

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static long Count(string sql)
    {
        using var conn = Database.GetConnection();
        conn.Open();
        using var cmd = new SqliteCommand(sql, conn);
        return cmd.ScalarInt64();
    }

    private static bool ContainsText(string path, string text)
    {
        byte[] file = File.ReadAllBytes(path), needle = Encoding.UTF8.GetBytes(text);
        return file.AsSpan().IndexOf(needle) >= 0;
    }

    private static void ExpectLocked(KeyProblem problem)
    {
        var error = Assert.Throws<DatabaseLockedException>(() => Database.InitializeDatabase(seedDemoData: false));
        Assert.Equal(problem, error.Problem);
    }

    // ---- encryption at rest ----------------------------------------------------------------------

    [Fact]
    public void The_native_library_is_sqlite3_multiple_ciphers_with_chacha20()
    {
        NewDatabase();
        using var conn = Database.GetConnection();
        conn.Open();
        using var version = new SqliteCommand("SELECT sqlite3mc_version();", conn);
        Assert.StartsWith("SQLite3 Multiple Ciphers", version.ExecuteScalar() as string);
        using var cipher = new SqliteCommand("PRAGMA cipher;", conn);
        Assert.Equal("chacha20", cipher.ExecuteScalar() as string);
    }

    [Fact]
    public void A_new_database_is_encrypted_and_its_contents_can_not_be_read_from_the_file()
    {
        string path = NewDatabase();
        Assert.Equal(10, Count("SELECT COUNT(*) FROM Students;"));

        Assert.Equal(DatabaseFileState.Encrypted, DatabaseEncryption.Probe(path));
        foreach (var text in new[] { "SQLite format 3", "Software Engineering", "20250101", "Python Programming", "05550000001", "CREATE TABLE" })
            Assert.False(ContainsText(path, text), $"'{text}' is readable in the file");

        // Without the key, SQLite does not recognise the file as a database.
        using var plain = new SqliteConnection(DatabaseEncryption.ConnectionString(path, null));
        plain.Open();
        var error = Assert.Throws<SqliteException>(() => new SqliteCommand("SELECT COUNT(*) FROM Students;", plain).ExecuteScalar());
        Assert.Equal(DatabaseEncryption.NotADatabaseError, error.SqliteErrorCode);

        // Nor with another key.
        Assert.False(DatabaseEncryption.KeyOpens(path, DatabaseKey.Generate()));
        Assert.True(DatabaseEncryption.KeyOpens(path, CurrentKey()));
    }

    [Fact]
    public void Changing_a_byte_of_the_encrypted_file_is_detected()
    {
        string path = NewDatabase();
        var bytes = File.ReadAllBytes(path);
        bytes[bytes.Length / 2] ^= 0x01;
        File.WriteAllBytes(path, bytes);

        // ChaCha20-Poly1305 authenticates every page: the change is reported, not silently read.
        string? result = null;
        var error = Record.Exception(() =>
        {
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand("PRAGMA integrity_check;", conn);
            result = cmd.ExecuteScalar() as string;
        });
        Assert.True(error is SqliteException || result != "ok", $"Tampering was not detected: {result}");
    }

    // ---- the key file --------------------------------------------------------------------------

    [Fact]
    public void The_key_file_holds_the_key_only_protected_by_dpapi_for_this_computer()
    {
        string path = NewDatabase();
        byte[] key = CurrentKey();
        string keyFile = File.ReadAllText(Database.KeyFilePath(path));

        Assert.Contains("\"Protection\": \"DPAPI-LocalMachine\"", keyFile);
        foreach (var form in new[] { Convert.ToHexString(key), Convert.ToHexString(key).ToLowerInvariant(), Convert.ToBase64String(key),
                                     Database.GetRecoveryKey(), Database.GetRecoveryKey().Replace("-", "") })
            Assert.DoesNotContain(form, keyFile);

        // DPAPI with the application's entropy gives the key back; without it, nothing.
        var json = System.Text.Json.JsonDocument.Parse(keyFile).RootElement;
        byte[] protectedKey = Convert.FromBase64String(json.GetProperty("ProtectedKey").GetString()!);
        Assert.Equal(key, DpapiKeyProtector.LocalMachine.Unprotect(protectedKey));
        Assert.ThrowsAny<CryptographicException>(() => ProtectedData.Unprotect(protectedKey, null, DataProtectionScope.LocalMachine));
    }

    [Fact]
    public void Opening_again_uses_the_same_key_and_changes_neither_the_key_file_nor_the_encryption()
    {
        string path = NewDatabase();
        string keyFile = File.ReadAllText(Database.KeyFilePath(path));
        string recovery = Database.GetRecoveryKey();

        Database.UseDatabasePath(path);        // forgets the key: read again from the key file
        var report = Database.InitializeDatabase();

        Assert.False(report.EncryptedExistingDatabase);
        Assert.Equal(0, report.EncryptedBackups);
        Assert.Equal(keyFile, File.ReadAllText(Database.KeyFilePath(path)));
        Assert.Equal(recovery, Database.GetRecoveryKey());
        Assert.Equal(10, Count("SELECT COUNT(*) FROM Students;"));
    }

    [Fact]
    public void A_missing_key_file_locks_the_database_and_changes_nothing()
    {
        string path = NewDatabase();
        File.Delete(Database.KeyFilePath(path));
        string before = Hash(path);

        Database.UseDatabasePath(path);
        ExpectLocked(KeyProblem.Missing);
        Assert.Throws<DatabaseLockedException>(() => Database.GetConnection());

        Assert.Equal(before, Hash(path));
        Assert.False(File.Exists(Database.KeyFilePath(path)));     // no new key is invented
    }

    [Fact]
    public void A_key_file_from_another_computer_is_unreadable_and_is_not_overwritten()
    {
        string path = NewDatabase();
        string keyFile = File.ReadAllText(Database.KeyFilePath(path));

        Database.UseKeyProtector(new OtherComputerProtector());
        Database.UseDatabasePath(path);
        ExpectLocked(KeyProblem.Unreadable);
        Assert.Equal(keyFile, File.ReadAllText(Database.KeyFilePath(path)));
    }

    [Fact]
    public void A_key_file_of_another_database_does_not_open_this_one()
    {
        string first = NewDatabase();
        string second = NewDatabase();
        File.Copy(Database.KeyFilePath(second), Database.KeyFilePath(first), overwrite: true);

        Database.UseDatabasePath(first);
        ExpectLocked(KeyProblem.WrongKey);
    }

    [Fact]
    public void A_damaged_key_file_is_unreadable_even_next_to_an_unencrypted_database()
    {
        string path = NewPath();
        File.WriteAllText(Database.KeyFilePath(path), "{ not json");
        using (var conn = new SqliteConnection(DatabaseEncryption.ConnectionString(path, null)))
        {
            conn.Open();
            new SqliteCommand("CREATE TABLE Old (x);", conn).ExecuteNonQuery();
        }

        Database.UseDatabasePath(path);
        ExpectLocked(KeyProblem.Unreadable);
        Assert.Equal("{ not json", File.ReadAllText(Database.KeyFilePath(path)));       // never replaced by a new key
        Assert.Equal(DatabaseFileState.Plaintext, DatabaseEncryption.Probe(path));
    }

    // ---- recovery key ----------------------------------------------------------------------------

    [Fact]
    public void Recovery_key_has_eleven_groups_and_survives_how_people_type_it()
    {
        for (int i = 0; i < 200; i++)
        {
            byte[] key = DatabaseKey.Generate();
            string recovery = DatabaseKey.ToRecoveryKey(key);
            Assert.Matches("^([0-9A-HJKMNP-TV-Z]{5}-){10}[0-9A-HJKMNP-TV-Z]{5}$", recovery);
            Assert.Equal(key, DatabaseKey.TryParseRecoveryKey(recovery));
            Assert.Equal(key, DatabaseKey.TryParseRecoveryKey(" " + recovery.ToLowerInvariant().Replace("-", " ") + " "));
            Assert.Equal(key, DatabaseKey.TryParseRecoveryKey(recovery.Replace("0", "O").Replace("1", "l")));
        }
    }

    [Fact]
    public void A_mistyped_recovery_key_is_rejected_by_its_checksum()
    {
        string recovery = DatabaseKey.ToRecoveryKey(DatabaseKey.Generate());
        int rejected = 0, tries = 0;
        for (int position = 0; position < recovery.Length; position++)
        {
            if (recovery[position] == '-') continue;
            foreach (char replacement in DatabaseKey.Alphabet.Where(c => c != recovery[position]).Take(4))
            {
                tries++;
                string typo = recovery[..position] + replacement + recovery[(position + 1)..];
                if (DatabaseKey.TryParseRecoveryKey(typo) == null) rejected++;
            }
        }
        // 15 checksum bits: a wrong character slips through about once in 32,768 tries.
        Assert.True(rejected >= tries - 1, $"{tries - rejected} of {tries} typos were accepted");

        foreach (var bad in new[] { "", "   ", recovery[..^1], recovery + "A", recovery.Replace(recovery[0], 'U'), "!" + recovery[1..] })
            Assert.Null(DatabaseKey.TryParseRecoveryKey(bad));
    }

    [Fact]
    public void The_recovery_key_opens_the_database_on_another_computer_and_stores_the_key_there()
    {
        string path = NewDatabase();
        string recovery = Database.GetRecoveryKey();
        Count("SELECT COUNT(*) FROM Students;");

        // The database and its key file are taken to another computer.
        Database.UseKeyProtector(new OtherComputerProtector());
        Database.UseDatabasePath(path);
        ExpectLocked(KeyProblem.Unreadable);

        Assert.False(Database.UnlockWithRecoveryKey(DatabaseKey.ToRecoveryKey(DatabaseKey.Generate())));   // valid form, wrong key
        Assert.False(Database.UnlockWithRecoveryKey("not a key"));
        ExpectLocked(KeyProblem.Unreadable);

        Assert.True(Database.UnlockWithRecoveryKey(recovery.ToLowerInvariant()));
        Database.InitializeDatabase();
        Assert.Equal(10, Count("SELECT COUNT(*) FROM Students;"));
        Assert.True(Database.IsRecoveryKeyConfirmed());
        Assert.Contains("Test-OtherComputer", File.ReadAllText(Database.KeyFilePath(path)));

        // From now on the other computer opens it without the recovery key.
        Database.UseDatabasePath(path);
        Database.InitializeDatabase();
        Assert.Equal(recovery, Database.GetRecoveryKey());
    }

    [Fact]
    public void The_recovery_key_restores_a_deleted_key_file()
    {
        string path = NewDatabase();
        string recovery = Database.GetRecoveryKey();
        File.Delete(Database.KeyFilePath(path));

        Database.UseDatabasePath(path);
        ExpectLocked(KeyProblem.Missing);
        Assert.True(Database.UnlockWithRecoveryKey(recovery));
        Assert.True(File.Exists(Database.KeyFilePath(path)));
        Database.InitializeDatabase();
        Assert.Equal(4, Count("SELECT COUNT(*) FROM Courses;"));
    }

    [Fact]
    public void A_new_database_asks_for_the_recovery_key_to_be_confirmed_once()
    {
        string path = NewDatabase();
        Assert.False(Database.IsRecoveryKeyConfirmed());
        string recovery = Database.GetRecoveryKey();

        Database.ConfirmRecoveryKey();

        Assert.True(Database.IsRecoveryKeyConfirmed());
        Database.UseDatabasePath(path);
        Database.InitializeDatabase();
        Assert.True(Database.IsRecoveryKeyConfirmed());
        Assert.Equal(recovery, Database.GetRecoveryKey());
    }

    // ---- databases left unencrypted by earlier versions ----------------------------------------

    [Fact]
    public void An_unencrypted_database_is_encrypted_on_start_and_keeps_all_its_data()
    {
        using var legacy = new LegacyDatabase(
            "INSERT INTO Students (StudentNumber, FullName, PhoneNumber) VALUES ('7001', 'Legacy Learner', '000-TEST-0003');" +
            "INSERT INTO Courses (CourseCode, CourseName) VALUES ('LEG1', 'Legacy Course');" +
            "INSERT INTO Attendance (StudentID, CourseID, AttendanceDate, Status) VALUES (1, 1, '2025-03-14', 'Absent');");
        Assert.Equal(DatabaseFileState.Plaintext, DatabaseEncryption.Probe(legacy.Path));
        Assert.True(ContainsText(legacy.Path, "Legacy Learner"));

        var report = Database.InitializeDatabase(seedDemoData: true);

        Assert.True(report.EncryptedExistingDatabase);
        Assert.Equal(DatabaseFileState.Encrypted, DatabaseEncryption.Probe(legacy.Path));
        Assert.False(ContainsText(legacy.Path, "Legacy Learner"));
        Assert.False(ContainsText(legacy.Path, "000-TEST-0003"));
        Assert.Equal(1, Count("SELECT COUNT(*) FROM Students;"));        // not re-seeded
        Assert.Equal(1, Count("SELECT COUNT(*) FROM Attendance WHERE Status = 'Absent';"));
        Assert.False(File.Exists(legacy.Path + ".encrypting"));

        // The schema upgrade ran after the encryption, so its backup is encrypted too.
        Assert.NotNull(report.BackupPath);
        Assert.Equal(DatabaseFileState.Encrypted, DatabaseEncryption.Probe(report.BackupPath!));
        Assert.False(ContainsText(report.BackupPath!, "Legacy Learner"));
        Assert.True(DatabaseEncryption.KeyOpens(report.BackupPath!, CurrentKey()));
    }

    [Fact]
    public void Unencrypted_backups_left_by_earlier_versions_are_encrypted_too()
    {
        using var legacy = new LegacyDatabase("INSERT INTO Students (StudentNumber, FullName) VALUES ('7002', 'Backup Person');");
        string oldBackup = legacy.Path + ".v0-20250101-120000-000.bak";
        File.Copy(legacy.Path, oldBackup);

        var report = Database.InitializeDatabase(seedDemoData: false);

        Assert.Equal(1, report.EncryptedBackups);
        Assert.Equal(DatabaseFileState.Encrypted, DatabaseEncryption.Probe(oldBackup));
        Assert.False(ContainsText(oldBackup, "Backup Person"));
        using var conn = new SqliteConnection(Database.ConnectionStringFor(oldBackup));
        conn.Open();
        Assert.Equal("Backup Person", new SqliteCommand("SELECT FullName FROM Students;", conn).ExecuteScalar());
        Assert.All(legacy.Backups(), b => Assert.Equal(DatabaseFileState.Encrypted, DatabaseEncryption.Probe(b)));
    }

    [Fact]
    public void If_encryption_fails_the_unencrypted_original_is_untouched_and_the_next_start_finishes_it()
    {
        using var legacy = new LegacyDatabase("INSERT INTO Students (StudentNumber, FullName) VALUES ('7003', 'Kept Safe');");
        string before = Hash(legacy.Path);
        Directory.CreateDirectory(legacy.Path + ".encrypting");          // the working copy can not be created

        Assert.ThrowsAny<Exception>(() => Database.InitializeDatabase(seedDemoData: false));

        Assert.Equal(before, Hash(legacy.Path));
        Assert.Equal(DatabaseFileState.Plaintext, DatabaseEncryption.Probe(legacy.Path));
        string keyFile = File.ReadAllText(Database.KeyFilePath(legacy.Path));   // stored before encrypting

        Directory.Delete(legacy.Path + ".encrypting");
        Database.UseDatabasePath(legacy.Path);
        var report = Database.InitializeDatabase(seedDemoData: false);

        Assert.True(report.EncryptedExistingDatabase);
        Assert.Equal(keyFile, File.ReadAllText(Database.KeyFilePath(legacy.Path)));
        Assert.Equal(1, Count("SELECT COUNT(*) FROM Students WHERE FullName = 'Kept Safe';"));
    }

    [Fact]
    public void Backups_made_before_a_schema_upgrade_of_an_encrypted_database_are_encrypted()
    {
        string path = NewDatabase();
        using (var conn = Database.GetConnection())
        {
            conn.Open();
            new SqliteCommand("DROP TABLE AuditLog; PRAGMA user_version = 5;", conn).ExecuteNonQuery();
        }

        Database.UseDatabasePath(path);
        var report = Database.InitializeDatabase();

        Assert.Equal(5, report.FromVersion);
        Assert.NotNull(report.BackupPath);
        Assert.Equal(DatabaseFileState.Encrypted, DatabaseEncryption.Probe(report.BackupPath!));
        Assert.False(ContainsText(report.BackupPath!, "Software Engineering"));
        using var backup = new SqliteConnection(Database.ConnectionStringFor(report.BackupPath!));
        backup.Open();
        Assert.Equal(10L, new SqliteCommand("SELECT COUNT(*) FROM Students;", backup).ExecuteScalar());
    }
}
