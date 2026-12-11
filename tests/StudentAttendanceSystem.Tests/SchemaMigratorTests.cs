using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Data;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>The migration engine, tested with small made-up migrations on a temporary file.</summary>
public class SchemaMigratorTests : IDisposable
{
    private readonly string _folder = Path.Combine(TestDatabase.TempFolder, "migrator-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;
    private readonly SqliteConnection _conn;

    public SchemaMigratorTests()
    {
        Directory.CreateDirectory(_folder);
        _path = Path.Combine(_folder, "test.db");
        _conn = new SqliteConnection($"Data Source={_path};Pooling=False;Foreign Keys=False");
        _conn.Open();
        Exec("CREATE TABLE T (Id INTEGER PRIMARY KEY, Name TEXT); INSERT INTO T (Name) VALUES ('kept');");
    }

    public void Dispose()
    {
        _conn.Dispose();
        SqliteConnection.ClearAllPools();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { /* best effort */ }
    }

    private void Exec(string sql)
    {
        using var cmd = new SqliteCommand(sql, _conn);
        cmd.ExecuteNonQuery();
    }

    private long Scalar(string sql)
    {
        using var cmd = new SqliteCommand(sql, _conn);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static Migration Sql(int version, string sql, string? note = null) =>
        new(version, $"test {version}", (c, tx) => { Migrations.Execute(c, tx, sql); return note; });

    [Fact]
    public void Runs_pending_migrations_in_order_and_records_the_version()
    {
        var migrator = new SchemaMigrator(new[]
        {
            Sql(1, "ALTER TABLE T ADD COLUMN A TEXT;", "added A"),
            Sql(2, "ALTER TABLE T ADD COLUMN B TEXT;")
        });

        var report = migrator.Migrate(_conn, _path, backupBeforeUpgrade: false);

        Assert.Equal(0, report.FromVersion);
        Assert.Equal(2, report.ToVersion);
        Assert.True(report.Upgraded);
        Assert.Equal(new[] { "v1: added A" }, report.Notes);
        Assert.Equal(2, SchemaMigrator.GetVersion(_conn));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM pragma_table_info('T') WHERE name='B';"));
    }

    [Fact]
    public void Running_again_changes_nothing()
    {
        var migrator = new SchemaMigrator(new[] { Sql(1, "ALTER TABLE T ADD COLUMN A TEXT;") });
        migrator.Migrate(_conn, _path, false);

        var report = migrator.Migrate(_conn, _path, true);

        Assert.False(report.Upgraded);
        Assert.Null(report.BackupPath);
        Assert.Empty(Directory.GetFiles(_folder, "*.bak"));
    }

    [Fact]
    public void Only_newer_migrations_run()
    {
        Exec("PRAGMA user_version = 1;");
        var migrator = new SchemaMigrator(new[]
        {
            Sql(1, "THIS IS NOT SQL;"),                       // must be skipped
            Sql(2, "ALTER TABLE T ADD COLUMN B TEXT;")
        });

        Assert.Equal(2, migrator.Migrate(_conn, _path, false).ToVersion);
    }

    [Fact]
    public void Failed_migration_is_rolled_back_and_keeps_earlier_versions()
    {
        var migrator = new SchemaMigrator(new[]
        {
            Sql(1, "ALTER TABLE T ADD COLUMN A TEXT;"),
            new Migration(2, "fails halfway", (c, tx) =>
            {
                Migrations.Execute(c, tx, "DELETE FROM T;");
                Migrations.Execute(c, tx, "THIS IS NOT SQL;");
                return null;
            })
        });

        Assert.Throws<SqliteException>(() => migrator.Migrate(_conn, _path, false));

        Assert.Equal(1, SchemaMigrator.GetVersion(_conn));          // v1 committed, v2 not
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM T;"));         // the DELETE was rolled back
    }

    [Fact]
    public void Existing_file_is_backed_up_before_the_upgrade()
    {
        var migrator = new SchemaMigrator(new[] { Sql(1, "DELETE FROM T;") });

        var report = migrator.Migrate(_conn, _path, backupBeforeUpgrade: true);

        Assert.NotNull(report.BackupPath);
        Assert.Matches(@"test\.db\.v0-\d{8}-\d{6}-\d{3}\.bak$", report.BackupPath);
        using var backup = new SqliteConnection($"Data Source={report.BackupPath};Pooling=False;Foreign Keys=False");
        backup.Open();
        using var cmd = new SqliteCommand("SELECT Name FROM T;", backup);
        Assert.Equal("kept", cmd.ExecuteScalar());                  // backup holds the data from before the upgrade
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM T;"));
    }

    [Fact]
    public void Database_from_a_newer_application_is_refused_without_changes()
    {
        Exec("PRAGMA user_version = 5;");
        var migrator = new SchemaMigrator(new[] { Sql(1, "DELETE FROM T;") });

        var ex = Assert.Throws<DatabaseVersionException>(() => migrator.Migrate(_conn, _path, true));

        Assert.Equal(5, ex.FileVersion);
        Assert.Equal(1, ex.SupportedVersion);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM T;"));
        Assert.Empty(Directory.GetFiles(_folder, "*.bak"));
    }

    [Fact]
    public void Migrations_must_be_numbered_without_gaps() =>
        Assert.Throws<ArgumentException>(() => new SchemaMigrator(new[] { Sql(1, "SELECT 1;"), Sql(3, "SELECT 1;") }));
}
