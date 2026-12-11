using System.Drawing;
using System.Windows.Forms;
using StudentAttendanceSystem.Forms;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// The main window as an instructor and the Users page as an administrator, against a temporary
/// demo database (10 students, 4 courses). The windows are shown off-screen.
/// </summary>
public class RoleUiTests : IDisposable
{
    private readonly TestDatabase _db = new(seedDemoData: true);
    private readonly string _prefs = Path.Combine(TestDatabase.TempFolder, $"prefs-{Guid.NewGuid():N}.json");
    private readonly FakeDialogs _dialogs = new();

    public void Dispose()
    {
        Theme.Set(ThemeMode.Light);
        if (File.Exists(_prefs)) File.Delete(_prefs);
        _db.Dispose();
    }

    private MainForm Open(AuthService auth)
    {
        var form = Program.CreateMainForm(_dialogs, new JsonPreferencesRepository(_prefs), auth);
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-30000, -30000);
        form.ShowInTaskbar = false;
        form.Show();
        Application.DoEvents();
        return form;
    }

    /// <summary>An instructor with the first demo course, signed in.</summary>
    private (AuthService Auth, Course Course) SignedInInstructor()
    {
        var course = new CourseRepository().GetAll().First();
        string password = TestAuth.NewPassword();
        var teacher = TestAuth.AddUser("demo.teacher", password);
        new CourseRepository().AssignToInstructor(teacher.UserID, new[] { course.CourseID }, teacher.DisplayName);
        var auth = TestAuth.CreateService();
        Assert.True(auth.SignIn("demo.teacher", password).Succeeded);
        return (auth, course);
    }

    // ---- instructor ----------------------------------------------------------------------------

    [Fact]
    public void Instructor_menu_has_no_enrollments_or_users_and_the_shortcuts_follow_it()
    {
        Sta.Run(() =>
        {
            var (auth, _) = SignedInInstructor();
            using var form = Open(auth);

            Assert.Equal(new[] { PageKey.Dashboard, PageKey.Students, PageKey.Courses, PageKey.Attendance, PageKey.History, PageKey.Reports },
                form.NavButtons.Keys.OrderBy(k => (int)k));
            Assert.False(form.Pages.ContainsKey(PageKey.Users));
            Assert.False(form.Pages.ContainsKey(PageKey.Enrollments));
            Assert.Equal("Instructor", form.RoleLabel.Text);

            Assert.False(form.Navigate(PageKey.Users));
            Assert.False(form.Navigate(PageKey.Enrollments));
            Assert.IsType<DashboardPage>(form.CurrentPage);

            Assert.True(form.HandleShortcut(Keys.Control | Keys.D4));
            Assert.IsType<AttendancePage>(form.CurrentPage);
            Assert.True(form.HandleShortcut(Keys.Control | Keys.D5));
            Assert.IsType<HistoryPage>(form.CurrentPage);
            Assert.True(form.HandleShortcut(Keys.Control | Keys.D6));
            Assert.IsType<ReportsPage>(form.CurrentPage);
            Assert.False(form.HandleShortcut(Keys.Control | Keys.D7));
            Assert.Equal("Ctrl+4", form.NavButtons[PageKey.Attendance].Shortcut);
            Assert.Equal("Current page, Ctrl+6", form.NavButtons[PageKey.Reports].AccessibleDescription);
        });
    }

    [Fact]
    public void Instructor_sees_read_only_students_and_courses_of_their_own_course()
    {
        Sta.Run(() =>
        {
            var (auth, course) = SignedInInstructor();
            using var form = Open(auth);
            int enrolled = new EnrollmentRepository().GetStudentsByCourse(course.CourseID).Count;

            form.Navigate(PageKey.Students);
            var students = form.Page<StudentsPage>();
            Assert.True(students.IsReadOnly);
            Assert.False(students.NewButton.Visible);
            Assert.False(students.SaveButton.Visible);
            Assert.Equal(enrolled, students.Shown.Count);
            students.SelectForEditing(students.Shown[0]);
            Assert.False(students.DeleteButton.Visible);
            Assert.All(students.Inputs, i => Assert.True(i.Box.ReadOnly));
            Assert.Equal("Student details", students.EditorTitle.Text);

            form.Navigate(PageKey.Courses);
            var courses = form.Page<CoursesPage>();
            Assert.True(courses.IsReadOnly);
            Assert.Equal(course.CourseID, Assert.Single(courses.Shown).CourseID);
            courses.SelectForEditing(courses.Shown[0]);
            Assert.False(courses.EnrollmentButton.Visible);
            Assert.False(courses.DeleteButton.Visible);

            // Even if the read-only editor were bypassed, nothing is saved.
            courses.SaveEditor();
            courses.DeleteSelected();
            Assert.Equal(4, new CourseRepository().GetAll().Count);
            Assert.Empty(_dialogs.Messages);
        });
    }

    [Fact]
    public void Instructor_attendance_and_history_list_only_their_course()
    {
        Sta.Run(() =>
        {
            var (auth, course) = SignedInInstructor();
            using var form = Open(auth);

            form.Navigate(PageKey.Attendance);
            var attendance = form.Page<AttendancePage>();
            Assert.Equal(new[] { course.CourseName }, attendance.Course.Items.Cast<Course>().Select(c => c.CourseName));

            form.Navigate(PageKey.History);
            var history = form.Page<HistoryPage>();
            Assert.Equal(new[] { course.CourseName }, history.Course.Items.Cast<Course>().Select(c => c.CourseName));
        });
    }

    [Fact]
    public void A_page_shows_an_error_instead_of_data_once_the_account_is_deactivated()
    {
        Sta.Run(() =>
        {
            var (auth, _) = SignedInInstructor();
            using var form = Open(auth);
            _db.Execute("UPDATE Users SET IsActive = 0 WHERE UserName = 'demo.teacher';");

            form.Navigate(PageKey.Students);

            Assert.Empty(form.Page<StudentsPage>().Shown);
            var error = Assert.Single(_dialogs.Messages);
            Assert.Equal(MessageKind.Error, error.Kind);
            Assert.Contains("no longer active", error.Message);
        });
    }

    // ---- administrator: Users page -------------------------------------------------------------

    [Fact]
    public void Administrator_creates_an_instructor_and_sees_the_temporary_password_once()
    {
        Sta.Run(() =>
        {
            using var form = Open(TestAuth.SignedInAdmin());
            Assert.True(form.Navigate(PageKey.Users));
            var page = form.Page<UsersPage>();
            string? shown = null;
            page.ShowTemporaryPassword = (owner, user, password) => shown = password;

            page.StartNew();
            page.FullName.Value = "Dr. New Teacher";
            page.UserName.Value = "new.teacher";
            page.Role.SelectedIndex = 0;
            page.SaveEditor();

            Assert.NotNull(shown);
            Assert.Contains(page.Shown, r => r.UserName == "new.teacher" && r.Role == "Instructor" && r.Status == "Password change due");
            Assert.Equal("new.teacher", page.Editing!.UserName);
            Assert.True(page.Toast.Visible);
            var signIn = TestAuth.CreateService().SignIn("new.teacher", shown);
            Assert.True(signIn.MustChangePassword);
        });
    }

    [Fact]
    public void Users_page_shows_validation_errors_and_creates_nothing()
    {
        Sta.Run(() =>
        {
            using var form = Open(TestAuth.SignedInAdmin());
            form.Navigate(PageKey.Users);
            var page = form.Page<UsersPage>();
            page.ShowTemporaryPassword = (owner, user, password) => throw new InvalidOperationException("must not be shown");

            page.FullName.Value = "";
            page.UserName.Value = "x";
            page.SaveEditor();

            Assert.True(page.Errors.Visible);
            Assert.Contains("Full name is required.", page.Errors.Text);
            Assert.Single(page.Shown);
        });
    }

    [Fact]
    public void Own_account_can_not_be_demoted_deactivated_or_deleted_from_the_page()
    {
        Sta.Run(() =>
        {
            using var form = Open(TestAuth.SignedInAdmin());
            form.Navigate(PageKey.Users);
            var page = form.Page<UsersPage>();

            page.SelectForEditing(page.Shown.Single().User);

            Assert.False(page.Role.Enabled);
            Assert.False(page.Active.Enabled);
            Assert.False(page.DeleteButton.Visible);
            Assert.False(page.ResetPasswordButton.Visible);
            Assert.Contains("your own account", page.EditorHint.Text);
        });
    }

    [Fact]
    public void Administrator_assigns_courses_to_an_instructor_on_the_users_page()
    {
        Sta.Run(() =>
        {
            var admin = TestAuth.SignedInAdmin();
            var teacher = TestAuth.AddUser("course.teacher", TestAuth.NewPassword());
            using var form = Open(admin);
            form.Navigate(PageKey.Users);
            var page = form.Page<UsersPage>();

            page.SelectForEditing(page.Shown.Single(r => r.UserName == "course.teacher").User);
            Assert.True(page.CoursesGrid.Visible);
            Assert.Equal(4, page.Assignments.Count);
            Assert.False(page.SaveCoursesButton.Enabled);

            page.CoursesGrid.Rows[0].Cells["Assigned"].Value = true;
            page.CoursesGrid.Rows[2].Cells["Assigned"].Value = true;
            Assert.True(page.AreCoursesDirty);
            Assert.True(page.SaveCoursesButton.Enabled);
            page.SaveCourses();

            Assert.Equal(2, new CourseRepository().GetAll().Count(c => c.InstructorUserID == teacher.UserID));
            Assert.False(page.AreCoursesDirty);
            Assert.Contains(page.Shown, r => r.UserName == "course.teacher" && r.User.AssignedCourses == 2);
        });
    }

    [Fact]
    public void Administrator_resets_a_password_and_deletes_an_account_after_confirming()
    {
        Sta.Run(() =>
        {
            var admin = TestAuth.SignedInAdmin();
            TestAuth.AddUser("short.stay", TestAuth.NewPassword());
            using var form = Open(admin);
            form.Navigate(PageKey.Users);
            var page = form.Page<UsersPage>();
            string? shown = null;
            page.ShowTemporaryPassword = (owner, user, password) => shown = password;
            page.SelectForEditing(page.Shown.Single(r => r.UserName == "short.stay").User);

            _dialogs.Answer = false;
            page.ResetPassword();
            page.DeleteSelected();
            Assert.Null(shown);
            Assert.Equal(2, page.Shown.Count);

            _dialogs.Answer = true;
            page.ResetPassword();
            Assert.NotNull(shown);
            page.DeleteSelected();

            Assert.DoesNotContain(page.Shown, r => r.UserName == "short.stay");
            Assert.Null(new UserRepository().FindByUserName("short.stay"));
        });
    }

    [Fact]
    public void Unsaved_user_changes_are_confirmed_before_leaving_the_page()
    {
        Sta.Run(() =>
        {
            using var form = Open(TestAuth.SignedInAdmin());
            form.Navigate(PageKey.Users);
            var page = form.Page<UsersPage>();
            page.FullName.Value = "Half Typed";

            _dialogs.Answer = false;
            Assert.False(form.Navigate(PageKey.Dashboard));
            Assert.Same(page, form.CurrentPage);

            _dialogs.Answer = true;
            Assert.True(form.Navigate(PageKey.Dashboard));
            Assert.False(page.IsDirty);
        });
    }

    [Fact]
    public void Users_page_follows_the_dark_theme()
    {
        Sta.Run(() =>
        {
            using var form = Open(TestAuth.SignedInAdmin());
            form.Navigate(PageKey.Users);
            var page = form.Page<UsersPage>();

            Theme.Set(ThemeMode.Dark);
            Application.DoEvents();

            Assert.Equal(Theme.Dark.Input, page.FullName.Box.BackColor);
            Assert.Equal(Theme.Dark.Input, page.UserName.Box.BackColor);
        });
    }
}
