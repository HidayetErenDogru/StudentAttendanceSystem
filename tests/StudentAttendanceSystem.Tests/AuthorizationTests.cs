using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// The role checks of the service layer against a real temporary database: two instructors with
/// one course each, one unassigned course, and an administrator. Every refused call must leave
/// the data unchanged.
/// </summary>
public class AuthorizationTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 3, 9);

    private readonly TestDatabase _db = new();
    private readonly UserAccount _admin, _ayse, _burak;
    private readonly int _ayseCourse, _burakCourse, _freeCourse;
    private readonly int _ayseStudent, _burakStudent, _loneStudent;

    public AuthorizationTests()
    {
        _admin = TestAuth.AddUser("main.admin", TestAuth.NewPassword(), UserRole.Admin);
        _ayse = TestAuth.AddUser("ayse.k", TestAuth.NewPassword());
        _burak = TestAuth.AddUser("burak.t", TestAuth.NewPassword());

        _ayseCourse = TestData.AddCourse("A1", "Algorithms");
        _burakCourse = TestData.AddCourse("B1", "Biology");
        _freeCourse = TestData.AddCourse("F1", "Free Course");
        var courses = new CourseRepository();
        courses.AssignToInstructor(_ayse.UserID, new[] { _ayseCourse }, _ayse.DisplayName);
        courses.AssignToInstructor(_burak.UserID, new[] { _burakCourse }, _burak.DisplayName);

        _ayseStudent = TestData.AddStudent("100", "Student Of Ayse");
        _burakStudent = TestData.AddStudent("200", "Student Of Burak");
        _loneStudent = TestData.AddStudent("300", "Student Without Courses");
        TestData.Enroll(_ayseCourse, _ayseStudent);
        TestData.Enroll(_burakCourse, _burakStudent);

        var attendance = new AttendanceRepository();
        attendance.SaveAttendance(new List<AttendanceRecord> { TestData.Record(_ayseStudent, _ayseCourse, Day, AttendanceStatus.Absent) });
        attendance.SaveAttendance(new List<AttendanceRecord>
        {
            TestData.Record(_burakStudent, _burakCourse, Day, AttendanceStatus.Present),
            TestData.Record(_burakStudent, _burakCourse, Day.AddDays(7), AttendanceStatus.Present)
        });
    }

    public void Dispose() => _db.Dispose();

    // ---- helpers -----------------------------------------------------------------------------

    private sealed record Services(
        Authorizer Access, StudentService Students, CourseService Courses, EnrollmentService Enrollments,
        AttendanceService Attendance, DashboardService Dashboard, UserService Users, FakeNotificationSender Sender);

    private static Services For(SessionContext session)
    {
        var access = TestAccess.For(session);
        var sender = new FakeNotificationSender();
        return new Services(access,
            new StudentService(new StudentRepository(), access),
            new CourseService(new CourseRepository(), access),
            new EnrollmentService(new EnrollmentRepository(), new StudentRepository(), access),
            TestData.CreateAttendanceService(sender, access),
            new DashboardService(new DashboardRepository(), access),
            new UserService(new UserRepository(), new CourseRepository(), TestAuth.FastHasher(), access),
            sender);
    }

    private static Services For(UserAccount account) => For(TestAccess.Session(account));

    // ---- temporary passwords (regression, audit D3) ----------------------------------------------

    /// <summary>
    /// "Change your temporary password" was only enforced by the sign-in window: a session started
    /// with a temporary password could use every service. The services now refuse until the
    /// password is changed, and also when an administrator resets the password of a signed-in user.
    /// </summary>
    [Fact]
    public void A_temporary_password_opens_no_service_until_it_is_changed()
    {
        var created = For(_admin).Users.Create("new.teacher", "New Teacher", UserRole.Instructor);
        Assert.True(created.Result.Succeeded);
        var auth = TestAuth.CreateService();
        var signIn = auth.SignIn("new.teacher", created.TemporaryPassword);
        Assert.True(signIn.Succeeded);
        Assert.True(signIn.MustChangePassword);
        var students = For(auth.Session).Students;

        var denied = Assert.Throws<AccessDeniedException>(() => students.GetAll());
        Assert.Equal("Your password must be changed first. Sign in again to choose a new password.", denied.Message);
        Assert.Contains(new AuditLogRepository().ReadAll(), e => e.Action == AuditAction.AccessDenied && e.Details!.StartsWith("Password change required"));

        string password = TestAuth.NewPassword();
        Assert.True(auth.ChangePassword(created.TemporaryPassword, password, password).Succeeded);
        students.GetAll();      // allowed now

        // Reset by an administrator while signed in: refused from the next action on.
        Assert.True(For(_admin).Users.ResetPassword(created.UserID!.Value).Result.Succeeded);
        Assert.Throws<AccessDeniedException>(() => students.GetAll());
    }

    private static Course Course(int id) => new CourseRepository().GetById(id)!;

    private long Count(string table) => _db.Scalar($"SELECT COUNT(*) FROM {table};");

    /// <summary>A snapshot of every table a refused call could have changed.</summary>
    private string Snapshot() => string.Join("|",
        new[] { "Students", "Courses", "Enrollments", "Attendance", "Notifications", "Users" }.Select(t => $"{t}={Count(t)}"),
        _db.Scalar("SELECT IFNULL(SUM(length(FullName)), 0) FROM Students;"),
        _db.Scalar("SELECT IFNULL(SUM(length(CourseName) + IFNULL(InstructorUserID, 0)), 0) FROM Courses;"),
        _db.Scalar("SELECT IFNULL(SUM(length(Status) * StudentID), 0) FROM Attendance;"),
        _db.Scalar("SELECT IFNULL(SUM(length(Role) + IsActive + length(PasswordHash) + length(DisplayName)), 0) FROM Users;"));

    private void AssertDenied(Action call)
    {
        string before = Snapshot();
        Assert.Throws<AccessDeniedException>(call);
        Assert.Equal(before, Snapshot());
    }

    // ---- the role map ------------------------------------------------------------------------

    [Fact]
    public void Administrators_have_every_permission()
    {
        foreach (var permission in Enum.GetValues<Permission>())
            Assert.True(RolePermissions.Has(UserRole.Admin, permission), permission.ToString());
    }

    [Theory]
    [InlineData(Permission.ViewDashboard, true)]
    [InlineData(Permission.ViewStudents, true)]
    [InlineData(Permission.ViewCourses, true)]
    [InlineData(Permission.TakeAttendance, true)]
    [InlineData(Permission.ViewHistory, true)]
    [InlineData(Permission.ManageStudents, false)]
    [InlineData(Permission.ManageCourses, false)]
    [InlineData(Permission.ManageEnrollments, false)]
    [InlineData(Permission.ManageUsers, false)]
    [InlineData(Permission.AccessAllCourses, false)]
    public void Instructors_have_only_the_teaching_permissions(Permission permission, bool expected) =>
        Assert.Equal(expected, RolePermissions.Has(UserRole.Instructor, permission));

    [Fact]
    public void An_unknown_role_has_no_permission()
    {
        foreach (var permission in Enum.GetValues<Permission>())
            Assert.False(RolePermissions.Has((UserRole)42, permission));
    }

    // ---- what an instructor sees -------------------------------------------------------------

    [Fact]
    public void Instructor_sees_only_their_own_courses_and_their_students()
    {
        var s = For(_ayse);

        Assert.Equal(new[] { _ayseCourse }, s.Courses.GetAll().Select(c => c.CourseID));
        Assert.Equal(new[] { _ayseStudent }, s.Students.GetAll().Select(st => st.StudentID));
    }

    [Fact]
    public void Administrator_sees_every_course_and_student()
    {
        var s = For(_admin);

        Assert.Equal(3, s.Courses.GetAll().Count);
        Assert.Equal(3, s.Students.GetAll().Count);
    }

    [Fact]
    public void Instructor_without_courses_sees_nothing()
    {
        var newcomer = TestAuth.AddUser("new.teacher", TestAuth.NewPassword());
        var s = For(newcomer);

        Assert.Empty(s.Courses.GetAll());
        Assert.Empty(s.Students.GetAll());
        var summary = s.Dashboard.GetSummary();
        Assert.Equal(0, summary.Totals.Students);
        Assert.Equal(0, summary.Records);
    }

    [Fact]
    public void Instructor_dashboard_counts_only_their_own_courses()
    {
        var summary = For(_ayse).Dashboard.GetSummary();

        Assert.Equal(1, summary.Totals.Courses);
        Assert.Equal(1, summary.Totals.Students);
        Assert.Equal(1, summary.Totals.Lessons);
        Assert.Equal(1, summary.Records);
        Assert.Equal(1, summary.Totals.Absent);
        Assert.Equal(0, summary.Totals.Present);
        Assert.Equal(new[] { "Algorithms" }, summary.Courses.Select(c => c.CourseName));
        Assert.All(summary.RecentLessons, l => Assert.Equal("Algorithms", l.CourseName));
        Assert.Equal(1, summary.Weeks.Sum(w => w.Total));
    }

    [Fact]
    public void Administrator_dashboard_counts_every_course()
    {
        var summary = For(_admin).Dashboard.GetSummary();

        Assert.Equal(3, summary.Totals.Courses);
        Assert.Equal(3, summary.Totals.Students);
        Assert.Equal(3, summary.Records);
        Assert.Equal(3, summary.Courses.Count);
    }

    [Fact]
    public void Instructor_takes_attendance_and_reads_history_of_their_own_course()
    {
        var s = For(_ayse);

        var sheet = s.Attendance.LoadSheet(Course(_ayseCourse), Day.AddDays(1));
        Assert.Equal(new[] { _ayseStudent }, sheet.Entries.Select(e => e.StudentID));
        s.Attendance.Save(sheet);

        Assert.Equal(2, s.Attendance.GetHistory(_ayseCourse, null).Count);
        Assert.Equal(2, s.Attendance.GetRemainingAbsenceRight(_ayseStudent, _ayseCourse));
        Assert.False(s.Attendance.IsFailedDueToAbsenteeism(_ayseStudent, _ayseCourse));
    }

    // ---- unauthorized access -----------------------------------------------------------------

    [Fact]
    public void Instructor_can_not_change_students()
    {
        var s = For(_ayse);
        var own = new StudentRepository().GetAll().Single(st => st.StudentID == _ayseStudent);

        AssertDenied(() => s.Students.Add(new Student { StudentNumber = "999", FullName = "Injected Student" }));
        AssertDenied(() => s.Students.Update(new Student { StudentID = own.StudentID, StudentNumber = own.StudentNumber, FullName = "Renamed" }));
        AssertDenied(() => s.Students.Delete(own.StudentID));
        AssertDenied(() => s.Students.CountAttendanceRecords(own.StudentID));
    }

    [Fact]
    public void Instructor_can_not_change_courses_not_even_their_own()
    {
        var s = For(_ayse);

        AssertDenied(() => s.Courses.Add(new Course { CourseName = "Injected Course" }));
        AssertDenied(() => s.Courses.Update(new Course { CourseID = _ayseCourse, CourseName = "Renamed" }));
        AssertDenied(() => s.Courses.Delete(_ayseCourse));
        AssertDenied(() => s.Courses.Delete(_burakCourse));
        AssertDenied(() => s.Courses.CountAttendanceRecords(_ayseCourse));
    }

    [Fact]
    public void Instructor_can_not_change_enrollments()
    {
        var s = For(_ayse);

        AssertDenied(() => s.Enrollments.GetOptions(_ayseCourse));
        AssertDenied(() => s.Enrollments.Save(_ayseCourse, new[] { _ayseStudent, _loneStudent }));
        AssertDenied(() => s.Enrollments.Save(_burakCourse, Array.Empty<int>()));
    }

    [Theory]
    [InlineData("other")]
    [InlineData("unassigned")]
    [InlineData("missing")]
    public void Instructor_can_not_open_a_course_that_is_not_theirs(string which)
    {
        var s = For(_ayse);
        int id = which switch { "other" => _burakCourse, "unassigned" => _freeCourse, _ => 9999 };
        var course = new Course { CourseID = id, CourseName = "Any" };

        AssertDenied(() => s.Attendance.LoadSheet(course, Day));
        AssertDenied(() => s.Attendance.GetHistory(id, null));
        AssertDenied(() => s.Attendance.GetHistory(id, Day));
        AssertDenied(() => s.Attendance.GetRemainingAbsenceRight(_burakStudent, id));
        AssertDenied(() => s.Attendance.IsFailedDueToAbsenteeism(_burakStudent, id));
    }

    [Fact]
    public void Instructor_can_not_save_a_sheet_for_another_course()
    {
        var other = For(_burak).Attendance.LoadSheet(Course(_burakCourse), Day.AddDays(1));
        foreach (var e in other.Entries) e.Status = AttendanceStatus.Absent;
        var s = For(_ayse);

        AssertDenied(() => s.Attendance.Save(other));
        Assert.Empty(s.Sender.Notices);
        Assert.Empty(s.Sender.Alerts);
    }

    [Fact]
    public void Instructor_can_not_add_students_of_other_courses_to_their_own_sheet()
    {
        var s = For(_ayse);
        var sheet = s.Attendance.LoadSheet(Course(_ayseCourse), Day.AddDays(1));
        var forged = new AttendanceSheet(sheet.Course, sheet.Date,
            sheet.Entries.Append(new AttendanceEntry { StudentID = _burakStudent, StudentNumber = "200", FullName = "x", Status = AttendanceStatus.Absent }).ToList(),
            sheet.SavedRecordCount);

        AssertDenied(() => s.Attendance.Save(forged));
    }

    [Fact]
    public void Instructor_can_not_use_user_management()
    {
        var s = For(_ayse);

        AssertDenied(() => s.Users.GetAll());
        AssertDenied(() => s.Users.Create("intruder", "Intruder", UserRole.Admin));
        AssertDenied(() => s.Users.Update(_ayse.UserID, _ayse.DisplayName, UserRole.Admin, true));
        AssertDenied(() => s.Users.Update(_admin.UserID, "Demoted", UserRole.Instructor, false));
        AssertDenied(() => s.Users.ResetPassword(_admin.UserID));
        AssertDenied(() => s.Users.Delete(_admin.UserID));
        AssertDenied(() => s.Users.GetCourseAssignments(_ayse.UserID));
        AssertDenied(() => s.Users.AssignCourses(_ayse.UserID, new[] { _ayseCourse, _burakCourse, _freeCourse }));

        Assert.Equal(UserRole.Instructor, new UserRepository().GetById(_ayse.UserID)!.Role);
    }

    // ---- sessions that can not be trusted ----------------------------------------------------

    [Fact]
    public void Nobody_signed_in_can_do_nothing()
    {
        var s = For(new SessionContext());

        AssertDenied(() => s.Students.GetAll());
        AssertDenied(() => s.Courses.GetAll());
        AssertDenied(() => s.Dashboard.GetSummary());
        AssertDenied(() => s.Attendance.GetHistory(_ayseCourse, null));
        AssertDenied(() => s.Enrollments.GetOptions(_ayseCourse));
        AssertDenied(() => s.Users.GetAll());
        Assert.False(s.Access.Can(Permission.ViewDashboard));
    }

    [Fact]
    public void A_session_whose_role_was_altered_in_memory_gains_nothing()
    {
        // The session claims Admin, but the account in the database is an instructor.
        var session = new SessionContext();
        session.Start(new UserSession(_ayse.UserID, _ayse.UserName, _ayse.DisplayName, UserRole.Admin));
        var s = For(session);

        Assert.Equal(UserRole.Instructor, s.Access.CurrentUser().Role);
        Assert.False(s.Access.Can(Permission.ManageUsers));
        Assert.Equal(new[] { _ayseCourse }, s.Courses.GetAll().Select(c => c.CourseID));
        AssertDenied(() => s.Users.Create("intruder", "Intruder", UserRole.Admin));
        AssertDenied(() => s.Students.Delete(_burakStudent));
        AssertDenied(() => s.Attendance.GetHistory(_burakCourse, null));
    }

    [Fact]
    public void A_session_with_the_id_of_one_account_and_the_name_of_another_is_refused()
    {
        var session = new SessionContext();
        session.Start(new UserSession(_admin.UserID, _ayse.UserName, _ayse.DisplayName, UserRole.Admin));

        AssertDenied(() => For(session).Users.GetAll());
    }

    [Fact]
    public void A_deactivated_account_loses_access_at_once()
    {
        var s = For(_ayse);
        Assert.Single(s.Courses.GetAll());

        Assert.True(For(_admin).Users.Update(_ayse.UserID, _ayse.DisplayName, UserRole.Instructor, isActive: false).Succeeded);

        var ex = Assert.Throws<AccessDeniedException>(() => s.Courses.GetAll());
        Assert.Contains("no longer active", ex.Message);
        AssertDenied(() => s.Attendance.LoadSheet(Course(_ayseCourse), Day));
    }

    [Fact]
    public void A_deleted_account_loses_access_at_once()
    {
        var s = For(_burak);
        Assert.True(For(_admin).Users.Delete(_burak.UserID).Succeeded);

        AssertDenied(() => s.Courses.GetAll());
        AssertDenied(() => s.Dashboard.GetSummary());
    }

    [Fact]
    public void A_demoted_administrator_can_no_longer_manage()
    {
        var second = TestAuth.AddUser("second.admin", TestAuth.NewPassword(), UserRole.Admin);
        var s = For(second);
        Assert.NotEmpty(s.Users.GetAll());

        Assert.True(For(_admin).Users.Update(second.UserID, second.DisplayName, UserRole.Instructor, true).Succeeded);

        AssertDenied(() => s.Users.GetAll());
        AssertDenied(() => s.Students.Add(new Student { StudentNumber = "555", FullName = "Late Change" }));
        Assert.Empty(s.Courses.GetAll());     // now an instructor without courses
    }

    [Fact]
    public void Signing_out_ends_access_for_every_service()
    {
        var auth = TestAuth.CreateService();
        string password = TestAuth.NewPassword();
        TestAuth.AddUser("signing.out", password, UserRole.Admin);
        Assert.True(auth.SignIn("signing.out", password).Succeeded);
        var s = For(auth.Session);
        Assert.NotEmpty(s.Students.GetAll());

        auth.SignOut();

        AssertDenied(() => s.Students.GetAll());
        AssertDenied(() => s.Users.GetAll());
    }
}
