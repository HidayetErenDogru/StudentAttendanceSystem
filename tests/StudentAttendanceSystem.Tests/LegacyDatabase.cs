using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Data;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// A temporary database file with the ORIGINAL (version 0) schema, filled with raw SQL the way the
/// old application could leave it (foreign keys not enforced). Deletes the file and its backups on dispose.
/// </summary>
public sealed class LegacyDatabase : IDisposable
{
    public const string Schema = @"
CREATE TABLE Students (
    StudentID      INTEGER PRIMARY KEY AUTOINCREMENT,
    StudentNumber  TEXT UNIQUE,
    FullName       TEXT NOT NULL,
    Department     TEXT,
    ClassLevel     TEXT,
    PhoneNumber    TEXT
);
CREATE TABLE Courses (
    CourseID       INTEGER PRIMARY KEY AUTOINCREMENT,
    CourseCode     TEXT,
    CourseName     TEXT NOT NULL,
    InstructorName TEXT
);
CREATE TABLE Attendance (
    AttendanceID    INTEGER PRIMARY KEY AUTOINCREMENT,
    StudentID       INTEGER NOT NULL,
    CourseID        INTEGER NOT NULL,
    AttendanceDate  TEXT NOT NULL,
    Status          TEXT NOT NULL,
    Notes           TEXT,
    FOREIGN KEY(StudentID) REFERENCES Students(StudentID),
    FOREIGN KEY(CourseID) REFERENCES Courses(CourseID),
    UNIQUE(StudentID, CourseID, AttendanceDate)
);";

    public string Path { get; }

    public LegacyDatabase(string data)
    {
        Directory.CreateDirectory(TestDatabase.TempFolder);
        Path = System.IO.Path.Combine(TestDatabase.TempFolder, $"legacy-{Guid.NewGuid():N}.db");
        Execute(Schema + data);
        Database.UseDatabasePath(Path);
    }

    /// <summary>Runs SQL with a plain connection (no foreign key enforcement), like the old app.</summary>
    public void Execute(string sql)
    {
        using var conn = new SqliteConnection($"Data Source={Path};Pooling=False;Foreign Keys=False");
        conn.Open();
        using var cmd = new SqliteCommand(sql, conn);
        cmd.ExecuteNonQuery();
    }

    public static long Scalar(string path, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={path};Pooling=False;Foreign Keys=False");
        conn.Open();
        using var cmd = new SqliteCommand(sql, conn);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    public long Scalar(string sql) => Scalar(Path, sql);

    /// <summary>AttendanceIDs in a file, in order.</summary>
    public static List<long> AttendanceIds(string path)
    {
        var ids = new List<long>();
        using var conn = new SqliteConnection($"Data Source={path};Pooling=False;Foreign Keys=False");
        conn.Open();
        using var cmd = new SqliteCommand("SELECT AttendanceID FROM Attendance ORDER BY AttendanceID;", conn);
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) ids.Add(reader.GetInt64(0));
        return ids;
    }

    public string[] Backups() =>
        Directory.GetFiles(TestDatabase.TempFolder, System.IO.Path.GetFileName(Path) + ".*.bak");

    public void Dispose()
    {
        Database.UseDatabasePath(null);
        SqliteConnection.ClearAllPools();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        try
        {
            foreach (var backup in Backups()) File.Delete(backup);
            File.Delete(Path);
        }
        catch (IOException) { /* best effort */ }
    }
}
