using Microsoft.Data.Sqlite;
using System.Reflection;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// The audit log: what is recorded, that nothing secret is recorded, that only administrators
/// read it, and that it can not be changed through the application or the database's SQL.
/// Every test uses its own temporary database.
/// </summary>
public class AuditLogTests : IDisposable
{
    private readonly TestDatabase _db = new();
    private readonly AuditLogRepository _log = new();

    public void Dispose() => _db.Dispose();

    private List<AuditEntry> All() => _log.ReadAll().ToList();

    private AuditEntry Last(AuditAction action) => All().Last(e => e.Action == action);

    /// <summary>Every stored value of every entry, as one text (for scans).</summary>
    private string StoredText()
    {
        using var conn = Database.GetConnection();
        conn.Open();
        using var cmd = new SqliteCommand(
            "SELECT group_concat(OccurredAt || '|' || IFNULL(UserID,'') || '|' || IFNULL(UserName,'') || '|' || Action || '|' || Outcome || '|' || " +
            "IFNULL(EntityType,'') || '|' || IFNULL(EntityID,'') || '|' || IFNULL(Details,''), char(10)) FROM AuditLog;", conn);
        return cmd.ExecuteScalar() as string ?? "";
    }

    private static (AuthService Auth, string Password) Admin()
    {
        var auth = TestAuth.CreateService();
        string password = TestAuth.NewPassword();
        Assert.True(auth.CreateFirstAdministrator("audit.admin", "Audit Admin", password, password).Result.Succeeded);
        Assert.True(auth.SignIn("audit.admin", password).Succeeded);
        return (auth, password);
    }

    private static Authorizer AccessOf(AuthService auth) =>
        new(new UserRepository(), new CourseRepository(), auth.Session, new AuditTrail(new AuditLogRepository(), auth.Session));

    // ---- schema ------------------------------------------------------------------------------

