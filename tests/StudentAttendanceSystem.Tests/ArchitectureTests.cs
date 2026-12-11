using System.Reflection;
using System.Text.RegularExpressions;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Forms;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// Guards the layering: Forms -> Services -> Repositories -> Data.
/// Forms must not reach the database; services must not show UI.
/// </summary>
public class ArchitectureTests
{
    private static readonly Assembly App = typeof(Database).Assembly;

    private static IEnumerable<Type> TypesIn(string ns) =>
        App.GetTypes().Where(t => t.Namespace == ns && !t.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute)));

    /// <summary>Types a class depends on through its fields and constructor parameters.</summary>
    private static IEnumerable<Type> Dependencies(Type type)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        return type.GetFields(all).Select(f => f.FieldType)
            .Concat(type.GetConstructors(all).SelectMany(c => c.GetParameters()).Select(p => p.ParameterType));
    }

    private static bool IsDataAccess(Type t) =>
        t.Namespace == typeof(IStudentRepository).Namespace ||
        t.Namespace == typeof(Database).Namespace ||
        (t.Namespace?.StartsWith("System.Data", StringComparison.Ordinal) ?? false);

    /// <summary>Source files of one folder of the application project.</summary>
    private static IEnumerable<(string File, string Code)> SourceFiles(string folder)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "StudentAttendanceSystem.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);

        string path = Path.Combine(dir!.FullName, "src", "StudentAttendanceSystem", folder);
        return Directory.GetFiles(path, "*.cs").Select(f => (Path.GetFileName(f), File.ReadAllText(f)));
    }

    [Fact]
    public void Forms_depend_only_on_services_not_on_repositories_or_the_database()
    {
        var offenders = TypesIn(typeof(MainForm).Namespace!)
            .SelectMany(t => Dependencies(t).Where(IsDataAccess).Select(d => $"{t.Name} -> {d.FullName}"))
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void Forms_source_contains_no_sql_or_data_access_code()
    {
        // Case-sensitive: matches type names and upper-case SQL keywords, not ordinary words in comments.
        var forbidden = new Regex(@"SQLite|\bDatabase\.|Repository\b|\.Repositories\b|\b(SELECT|INSERT|UPDATE|DELETE)\s+(\*|INTO|FROM|\w+\s+SET)");

        var offenders = SourceFiles("Forms").Where(f => forbidden.IsMatch(f.Code)).Select(f => f.File).ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void Services_do_not_use_windows_forms()
    {
        var offenders = TypesIn(typeof(StudentService).Namespace!)
            .SelectMany(t => Dependencies(t)
                .Where(d => d.Namespace?.StartsWith("System.Windows.Forms", StringComparison.Ordinal) ?? false)
                .Select(d => $"{t.Name} -> {d.FullName}"))
            .ToList();
        Assert.Empty(offenders);

        Assert.Empty(SourceFiles("Services").Where(f => f.Code.Contains("System.Windows.Forms") || f.Code.Contains("MessageBox")).Select(f => f.File));
    }

    [Theory]
    [InlineData(typeof(StudentService))]
    [InlineData(typeof(CourseService))]
    [InlineData(typeof(AttendanceService))]
    [InlineData(typeof(EnrollmentService))]
    [InlineData(typeof(DashboardService))]
    [InlineData(typeof(PreferencesService))]
    [InlineData(typeof(UserService))]
    [InlineData(typeof(AuditTrail))]
    [InlineData(typeof(AuditLogService))]
    [InlineData(typeof(DatabaseSecurityService))]
    [InlineData(typeof(BackupService))]
    [InlineData(typeof(AuthService))]
    [InlineData(typeof(Authorizer))]
    [InlineData(typeof(PageFactory))]
    public void Dependencies_are_received_through_a_single_constructor(Type type)
    {
        var ctor = Assert.Single(type.GetConstructors());
        Assert.NotEmpty(ctor.GetParameters());
    }

    [Theory]
    [InlineData(typeof(StudentService))]
    [InlineData(typeof(CourseService))]
    [InlineData(typeof(AttendanceService))]
    [InlineData(typeof(EnrollmentService))]
    [InlineData(typeof(DashboardService))]
    [InlineData(typeof(PreferencesService))]
    [InlineData(typeof(UserService))]
    [InlineData(typeof(AuditTrail))]
    [InlineData(typeof(AuditLogService))]
    [InlineData(typeof(DatabaseSecurityService))]
    [InlineData(typeof(BackupService))]
    [InlineData(typeof(AuthService))]
    [InlineData(typeof(Authorizer))]
    public void Services_depend_on_repository_interfaces_not_implementations(Type service)
    {
        var parameters = service.GetConstructors().Single().GetParameters().Select(p => p.ParameterType).ToList();

        // Besides interfaces, a service may receive the shared access checks, the session, the hasher and the clock.
        var allowed = new[] { typeof(Authorizer), typeof(AuditTrail), typeof(SessionContext), typeof(PasswordHasher), typeof(TimeProvider) };
        Assert.All(parameters, p => Assert.True(p.IsInterface || allowed.Contains(p), $"{service.Name} takes {p.Name}, which is not an interface"));
        Assert.DoesNotContain(parameters, p => p.Namespace == typeof(StudentRepository).Namespace && !p.IsInterface);
    }

    [Theory]
    [InlineData(typeof(StudentRepository), typeof(IStudentRepository))]
    [InlineData(typeof(CourseRepository), typeof(ICourseRepository))]
    [InlineData(typeof(AttendanceRepository), typeof(IAttendanceRepository))]
    [InlineData(typeof(EnrollmentRepository), typeof(IEnrollmentRepository))]
    [InlineData(typeof(NotificationOutboxRepository), typeof(INotificationOutboxRepository))]
    [InlineData(typeof(BackupRepository), typeof(IBackupRepository))]
    [InlineData(typeof(DatabaseKeyRepository), typeof(IDatabaseKeyRepository))]
    [InlineData(typeof(DashboardRepository), typeof(IDashboardRepository))]
    [InlineData(typeof(JsonPreferencesRepository), typeof(IPreferencesRepository))]
    [InlineData(typeof(SimulatedNotificationSender), typeof(INotificationSender))]
    [InlineData(typeof(ThemedDialogs), typeof(IUserDialogs))]
    public void Implementations_fulfil_their_interfaces(Type implementation, Type contract) =>
        Assert.True(contract.IsAssignableFrom(implementation));
    /// <summary>
    /// Audit D17: <see cref="Database"/> keeps the path and key of the database in static fields (see
    /// docs/architecture.md, "Known design limits"), so two tests running at once would use each
    /// other's database. Until that state is passed in as an object, tests must run one at a time.
    /// </summary>
    [Fact]
    public void Tests_run_one_at_a_time_while_the_database_is_static_state()
    {
        Assert.True(typeof(Database).IsAbstract && typeof(Database).IsSealed, "Database is a static class");
        var behavior = typeof(ArchitectureTests).Assembly.GetCustomAttributes(typeof(CollectionBehaviorAttribute), false)
            .Cast<CollectionBehaviorAttribute>().Single();
        Assert.True(behavior.DisableTestParallelization);
    }
}
