using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Localization;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// Regression (audit O3): extracted to a folder normal users can only read, such as Program Files,
/// the program failed at start-up with a raw "access denied" error, before any message could
/// explain it. The data folder is now checked first and the user is told what to do.
/// </summary>
public class DataFolderTests : IDisposable
{
    private readonly string _root = Path.Combine(TestDatabase.TempFolder, $"datafolder-{Guid.NewGuid():N}");

    public DataFolderTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        L.Use(AppLanguage.English);
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void A_folder_that_can_be_written_to_passes_and_keeps_nothing_but_the_folder()
    {
        string folder = Path.Combine(_root, "App", "Data");

        Assert.Null(Database.CheckDataFolder(folder));
        Assert.Null(Program.DataFolderProblem(folder));

        Assert.True(Directory.Exists(folder));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }

    [Fact]
    public void A_folder_that_can_not_be_created_is_explained_in_the_interface_language()
    {
        // "Data" can not be created where a file of that name is in the way, as in a folder without write access.
        string app = Path.Combine(_root, "App");
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, "Data"), "");
        string folder = Path.Combine(app, "Data");

        Assert.IsAssignableFrom<IOException>(Database.CheckDataFolder(folder));

        string english = Program.DataFolderProblem(folder)!;
        Assert.StartsWith($"The application can not save its data in {folder}.", english);
        Assert.Contains("Move the application folder to a folder you can write to", english);
        Assert.Contains("Program Files", english);
        Assert.Contains("Details: ", english);

        L.Use(AppLanguage.Turkish);
        string turkish = Program.DataFolderProblem(folder)!;
        Assert.StartsWith($"Uygulama verilerini {folder} klasörüne kaydedemiyor.", turkish);
        Assert.Contains("Belgeler", turkish);
    }

    [Fact]
    public void A_read_only_database_file_is_reported_and_left_unchanged()
    {
        string folder = Path.Combine(_root, "Data");
        Directory.CreateDirectory(folder);
        string database = Path.Combine(folder, "attendance.db");
        File.WriteAllBytes(database, [1, 2, 3]);
        File.SetAttributes(database, FileAttributes.ReadOnly);

        Assert.IsType<UnauthorizedAccessException>(Database.CheckDataFolder(folder));
        Assert.NotNull(Program.DataFolderProblem(folder));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(database));
        Assert.Equal(["attendance.db"], Directory.EnumerateFiles(folder).Select(Path.GetFileName));
    }

    [Fact]
    public void A_database_open_in_another_window_still_passes()
    {
        string folder = Path.Combine(_root, "Data");
        Directory.CreateDirectory(folder);
        string database = Path.Combine(folder, "attendance.db");
        File.WriteAllBytes(database, [1, 2, 3]);

        // Opened the way SQLite opens it.
        using var open = new FileStream(database, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

        Assert.Null(Database.CheckDataFolder(folder));
    }

    /// <summary>
    /// Regression (audit D6): nothing stopped a second copy from opening the same database, although
    /// SECURITY.md says it is not supported (a restore in one copy replaces the file under the other).
    /// </summary>
    [Fact]
    public void Only_one_copy_of_the_application_can_use_a_data_folder_at_a_time()
    {
        string folder = Path.Combine(_root, "App", "Data");
        using (var first = Program.ClaimDataFolder(folder))
        {
            Assert.NotNull(first);
            Assert.Null(Program.ClaimDataFolder(folder));
            Assert.Null(Program.ClaimDataFolder(folder.ToUpperInvariant() + Path.DirectorySeparatorChar));    // the same folder, written differently
            Assert.Null(Program.ClaimDataFolder(Path.Combine(_root, "App", ".", "Data")));

            using var elsewhere = Program.ClaimDataFolder(Path.Combine(_root, "Other", "Data"));     // another database
            Assert.NotNull(elsewhere);
        }

        using var afterClosing = Program.ClaimDataFolder(folder);
        Assert.NotNull(afterClosing);
    }

    [Fact]
    public void The_folder_checked_at_start_up_is_the_folder_of_the_database()
    {
        Database.UseDatabasePath(null);
        Assert.Equal(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data"), Database.GetDataFolder());

        string elsewhere = Path.Combine(_root, "elsewhere", "attendance.db");
        Database.UseDatabasePath(elsewhere);
        try
        {
            Assert.Equal(Path.GetDirectoryName(elsewhere), Database.GetDataFolder());
        }
        finally
        {
            Database.UseDatabasePath(null);
        }
    }
}
