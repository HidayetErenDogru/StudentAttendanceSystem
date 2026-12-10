using System.Windows.Forms;
using StudentAttendanceSystem.Forms;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// Builds every window against a temporary demo database (without showing it) to catch
/// wiring and loading errors. Windows Forms needs a single-threaded apartment (STA) thread.
/// </summary>
public class FormSmokeTests : IDisposable
{
    private readonly TestDatabase _db = new(seedDemoData: true);

    public void Dispose() => _db.Dispose();

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new Xunit.Sdk.XunitException("UI thread failed: " + error);
    }

    private static FormFactory CreateFactory()
    {
        var students = new StudentRepository();
        var enrollments = new EnrollmentRepository();
        return new FormFactory(
            new StudentService(students),
            new CourseService(new CourseRepository()),
            new EnrollmentService(enrollments, students),
            TestData.CreateAttendanceService(new FakeNotificationSender()));
    }

    private static IEnumerable<T> All<T>(Control root) where T : Control =>
        root.Controls.OfType<T>().Concat(root.Controls.Cast<Control>().SelectMany(All<T>));

    [Fact]
    public void Every_window_can_be_created_and_disposed()
    {
        RunSta(() =>
        {
            var forms = CreateFactory();
            using var main = new MainForm(forms);
            foreach (var create in new Func<Form>[] { forms.CreateStudentForm, forms.CreateCourseForm, forms.CreateAttendanceForm, forms.CreateHistoryForm })
            {
                using var form = create();
                Assert.False(string.IsNullOrEmpty(form.Text));
            }
        });
    }

    [Fact]
    public void Real_composition_root_builds_the_main_window()
    {
        RunSta(() =>
        {
            using var main = StudentAttendanceSystem.Program.CreateMainForm();
            Assert.Equal("Student Attendance Management System", main.Text);
            Assert.Equal(4, All<Button>(main).Count());
        });
    }

    [Fact]
    public void Enrollment_window_shows_every_student_and_counts_ticks()
    {
        RunSta(() =>
        {
            var students = new StudentRepository();
            var service = new EnrollmentService(new EnrollmentRepository(), students);
            var course = new CourseRepository().GetAll().First();

            using var form = new EnrollmentForm(service, course);
            form.CreateControl();
            var list = All<CheckedListBox>(form).Single();
            var count = All<Label>(form).Single(l => l.Text.Contains("enrolled"));

            Assert.Equal(10, list.Items.Count);
            Assert.Equal(10, list.CheckedItems.Count);           // demo data: everyone takes every course
            Assert.Equal("10 of 10 student(s) enrolled", count.Text);

            list.SetItemChecked(0, false);
            Assert.Equal("9 of 10 student(s) enrolled", count.Text);
        });
    }
}
