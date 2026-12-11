using System.Drawing;
using System.Windows.Forms;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Forms;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// Regression (audit D12): every new installation started with the demo data, and an empty Students
/// table was filled again at every start, so deleting the demo students to start real use did not
/// last. The demo data is now offered once, in the setup window, and only for an empty database.
/// </summary>
public class DemoDataTests : IDisposable
{
    private readonly TestDatabase _db = new(seedDemoData: false);

    public void Dispose() => _db.Dispose();

    private (long Students, long Courses, long Enrollments) Counts() =>
        (_db.Scalar("SELECT COUNT(*) FROM Students;"), _db.Scalar("SELECT COUNT(*) FROM Courses;"), _db.Scalar("SELECT COUNT(*) FROM Enrollments;"));

    [Fact]
    public void Opening_a_database_never_adds_demo_data_by_itself()
    {
        Database.InitializeDatabase();      // as at every start
        Assert.Equal((0, 0, 0), Counts());
    }

    [Fact]
    public void Demo_students_that_were_deleted_do_not_come_back_at_the_next_start()
    {
        Assert.True(Database.AddDemoData());
        _db.Execute("DELETE FROM Enrollments; DELETE FROM Students;");

        Database.InitializeDatabase();

        Assert.Equal(0, Counts().Students);
    }

    [Fact]
    public void Demo_data_is_added_only_to_a_database_without_students_and_courses()
    {
        Assert.True(Database.AddDemoData());
        Assert.Equal((10, 4, 40), Counts());

        Assert.False(Database.AddDemoData());
        Assert.Equal((10, 4, 40), Counts());

        _db.Execute("DELETE FROM Enrollments; DELETE FROM Students;");      // courses of real use are left
        Assert.False(Database.AddDemoData());
        Assert.Equal((0, 4, 0), Counts());
    }

    private static SetupForm Shown(SetupForm form)
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-30000, -30000);
        form.ShowInTaskbar = false;
        form.Show();
        Application.DoEvents();
        return form;
    }

    private static void Fill(SetupForm form)
    {
        string password = TestAuth.NewPassword();
        form.FullName.Value = "Head Administrator";
        form.UserName.Value = "head.admin";
        form.Password.Value = password;
        form.Confirm.Value = password;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_setup_window_offers_the_demo_data_ticked_and_adds_it_only_when_ticked(bool keepTicked)
    {
        Sta.Run(() =>
        {
            using var form = Shown(new SetupForm(TestAuth.CreateService(), Database.AddDemoData));
            form.ShowRecoveryCode = (owner, code) => { };
            Assert.NotNull(form.DemoData);
            Assert.True(form.DemoData!.Checked);
            Assert.Equal("Add fictional demo data to try the application (10 students, 4 courses)", form.DemoData.Text);

            Fill(form);
            form.DemoData.Checked = keepTicked;
            form.CreateButton.PerformClick();

            Assert.Equal("head.admin", form.CreatedUserName);
            Assert.Equal(keepTicked, form.DemoDataAdded);
            Assert.Equal(keepTicked ? (10, 4, 40) : (0, 0, 0), Counts());
        });
    }

    [Fact]
    public void A_failure_to_add_the_demo_data_is_shown_after_the_recovery_code_and_setup_still_finishes()
    {
        Sta.Run(() =>
        {
            var shown = new List<string>();
            using var form = Shown(new SetupForm(TestAuth.CreateService(), () => throw new IOException("disk full")));
            form.ShowRecoveryCode = (owner, code) => shown.Add("recovery code");
            form.ShowDemoDataError = (owner, details) => shown.Add("demo data: " + details);

            Fill(form);
            form.CreateButton.PerformClick();

            Assert.Equal(["recovery code", "demo data: disk full"], shown);
            Assert.Equal("head.admin", form.CreatedUserName);
            Assert.False(form.DemoDataAdded);
            Assert.Equal(DialogResult.OK, form.DialogResult);
        });
    }

    [Fact]
    public void Without_a_way_to_add_demo_data_the_setup_window_offers_none()
    {
        Sta.Run(() =>
        {
            using var form = Shown(new SetupForm(TestAuth.CreateService()));
            Assert.Null(form.DemoData);
        });
    }
}