    [Fact]
    public void Migration_6_creates_the_audit_log_with_append_only_triggers()
    {
        Assert.Equal(6, Migrations.All[5].Version);
        Assert.Equal(Migrations.All.Count, _db.Scalar("PRAGMA user_version;"));
        Assert.Equal(3, _db.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type='trigger' AND tbl_name='AuditLog';"));
        // No foreign keys: entries must outlive the users and records they mention.
        Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM pragma_foreign_key_list('AuditLog');"));
    }

    // ---- sign-in, sign-out and passwords -------------------------------------------------------

    [Fact]
    public void Successful_sign_in_and_sign_out_are_recorded_with_user_id_and_utc_time()
    {
        var clock = new ManualClock();
        var auth = TestAuth.CreateService(clock);
        string password = TestAuth.NewPassword();
        auth.CreateFirstAdministrator("audit.admin", "Audit Admin", password, password);
        Assert.True(auth.SignIn("audit.admin", password).Succeeded);
        int userId = auth.Session.User!.UserID;
        auth.SignOut();

        var setup = Last(AuditAction.FirstAdministratorCreated);
        Assert.Equal(AuditOutcome.Success, setup.Outcome);
        Assert.Equal(userId, setup.EntityID);

        var signIn = Last(AuditAction.SignIn);
        Assert.Equal((userId, "audit.admin", AuditOutcome.Success, "User", userId), (signIn.UserID, signIn.UserName, signIn.Outcome, signIn.EntityType, signIn.EntityID));
        Assert.Equal(clock.Now.UtcDateTime, signIn.OccurredAtUtc);
        Assert.Equal(DateTimeKind.Utc, signIn.OccurredAtUtc.Kind);

        var signOut = Last(AuditAction.SignOut);
        Assert.Equal((userId, AuditOutcome.Success), (signOut.UserID, signOut.Outcome));
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z$", _db.ScalarText("SELECT OccurredAt FROM AuditLog ORDER BY AuditID DESC LIMIT 1;"));
    }

    [Fact]
    public void Failed_sign_ins_are_recorded_with_the_reason_but_not_the_typed_text()
    {
        var auth = TestAuth.CreateService();
        string password = TestAuth.NewPassword();
        var user = TestAuth.AddUser("known.user", password);
        TestAuth.AddUser("inactive.user", password, active: false);

        string wrong = TestAuth.NewPassword();
        auth.SignIn("known.user", wrong);
        auth.SignIn("ghost.name", wrong);
        auth.SignIn("inactive.user", password);

        var failures = All().Where(e => e.Action == AuditAction.SignIn).ToList();
        Assert.All(failures, e => Assert.Equal(AuditOutcome.Failure, e.Outcome));
        Assert.Equal(["Wrong password", "Unknown user name", "Account inactive"], failures.Select(e => e.Details));
        Assert.Equal(user.UserID, failures[0].UserID);
        Assert.Null(failures[1].UserID);
        Assert.Null(failures[1].UserName);

        string stored = StoredText();
        Assert.DoesNotContain("ghost.name", stored);   // could be a mistyped password
        Assert.DoesNotContain(wrong, stored);
        Assert.DoesNotContain(password, stored);
    }

    [Fact]
    public void Lockout_and_attempts_while_locked_are_recorded()
    {
        var auth = TestAuth.CreateService();
        string password = TestAuth.NewPassword();
        var user = TestAuth.AddUser("locked.user", password);
        for (int i = 0; i < AuthService.MaxFailedAttempts; i++) auth.SignIn("locked.user", "Wrong-Password-1");
        auth.SignIn("locked.user", password);

        var locked = Last(AuditAction.AccountLocked);
        Assert.Equal((user.UserID, AuditOutcome.Failure), (locked.UserID, locked.Outcome));
        Assert.Equal("Account locked", Last(AuditAction.SignIn).Details);
    }

    [Fact]
    public void Password_change_and_recovery_are_recorded_without_any_secret()
    {
        var auth = TestAuth.CreateService();
        string password = TestAuth.NewPassword();
        var setup = auth.CreateFirstAdministrator("audit.admin", "Audit Admin", password, password);
        auth.SignIn("audit.admin", password);

        string changed = TestAuth.NewPassword();
        Assert.False(auth.ChangePassword("Not-The-Password-1", changed, changed).Succeeded);
        Assert.True(auth.ChangePassword(password, changed, changed).Succeeded);
        auth.SignOut();
        string recovered = TestAuth.NewPassword();
        var recovery = auth.ResetPasswordWithRecoveryCode("audit.admin", setup.RecoveryCode, recovered, recovered);
        Assert.True(recovery.Result.Succeeded);

        var changes = All().Where(e => e.Action == AuditAction.PasswordChanged).Select(e => e.Outcome).ToList();
        Assert.Equal([AuditOutcome.Failure, AuditOutcome.Success], changes);
        Assert.Equal(AuditOutcome.Success, Last(AuditAction.PasswordRecovered).Outcome);

        string stored = StoredText();
        foreach (var secret in new[] { password, changed, recovered, setup.RecoveryCode!, RecoveryCode.Normalize(setup.RecoveryCode), recovery.RecoveryCode!, "Not-The-Password-1" })
            Assert.DoesNotContain(secret, stored);
        Assert.DoesNotContain("PBKDF2", stored);
        Assert.DoesNotContain(new UserRepository().FindByUserName("audit.admin")!.PasswordHash, stored);
    }

    // ---- data changes -----------------------------------------------------------------------

    [Fact]
    public void Student_changes_are_recorded_with_ids_and_field_names_but_no_personal_values()
    {
        var (auth, _) = Admin();
        var students = new StudentService(new StudentRepository(), AccessOf(auth));

        var student = new Student { StudentNumber = "2026001", FullName = "Zeynep Quill", PhoneNumber = "000-TEST-0001" };
        Assert.True(students.Add(student).Succeeded);
        int id = new StudentRepository().GetAll().Single().StudentID;
        Assert.True(students.Update(new Student { StudentID = id, StudentNumber = "2026001", FullName = "Zeynep Quillon", PhoneNumber = "000-TEST-0002" }).Succeeded);
        Assert.False(students.Add(new Student { StudentNumber = "2026001", FullName = "Copy" }).Succeeded);
        Assert.True(students.Delete(id).Succeeded);

        var created = Last(AuditAction.StudentCreated);
        Assert.Equal((AuditOutcome.Failure, "Refused: duplicate value"), (created.Outcome, created.Details));
        var first = All().First(e => e.Action == AuditAction.StudentCreated);
        Assert.Equal((AuditOutcome.Success, "Student", id, auth.Session.User!.UserID), (first.Outcome, first.EntityType, first.EntityID!.Value, first.UserID!.Value));
        Assert.Equal("Changed: full name, phone number", Last(AuditAction.StudentUpdated).Details);
        Assert.Equal((AuditOutcome.Success, id), (Last(AuditAction.StudentDeleted).Outcome, Last(AuditAction.StudentDeleted).EntityID!.Value));

        string stored = StoredText();
        foreach (var personal in new[] { "Zeynep", "Quill", "TEST-000", "Copy" }) Assert.DoesNotContain(personal, stored);
    }

    [Fact]
    public void Course_and_enrollment_changes_are_recorded()
    {
        var (auth, _) = Admin();
        var access = AccessOf(auth);
        var courses = new CourseService(new CourseRepository(), access);
        var course = new Course { CourseCode = "AUD101", CourseName = "Auditing" };
        Assert.True(courses.Add(course).Succeeded);
        int courseId = new CourseRepository().GetAll().Single().CourseID;
        Assert.True(courses.Update(new Course { CourseID = courseId, CourseCode = "AUD102", CourseName = "Auditing" }).Succeeded);

        int a = TestData.AddStudent("1001"), b = TestData.AddStudent("1002");
        var enrollments = new EnrollmentService(new EnrollmentRepository(), new StudentRepository(), access);
        enrollments.Save(courseId, [a, b]);
        enrollments.Save(courseId, [b]);
        enrollments.Save(courseId, [b]);      // nothing changed: nothing recorded
        Assert.True(courses.Delete(courseId).Succeeded);

        Assert.Equal(courseId, Last(AuditAction.CourseCreated).EntityID);
        Assert.Equal("Changed: course code", Last(AuditAction.CourseUpdated).Details);
        var changes = All().Where(e => e.Action == AuditAction.EnrollmentsChanged).ToList();
        Assert.Equal(2, changes.Count);
        Assert.Equal($"Added students: {Math.Min(a, b)}, {Math.Max(a, b)}; removed students: none", changes[0].Details);
        Assert.Equal($"Added students: none; removed students: {a}", changes[1].Details);
        Assert.Equal(AuditOutcome.Success, Last(AuditAction.CourseDeleted).Outcome);
    }

    [Fact]
    public void Attendance_creation_and_changes_are_recorded_separately()
    {
        var (auth, _) = Admin();
        int courseId = TestData.AddCourse("ATT1");
        int a = TestData.AddStudent("2001"), b = TestData.AddStudent("2002");
        TestData.Enroll(courseId, a, b);
        var service = TestData.CreateAttendanceService(new FakeNotificationSender(), AccessOf(auth));
        var course = new CourseRepository().GetById(courseId)!;
        var day = new DateTime(2026, 3, 2);

        var sheet = service.LoadSheet(course, day);
        sheet.Entries.Single(e => e.StudentID == a).Status = AttendanceStatus.Absent;
        service.Save(sheet);
        service.Save(service.LoadSheet(course, day));          // unchanged: nothing recorded
        sheet = service.LoadSheet(course, day);
        sheet.Entries.Single(e => e.StudentID == a).Status = AttendanceStatus.Excused;
        service.Save(sheet);

        Assert.Single(All(), e => e.Action == AuditAction.AttendanceCreated);
        var created = Last(AuditAction.AttendanceCreated);
        Assert.Equal(("Course", courseId), (created.EntityType, created.EntityID!.Value));
        Assert.Equal("Lesson 2026-03-02: 2 records (1 present, 1 absent, 0 excused)", created.Details);
        var changed = Assert.Single(All(), e => e.Action == AuditAction.AttendanceChanged);
        Assert.Equal($"Lesson 2026-03-02: student {a} Absent to Excused", changed.Details);
    }

    [Fact]
    public void User_management_and_role_changes_are_recorded_without_the_temporary_password()
    {
        var (auth, _) = Admin();
        var access = AccessOf(auth);
        var users = new UserService(new UserRepository(), new CourseRepository(), TestAuth.FastHasher(), access);
        int courseId = TestData.AddCourse("USR1");

        var created = users.Create("new.teacher", "New Teacher", UserRole.Instructor);
        int id = created.UserID!.Value;
        users.AssignCourses(id, [courseId]);
        users.Update(id, "New Teacher", UserRole.Admin, true);
        users.Update(id, "New Teacher", UserRole.Admin, false);
        var reset = users.ResetPassword(id);
        users.Update(auth.Session.User!.UserID, "Audit Admin", UserRole.Instructor, true);   // refused: own role
        users.Delete(id);

        Assert.Equal((AuditOutcome.Success, id, "Role: Instructor"), (Last(AuditAction.UserCreated).Outcome, Last(AuditAction.UserCreated).EntityID!.Value, Last(AuditAction.UserCreated).Details));
        Assert.Equal($"Courses: {courseId}", Last(AuditAction.CoursesAssigned).Details);
        Assert.Equal("Role: Instructor to Admin", Last(AuditAction.UserRoleChanged).Details);
        Assert.Equal(id, Last(AuditAction.UserDeactivated).EntityID);
        Assert.Equal(AuditOutcome.Success, Last(AuditAction.UserPasswordReset).Outcome);
        var refused = Last(AuditAction.UserUpdated);
        Assert.Equal(AuditOutcome.Failure, refused.Outcome);
        Assert.StartsWith("Refused: own account", refused.Details);
        Assert.Equal(AuditOutcome.Success, Last(AuditAction.UserDeleted).Outcome);

        string stored = StoredText();
        Assert.DoesNotContain(created.TemporaryPassword!, stored);
        Assert.DoesNotContain(reset.TemporaryPassword!, stored);
        Assert.DoesNotContain("New Teacher", stored);
    }

    [Fact]
    public void Refused_user_changes_name_the_rule_that_refused_them()
    {
        var (auth, _) = Admin();
        var users = new UserService(new UserRepository(), new CourseRepository(), TestAuth.FastHasher(), AccessOf(auth));
        int self = auth.Session.User!.UserID;

        Assert.False(users.Delete(self).Succeeded);
        Assert.StartsWith("Refused: own account", Last(AuditAction.UserDeleted).Details);
        Assert.False(users.ResetPassword(self).Result.Succeeded);
        Assert.StartsWith("Refused: own account", Last(AuditAction.UserPasswordReset).Details);
        Assert.False(users.Delete(9999).Succeeded);
        var missing = Last(AuditAction.UserDeleted);
        Assert.Equal(AuditOutcome.Failure, missing.Outcome);
        Assert.Equal("Refused: record not found", missing.Details);
        Assert.Equal(9999, missing.EntityID);
        Assert.False(users.Create("x", "Short Name", UserRole.Instructor).Result.Succeeded);
        Assert.StartsWith("Refused: invalid input", Last(AuditAction.UserCreated).Details);
    }

    [Fact]
    public void Entries_stay_after_the_user_is_deleted()
    {
        var (auth, _) = Admin();
        var user = TestAuth.AddUser("short.lived", "Short-Lived-Pass-1");
        TestAuth.CreateService().SignIn("short.lived", "Short-Lived-Pass-1");
        new UserService(new UserRepository(), new CourseRepository(), TestAuth.FastHasher(), AccessOf(auth)).Delete(user.UserID);

        var signIn = All().Single(e => e.Action == AuditAction.SignIn && e.UserID == user.UserID);
        Assert.Equal("short.lived", signIn.UserName);
        Assert.Null(new UserRepository().GetById(user.UserID));
    }

    // ---- unauthorized access -------------------------------------------------------------------

    [Fact]
    public void Unauthorized_attempts_are_recorded_but_ui_permission_questions_are_not()
    {
        var instructor = TestAuth.AddUser("plain.teacher", TestAuth.NewPassword());
        var access = TestAccess.For(TestAccess.Session(instructor));
        int courseId = TestData.AddCourse("NOPE1");

        Assert.False(access.Can(Permission.ManageStudents));
        Assert.Empty(All());

        Assert.Throws<AccessDeniedException>(() => new StudentService(new StudentRepository(), access).Delete(1));
        Assert.Throws<AccessDeniedException>(() => new EnrollmentService(new EnrollmentRepository(), new StudentRepository(), access).Save(courseId, []));
        Assert.Throws<AccessDeniedException>(() => new AuditLogService(_log, access).Search(new AuditQuery()));
        Assert.Throws<AccessDeniedException>(() => new AuditLogService(_log, access).VerifyIntegrity());

        var denied = All();
        Assert.Equal(4, denied.Count);
        Assert.All(denied, e => Assert.Equal((AuditAction.AccessDenied, AuditOutcome.Denied, instructor.UserID), (e.Action, e.Outcome, e.UserID!.Value)));
        Assert.Equal(["Missing permission: ManageStudents", "Missing permission: ManageEnrollments", "Missing permission: ViewAuditLog", "Missing permission: ViewAuditLog"], denied.Select(e => e.Details));
        Assert.Equal(("Course", courseId), (denied[1].EntityType, denied[1].EntityID!.Value));
    }

    [Fact]
    public void Course_outside_the_instructors_scope_and_stale_sessions_are_recorded()
    {
        var instructor = TestAuth.AddUser("scoped.teacher", TestAuth.NewPassword());
        int courseId = TestData.AddCourse("OTHER1");
        var access = TestAccess.For(TestAccess.Session(instructor));
        Assert.Throws<AccessDeniedException>(() => access.RequireCourse(Permission.TakeAttendance, courseId));
        Assert.Equal("Course not assigned to the user: TakeAttendance", All().Last().Details);

        Assert.Throws<AccessDeniedException>(() => TestAccess.For(new SessionContext()).CurrentUser());
        var anonymous = All().Last();
        Assert.Equal(("Not signed in", (int?)null), (anonymous.Details, anonymous.UserID));

        new UserRepository().Update(instructor.UserID, "x y", UserRole.Instructor, false);
        Assert.Throws<AccessDeniedException>(() => access.Require(Permission.ViewCourses));
        Assert.Equal("Account inactive: ViewCourses", All().Last().Details);
    }

    [Fact]
    public void Only_administrators_have_the_audit_log_permission()
    {
        Assert.True(RolePermissions.Has(UserRole.Admin, Permission.ViewAuditLog));
        Assert.False(RolePermissions.Has(UserRole.Instructor, Permission.ViewAuditLog));
        Assert.False(TestAccess.FakeUser(UserRole.Instructor).Can(Permission.ViewAuditLog));
    }

    // ---- append only -------------------------------------------------------------------------

    [Fact]
    public void The_application_offers_no_way_to_change_or_delete_entries()
    {
        var names = typeof(IAuditLogRepository).GetMethods().Select(m => m.Name).OrderBy(n => n).ToArray();
        Assert.Equal(["Append", "Count", "GetUserNames", "Query", "ReadAll"], names);

        var publicServiceMethods = typeof(AuditLogService).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(m => m.Name).OrderBy(n => n);
        Assert.Equal(["GetUserNames", "Search", "VerifyIntegrity"], publicServiceMethods);

        // No SQL in the application changes the table (the migration's triggers only refuse it).
        var source = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "StudentAttendanceSystem"));
        var writers = Directory.GetFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(f), @"(UPDATE|DELETE\s+FROM|REPLACE\s+INTO|DROP\s+TABLE)\s+AuditLog\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .ToList();
        Assert.Empty(writers);
    }

    [Theory]
    [InlineData("UPDATE AuditLog SET Outcome = 'Success';")]
    [InlineData("UPDATE AuditLog SET Details = NULL WHERE AuditID = 1;")]
    [InlineData("DELETE FROM AuditLog;")]
    [InlineData("DELETE FROM AuditLog WHERE AuditID = 1;")]
    [InlineData("INSERT OR REPLACE INTO AuditLog SELECT * FROM AuditLog WHERE AuditID = 1;")]
    [InlineData("INSERT INTO AuditLog SELECT 99, OccurredAt, UserID, UserName, Action, Outcome, EntityType, EntityID, Details, PreviousHash, upper(hex(randomblob(32))) FROM AuditLog WHERE AuditID = 1;")]
    [InlineData("INSERT INTO AuditLog SELECT 99, OccurredAt, UserID, UserName, Action, Outcome, EntityType, EntityID, Details, (SELECT Hash FROM AuditLog ORDER BY AuditID DESC LIMIT 1), Hash FROM AuditLog WHERE AuditID = 1;")]
    public void The_database_refuses_changes_and_deletions(string sql)
    {
        Admin();
        long before = _db.Scalar("SELECT COUNT(*) FROM AuditLog;");
        var error = Assert.Throws<SqliteException>(() => _db.Execute(sql));
        Assert.Contains("AUDIT_LOG_IS_APPEND_ONLY", error.Message);
        Assert.Equal(before, _db.Scalar("SELECT COUNT(*) FROM AuditLog;"));
    }

    // ---- hash chain ---------------------------------------------------------------------------

    [Fact]
    public void Integrity_check_passes_for_an_untouched_log_and_is_recorded()
    {
        var (auth, _) = Admin();
        var service = new AuditLogService(_log, AccessOf(auth));
        var result = service.VerifyIntegrity();
        Assert.True(result.IsIntact);
        Assert.Equal(2, result.CheckedEntries);      // setup and sign-in
        Assert.Equal(AuditOutcome.Success, Last(AuditAction.AuditLogVerified).Outcome);
        Assert.True(service.VerifyIntegrity().IsIntact);   // the check's own entry is chained too
    }

    [Theory]
    [InlineData("UPDATE AuditLog SET Outcome = 'Success' WHERE AuditID = 3;", 3, "its content was changed")]
    [InlineData("UPDATE AuditLog SET Details = 'x', Hash = upper(hex(randomblob(32))) WHERE AuditID = 3;", 3, "its content was changed")]
    [InlineData("UPDATE AuditLog SET PreviousHash = Hash WHERE AuditID = 3;", 3, "does not follow")]
    [InlineData("DELETE FROM AuditLog WHERE AuditID = 2;", 3, "missing")]
    public void Changes_made_directly_in_the_database_file_are_detected(string tamper, long brokenAt, string problem)
    {
        var (auth, password) = Admin();
        auth.SignIn("audit.admin", "Wrong-Password-1");           // entry 3 (failure)
        auth.SignIn("audit.admin", password);                      // entry 4
        // Someone with the file drops the protection first, as anyone with file access can.
        _db.Execute("DROP TRIGGER TR_AuditLog_NoUpdate; DROP TRIGGER TR_AuditLog_NoDelete;");
        _db.Execute(tamper);

        var result = new AuditLogService(_log, AccessOf(auth)).VerifyIntegrity();
        Assert.False(result.IsIntact);
        Assert.Equal(brokenAt, result.FirstBrokenAuditID);
        Assert.Contains(problem, result.Message);
        Assert.Equal(AuditOutcome.Failure, Last(AuditAction.AuditLogVerified).Outcome);
    }

    [Fact]
    public void Hash_covers_every_field()
    {
        var record = new AuditRecord(new DateTime(2026, 1, 2, 3, 4, 5, 6, DateTimeKind.Utc), 7, "a.b", AuditAction.SignIn, AuditOutcome.Success, "User", 7, "x");
        string hash = AuditChain.Hash(1, AuditChain.Genesis, record);
        Assert.Matches("^[0-9A-F]{64}$", hash);
        foreach (var changed in new[]
        {
            record with { OccurredAtUtc = record.OccurredAtUtc.AddMilliseconds(1) }, record with { UserID = 8 }, record with { UserName = "a.c" },
            record with { Action = AuditAction.SignOut }, record with { Outcome = AuditOutcome.Failure }, record with { EntityType = "Course" },
            record with { EntityID = null }, record with { Details = "x " }, record with { Details = null }
        })
            Assert.NotEqual(hash, AuditChain.Hash(1, AuditChain.Genesis, changed));
        Assert.NotEqual(hash, AuditChain.Hash(2, AuditChain.Genesis, record));
        Assert.NotEqual(hash, AuditChain.Hash(1, new string('1', 64), record));
        // Length prefixes: moving text between fields changes the hash.
        Assert.NotEqual(AuditChain.Hash(1, AuditChain.Genesis, record with { UserName = "ab", EntityType = "c" }),
                        AuditChain.Hash(1, AuditChain.Genesis, record with { UserName = "a", EntityType = "bc" }));
    }

    [Fact]
    public void Long_or_multi_line_details_are_cut_and_flattened()
    {
        var session = new SessionContext();
        var entry = new AuditTrail(_log, session).Record(AuditAction.AccessDenied, AuditOutcome.Denied, details: "a\r\nb\t" + new string('x', 900));
        Assert.Equal(AuditTrail.MaxDetails, entry.Details!.Length);
        Assert.StartsWith("a b x", entry.Details);
        Assert.True(new AuditLogService(_log, TestAccess.DatabaseAdmin()).VerifyIntegrity().IsIntact);
    }

    // ---- search and filters -----------------------------------------------------------------

    [Fact]
    public void Search_filters_by_date_user_action_outcome_and_text()
    {
        var session = new SessionContext();
        var clock = new ManualClock { Now = new DateTimeOffset(2026, 5, 10, 23, 59, 59, TimeSpan.Zero) };
        var trail = new AuditTrail(_log, session, clock);
        trail.RecordFor(1, "ann.admin", AuditAction.SignIn, AuditOutcome.Success, "User", 1);
        clock.Advance(TimeSpan.FromSeconds(2));                                  // 11 May
        trail.RecordFor(2, "bob.teacher", AuditAction.SignIn, AuditOutcome.Failure, "User", 2, "Wrong password");
        trail.RecordFor(2, "bob.teacher", AuditAction.AccessDenied, AuditOutcome.Denied, "Course", 9, "Missing permission: ManageCourses");
        clock.Advance(TimeSpan.FromDays(2));                                     // 13 May
        trail.RecordFor(1, "ann.admin", AuditAction.StudentDeleted, AuditOutcome.Success, "Student", 41, "50%_done");

        var admin = TestAccess.DatabaseAdmin();     // adds its own entries? No: creating an account is not audited.
        var service = new AuditLogService(_log, admin);
        int Count(AuditQuery q) => service.Search(q).Entries.Count(e => e.UserName is "ann.admin" or "bob.teacher");

        Assert.Equal(4, Count(new AuditQuery()));
        Assert.Equal(1, Count(new AuditQuery(FromUtcDate: new DateTime(2026, 5, 10), ToUtcDate: new DateTime(2026, 5, 10))));
        Assert.Equal(2, Count(new AuditQuery(FromUtcDate: new DateTime(2026, 5, 11), ToUtcDate: new DateTime(2026, 5, 12))));
        Assert.Equal(0, Count(new AuditQuery(FromUtcDate: new DateTime(2026, 5, 12), ToUtcDate: new DateTime(2026, 5, 11))));
        Assert.Equal(2, Count(new AuditQuery(UserName: "BOB.teacher")));
        Assert.Equal(2, Count(new AuditQuery(Action: AuditAction.SignIn)));
        Assert.Equal(1, Count(new AuditQuery(Outcome: AuditOutcome.Denied)));
        Assert.Equal(1, Count(new AuditQuery(Text: "ManageCourses")));
        Assert.Equal(1, Count(new AuditQuery(Text: "41")));
        Assert.Equal(1, Count(new AuditQuery(Text: "%_")));          // wildcards are literal text
        Assert.Equal(0, Count(new AuditQuery(Text: "'; DROP TABLE AuditLog; --")));
        Assert.Equal(1, Count(new AuditQuery(UserName: "ann.admin", Action: AuditAction.StudentDeleted, Outcome: AuditOutcome.Success)));

        var newest = service.Search(new AuditQuery(UserName: "ann.admin")).Entries;
        Assert.Equal(AuditAction.StudentDeleted, newest[0].Action);        // newest first
        Assert.Contains("bob.teacher", service.GetUserNames());
    }

    [Fact]
    public void Search_shows_at_most_the_newest_entries_and_reports_the_total()
    {
        var trail = new AuditTrail(_log, new SessionContext());
        for (int i = 0; i < AuditLogService.MaxResults + 5; i++)
            trail.RecordFor(1, "many.entries", AuditAction.SignOut, AuditOutcome.Success);
        var result = new AuditLogService(_log, TestAccess.DatabaseAdmin()).Search(new AuditQuery(UserName: "many.entries"));
        Assert.Equal(AuditLogService.MaxResults, result.Entries.Count);
        Assert.Equal(AuditLogService.MaxResults + 5, result.TotalCount);
        Assert.True(result.IsTruncated);
        Assert.Equal(AuditLogService.MaxResults + 5, result.Entries[0].AuditID);
    }

    [Fact]
    public void Upgrading_an_older_database_keeps_its_data_and_adds_an_empty_log()
    {
        using var legacy = new LegacyDatabase("INSERT INTO Students (StudentNumber, FullName) VALUES ('UPG1', 'Old Student');");
        var report = Database.InitializeDatabase(seedDemoData: false);
        Assert.Equal(Migrations.All.Count, report.ToVersion);
        Assert.NotNull(report.BackupPath);
        Assert.Equal(1, legacy.Scalar("SELECT COUNT(*) FROM Students;"));
        Assert.Equal(0, legacy.Scalar("SELECT COUNT(*) FROM AuditLog;"));
        Assert.Equal(3, legacy.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type='trigger' AND tbl_name='AuditLog';"));
    }
}
