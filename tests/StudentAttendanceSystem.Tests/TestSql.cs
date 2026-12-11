using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Data;

namespace StudentAttendanceSystem.Tests;

/// <summary>Raw connections for tests that look at database files directly.</summary>
public static class TestSql
{
    /// <summary>
    /// A plain connection without foreign key enforcement, like the old application used. Once the
    /// application has encrypted the file, the connection uses the current database's key.
    /// </summary>
    public static string ConnectionString(string path) =>
        DatabaseEncryption.Probe(path) == DatabaseFileState.Encrypted
            ? Database.ConnectionStringFor(path, foreignKeys: false)
            : DatabaseEncryption.ConnectionString(path, null, foreignKeys: false);

    /// <summary>Removes what migration 8 added, so a new database looks like one of version 7 or older.</summary>
    public const string UndoVersion8 = "DROP TRIGGER TR_Attendance_ValidStatus_Insert; DROP TRIGGER TR_Attendance_ValidStatus_Update;";

    /// <summary>Turns a new database into one of version 6 (before the outbox).</summary>
    public const string BackToVersion6 = UndoVersion8 + " DROP TABLE Outbox; PRAGMA user_version = 6;";

    /// <summary>Deletes a test database with its key file, backups and leftovers (best effort).</summary>
    public static void DeleteDatabaseFiles(string path)
    {
        SqliteConnection.ClearAllPools();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        string folder = System.IO.Path.GetDirectoryName(path) ?? ".";
        string name = System.IO.Path.GetFileName(path);
        foreach (string file in new[] { path, Database.KeyFilePath(path), path + ".encrypting", path + ".restoring", path + ".restoring-plain", path + "-journal" }
                     .Concat(Directory.GetFiles(folder, name + ".*.bak")))
        {
            try { if (File.Exists(file)) File.Delete(file); }
            catch (IOException) { /* best effort */ }
            catch (UnauthorizedAccessException) { /* best effort */ }
        }
        try { if (Directory.Exists(path + ".backups")) Directory.Delete(path + ".backups", recursive: true); }
        catch (IOException) { /* best effort */ }
        catch (UnauthorizedAccessException) { /* best effort */ }
    }
}
