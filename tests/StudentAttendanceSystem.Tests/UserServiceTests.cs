using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>User management by an administrator, against a temporary database.</summary>
public class UserServiceTests : IDisposable
{
    private readonly TestDatabase _db = new();
    private readonly ManualClock _clock = new();
    private readonly UserAccount _admin;
    private readonly UserService _service;
    private readonly UserRepository _users = new();

    public UserServiceTests()
    {
        _admin = TestAuth.AddUser("main.admin", TestAuth.NewPassword(), UserRole.Admin);
        _service = new UserService(_users, new CourseRepository(), TestAuth.FastHasher(), TestAccess.For(TestAccess.Session(_admin)), _clock);
    }

    public void Dispose() => _db.Dispose();

    private UserAccount Stored(int id) => _users.GetById(id)!;

    // ---- creating accounts -------------------------------------------------------------------

    [Fact]
    public void Created_account_gets_a_one_time_temporary_password_that_must_be_changed()
    {
        var result = _service.Create("  new.teacher ", "  New Teacher ", UserRole.Instructor);

        Assert.True(result.Result.Succeeded, result.Result.Message);
        Assert.Empty(PasswordPolicy.Validate(result.TemporaryPassword, "new.teacher"));
        var stored = Stored(result.UserID!.Value);
        Assert.Equal("new.teacher", stored.UserName);
        Assert.Equal("New Teacher", stored.DisplayName);
        Assert.Equal(UserRole.Instructor, stored.Role);
        Assert.True(stored.MustChangePassword);
        Assert.True(stored.IsActive);
        Assert.DoesNotContain(result.TemporaryPassword!, stored.PasswordHash);
        Assert.Null(stored.RecoveryCodeHash);

        var signIn = TestAuth.CreateService(_clock).SignIn("new.teacher", result.TemporaryPassword);
        Assert.True(signIn.Succeeded);
        Assert.True(signIn.MustChangePassword);
    }

    [Fact]
    public void Temporary_passwords_are_different_every_time()
    {
        var first = _service.Create("first.user", "First", UserRole.Instructor).TemporaryPassword;
        var second = _service.Create("second.user", "Second", UserRole.Instructor).TemporaryPassword;

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Administrator_accounts_can_be_created_by_an_administrator()
    {
        var result = _service.Create("co.admin", "Co Admin", UserRole.Admin);

        Assert.True(result.Result.Succeeded);
        Assert.Equal(UserRole.Admin, Stored(result.UserID!.Value).Role);
    }

    [Theory]
    [InlineData("ab", "Name", "User name must be 3-32 characters")]
    [InlineData("bad name", "Name", "letters, digits")]
    [InlineData("good.name", "", "Full name is required.")]
    public void Invalid_input_creates_nothing(string userName, string displayName, string error)
    {
        var result = _service.Create(userName, displayName, UserRole.Instructor);

        Assert.Equal(ResultStatus.ValidationFailed, result.Result.Status);
        Assert.Contains(result.Result.Errors, e => e.Contains(error, StringComparison.OrdinalIgnoreCase));
        Assert.Null(result.TemporaryPassword);
        Assert.Single(_users.GetAll());
    }

    [Fact]
    public void An_invalid_role_value_is_refused()
    {
        var result = _service.Create("odd.role", "Odd", (UserRole)42);

        Assert.Equal(ResultStatus.ValidationFailed, result.Result.Status);
        Assert.Equal(ResultStatus.ValidationFailed, _service.Update(_admin.UserID, "x", (UserRole)42, true).Status);
        Assert.Single(_users.GetAll());
    }

    [Fact]
    public void A_user_name_can_be_used_only_once_whatever_the_case()
    {
        Assert.True(_service.Create("same.name", "One", UserRole.Instructor).Result.Succeeded);

        var again = _service.Create("SAME.name", "Two", UserRole.Instructor);

        Assert.Equal(ResultStatus.Duplicate, again.Result.Status);
        Assert.Null(again.TemporaryPassword);
    }

    [Fact]
    public void The_user_list_shows_no_password_or_recovery_hash()
    {
        Assert.DoesNotContain(typeof(UserSummary).GetProperties(), p => p.Name.Contains("Hash") || p.Name.Contains("Password", StringComparison.Ordinal) && p.Name != nameof(UserSummary.MustChangePassword));
        var list = _service.GetAll();
        Assert.Equal("main.admin", Assert.Single(list).UserName);
    }

    [Fact]
    public void The_user_list_shows_status_and_course_counts()
    {
        var teacher = TestAuth.AddUser("busy.teacher", TestAuth.NewPassword());
        int c1 = TestData.AddCourse("C1"), c2 = TestData.AddCourse("C2");
        Assert.True(_service.AssignCourses(teacher.UserID, new[] { c1, c2 }).Succeeded);
        _users.RecordFailedLogin(teacher.UserID, 0, _clock.GetUtcNow().UtcDateTime.AddMinutes(5));

        var row = _service.GetAll().Single(u => u.UserID == teacher.UserID);

        Assert.Equal(2, row.AssignedCourses);
        Assert.True(row.IsLockedOut);
        Assert.Equal("Locked", row.StatusText);
        Assert.Equal("Instructor", row.RoleText);
    }

    // ---- editing -----------------------------------------------------------------------------

    [Fact]
    public void Name_role_and_activity_can_be_changed()
    {
        var teacher = TestAuth.AddUser("edit.me", TestAuth.NewPassword());

        Assert.True(_service.Update(teacher.UserID, " Edited Name ", UserRole.Admin, isActive: false).Succeeded);

        var stored = Stored(teacher.UserID);
        Assert.Equal("Edited Name", stored.DisplayName);
        Assert.Equal(UserRole.Admin, stored.Role);
        Assert.False(stored.IsActive);
        Assert.Equal("edit.me", stored.UserName);
    }

    [Fact]
    public void Renaming_an_instructor_renames_them_on_their_courses()
    {
        var teacher = TestAuth.AddUser("rename.me", TestAuth.NewPassword());
        int course = TestData.AddCourse("R1");
        _service.AssignCourses(teacher.UserID, new[] { course });

        _service.Update(teacher.UserID, "Dr. Renamed", UserRole.Instructor, true);

        Assert.Equal("Dr. Renamed", new CourseRepository().GetById(course)!.InstructorName);
    }

    [Fact]
    public void Editing_a_missing_account_reports_not_found()
    {
        Assert.Equal(ResultStatus.NotFound, _service.Update(9999, "Ghost", UserRole.Instructor, true).Status);
        Assert.Equal(ResultStatus.NotFound, _service.Delete(9999).Status);
        Assert.Equal(ResultStatus.NotFound, _service.ResetPassword(9999).Result.Status);
        Assert.Equal(ResultStatus.NotFound, _service.AssignCourses(9999, Array.Empty<int>()).Status);
    }

    // ---- the last active administrator -------------------------------------------------------

    [Theory]
    [InlineData(UserRole.Instructor, true)]
    [InlineData(UserRole.Admin, false)]
    [InlineData(UserRole.Instructor, false)]
    public void The_only_administrator_can_not_remove_their_own_rights(UserRole role, bool active)
    {
        var result = _service.Update(_admin.UserID, "Main Admin", role, active);

        Assert.Equal(ResultStatus.ValidationFailed, result.Status);
        Assert.Equal(UserRole.Admin, Stored(_admin.UserID).Role);
        Assert.True(Stored(_admin.UserID).IsActive);
    }

    [Fact]
    public void An_administrator_can_not_delete_their_own_account_or_reset_their_own_password_here()
    {
        Assert.Equal(ResultStatus.ValidationFailed, _service.Delete(_admin.UserID).Status);
        Assert.Equal(ResultStatus.ValidationFailed, _service.ResetPassword(_admin.UserID).Result.Status);
        Assert.NotNull(_users.GetById(_admin.UserID));
    }

    [Fact]
    public void An_administrator_may_rename_their_own_account()
    {
        Assert.True(_service.Update(_admin.UserID, "Renamed Admin", UserRole.Admin, true).Succeeded);
        Assert.Equal("Renamed Admin", Stored(_admin.UserID).DisplayName);
    }

    [Fact]
    public void Another_administrator_can_be_demoted_deactivated_or_deleted_while_one_remains()
    {
        var second = TestAuth.AddUser("second.admin", TestAuth.NewPassword(), UserRole.Admin);
        var third = TestAuth.AddUser("third.admin", TestAuth.NewPassword(), UserRole.Admin);

        Assert.True(_service.Update(second.UserID, second.DisplayName, UserRole.Instructor, true).Succeeded);
        Assert.True(_service.Update(third.UserID, third.DisplayName, UserRole.Admin, false).Succeeded);
        Assert.True(_service.Delete(third.UserID).Succeeded);
        Assert.Equal(1, _users.CountActiveAdministrators());
    }

    [Fact]
    public void The_service_refuses_when_the_target_is_the_last_active_administrator()
    {
        // A second administrator signs in; meanwhile the first was deactivated elsewhere, so the
        // target is now the last active one. The service checks the count before changing anything.
        var second = TestAuth.AddUser("second.admin", TestAuth.NewPassword(), UserRole.Admin);
        var view = new FakeUserRepository();
        var target = new UserAccount { UserName = "last.admin", DisplayName = "Last", Role = UserRole.Admin, PasswordHash = "PBKDF2-x", IsActive = true };
        view.Add(target);
        var service = new UserService(view, new FakeCourseRepository(), TestAuth.FastHasher(), TestAccess.For(TestAccess.Session(second)));

        Assert.Contains(UserService.LastAdministratorMessage, service.Update(target.UserID, "Last", UserRole.Instructor, true).Errors);
        Assert.Contains(UserService.LastAdministratorMessage, service.Update(target.UserID, "Last", UserRole.Admin, false).Errors);
        Assert.Contains(UserService.LastAdministratorMessage, service.Delete(target.UserID).Errors);
        Assert.Equal(UserRole.Admin, target.Role);
        Assert.True(target.IsActive);
        Assert.Single(view.Stored);
    }

    [Theory]
    [InlineData("UPDATE Users SET Role = 'Instructor' WHERE UserName = 'main.admin';")]
    [InlineData("UPDATE Users SET IsActive = 0 WHERE UserName = 'main.admin';")]
    [InlineData("DELETE FROM Users WHERE UserName = 'main.admin';")]
    [InlineData("UPDATE Users SET IsActive = 0;")]
    [InlineData("DELETE FROM Users;")]
    public void The_database_itself_keeps_the_last_active_administrator(string sql)
    {
        TestAuth.AddUser("teacher.one", TestAuth.NewPassword());

        var ex = Assert.Throws<SqliteException>(() => _db.Execute(sql));

        Assert.Contains("LAST_ACTIVE_ADMIN", ex.Message);
        Assert.Equal(1, _users.CountActiveAdministrators());
        Assert.Equal(2, _users.GetAll().Count);
    }

    [Fact]
    public void The_repository_reports_the_database_refusal_as_a_last_administrator_error()
    {
        Assert.Throws<LastAdministratorException>(() => _users.Update(_admin.UserID, "x", UserRole.Instructor, true));
        Assert.Throws<LastAdministratorException>(() => _users.Delete(_admin.UserID));
        Assert.Equal(UserRole.Admin, Stored(_admin.UserID).Role);
    }

    [Fact]
    public void Inactive_administrators_do_not_count_as_the_remaining_administrator()
    {
        TestAuth.AddUser("sleeping.admin", TestAuth.NewPassword(), UserRole.Admin, active: false);

        Assert.Throws<SqliteException>(() => _db.Execute("UPDATE Users SET IsActive = 0 WHERE UserName = 'main.admin';"));
        _db.Execute("UPDATE Users SET IsActive = 1 WHERE UserName = 'sleeping.admin';");
        _db.Execute("UPDATE Users SET IsActive = 0 WHERE UserName = 'main.admin';");     // now allowed
        Assert.Equal(1, _users.CountActiveAdministrators());
    }

    // ---- passwords ---------------------------------------------------------------------------

    [Fact]
    public void Resetting_a_password_replaces_it_lifts_the_lockout_and_forces_a_change()
    {
        string old = TestAuth.NewPassword();
        var teacher = TestAuth.AddUser("forgetful", old);
        _users.RecordFailedLogin(teacher.UserID, 0, _clock.GetUtcNow().UtcDateTime.AddMinutes(10));

        var result = _service.ResetPassword(teacher.UserID);

        Assert.True(result.Result.Succeeded);
        var stored = Stored(teacher.UserID);
        Assert.True(stored.MustChangePassword);
        Assert.Null(stored.LockoutUntil);
        var auth = TestAuth.CreateService(_clock);
        Assert.False(auth.SignIn("forgetful", old).Succeeded);
        var signIn = auth.SignIn("forgetful", result.TemporaryPassword);
        Assert.True(signIn.Succeeded);
        Assert.True(signIn.MustChangePassword);
    }

    [Fact]
    public void A_deactivated_account_can_not_sign_in_until_it_is_activated_again()
    {
        string password = TestAuth.NewPassword();
        var teacher = TestAuth.AddUser("paused.teacher", password);
        var auth = TestAuth.CreateService(_clock);

        _service.Update(teacher.UserID, teacher.DisplayName, UserRole.Instructor, isActive: false);
        Assert.False(auth.SignIn("paused.teacher", password).Succeeded);

        _service.Update(teacher.UserID, teacher.DisplayName, UserRole.Instructor, isActive: true);
        Assert.True(auth.SignIn("paused.teacher", password).Succeeded);
    }

    // ---- deleting and course assignment ------------------------------------------------------

    [Fact]
    public void Deleting_an_instructor_keeps_their_courses_without_an_instructor()
    {
        var teacher = TestAuth.AddUser("leaving.teacher", TestAuth.NewPassword());
        int course = TestData.AddCourse("L1");
        _service.AssignCourses(teacher.UserID, new[] { course });

        Assert.True(_service.Delete(teacher.UserID).Succeeded);

        Assert.Null(_users.GetById(teacher.UserID));
        var stored = new CourseRepository().GetById(course)!;
        Assert.Null(stored.InstructorUserID);
    }

    [Fact]
    public void Courses_are_assigned_exactly_and_move_from_another_instructor()
    {
        var ayse = TestAuth.AddUser("ayse.k", TestAuth.NewPassword());
        var burak = TestAuth.AddUser("burak.t", TestAuth.NewPassword());
        int c1 = TestData.AddCourse("C1"), c2 = TestData.AddCourse("C2"), c3 = TestData.AddCourse("C3");
        _service.AssignCourses(ayse.UserID, new[] { c1, c2 });

        Assert.True(_service.AssignCourses(burak.UserID, new[] { c2, c3 }).Succeeded);
        Assert.True(_service.AssignCourses(ayse.UserID, new[] { c1, c1 }).Succeeded);

        var courses = new CourseRepository().GetAll().ToDictionary(c => c.CourseID);
        Assert.Equal(ayse.UserID, courses[c1].InstructorUserID);
        Assert.Equal(burak.UserID, courses[c2].InstructorUserID);
        Assert.Equal(burak.UserID, courses[c3].InstructorUserID);
        Assert.Equal(burak.DisplayName, courses[c2].InstructorName);

        var list = _service.GetCourseAssignments(ayse.UserID);
        Assert.True(list.Single(a => a.Course.CourseID == c1).Assigned);
        Assert.Equal(burak.DisplayName, list.Single(a => a.Course.CourseID == c2).OtherInstructor);
    }

    [Fact]
    public void Courses_can_not_be_assigned_to_administrators_or_be_unknown()
    {
        var teacher = TestAuth.AddUser("teacher.x", TestAuth.NewPassword());
        int course = TestData.AddCourse("X1");

        Assert.Equal(ResultStatus.ValidationFailed, _service.AssignCourses(_admin.UserID, new[] { course }).Status);
        Assert.Equal(ResultStatus.NotFound, _service.AssignCourses(teacher.UserID, new[] { course, 9999 }).Status);
        Assert.Null(new CourseRepository().GetById(course)!.InstructorUserID);
    }

    [Fact]
    public void Editing_a_course_keeps_its_instructor_assignment()
    {
        var teacher = TestAuth.AddUser("keeps.course", TestAuth.NewPassword());
        int course = TestData.AddCourse("K1", "Kept");
        _service.AssignCourses(teacher.UserID, new[] { course });
        var courses = new CourseService(new CourseRepository(), TestAccess.For(TestAccess.Session(_admin)));

        courses.Update(new Course { CourseID = course, CourseCode = "K1", CourseName = "Kept Renamed", InstructorUserID = null });

        Assert.Equal(teacher.UserID, new CourseRepository().GetById(course)!.InstructorUserID);
    }

    // ---- schema ------------------------------------------------------------------------------

    [Fact]
    public void Version_5_adds_the_instructor_column_index_and_triggers()
    {
        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM pragma_table_info('Courses') WHERE name = 'InstructorUserID';"));
        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'IX_Courses_Instructor';"));
        Assert.Equal(2, _db.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name LIKE 'TR_Users_KeepLastAdmin_%';"));
    }

    [Fact]
    public void Upgrading_an_older_database_leaves_every_course_unassigned()
    {
        using var legacy = new LegacyDatabase(
            "INSERT INTO Courses (CourseCode, CourseName, InstructorName) VALUES ('OLD1', 'Old Course', 'Old Teacher');");
        legacy.Execute("PRAGMA user_version = 0;");

        Database.InitializeDatabase(seedDemoData: false);

        Assert.Equal(1, legacy.Scalar("SELECT COUNT(*) FROM Courses WHERE InstructorUserID IS NULL AND InstructorName = 'Old Teacher';"));
    }
}
