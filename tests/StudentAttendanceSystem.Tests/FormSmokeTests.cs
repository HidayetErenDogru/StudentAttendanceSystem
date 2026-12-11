using System.Drawing;
using System.Windows.Forms;
using StudentAttendanceSystem.Forms;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>Answers the questions of the pages and records the messages, instead of opening windows.</summary>
public sealed class FakeDialogs : IUserDialogs
{
    public List<(MessageKind Kind, string Title, string Message)> Messages { get; } = new();
    public List<(string Title, string Message)> Questions { get; } = new();
    public List<SaveSummary> Summaries { get; } = new();
    public bool Answer { get; set; } = true;

    public void Show(MessageKind kind, string title, string message) => Messages.Add((kind, title, message));

    public bool Confirm(string title, string message, string confirmText, bool destructive = false)
    {
        Questions.Add((title, message));
        return Answer;
    }

    public void ShowSaveSummary(SaveSummary summary) => Summaries.Add(summary);
}

/// <summary>Runs Windows Forms code on a single-threaded apartment (STA) thread, as the UI requires.</summary>
/// <summary>Layout checks of every page of a main window, in whatever language is in use.</summary>
public static class UiLayout
{
    /// <summary>Buttons and labels are not cut off, card titles fit and nothing covers the tables.</summary>
    public static void AssertEveryPageFits(MainForm form)
    {
        foreach (var key in Enum.GetValues<PageKey>())
        {
            Assert.True(form.Navigate(key));
            form.PerformLayout();
            Application.DoEvents();
            var page = form.CurrentPage!;
            var pageBounds = page.RectangleToScreen(page.ClientRectangle);

            foreach (var button in Sta.All<AppButton>(page).Where(b => b.Visible && b.Parent!.Visible))
            {
                Assert.True(button.Width >= button.GetPreferredSize(Size.Empty).Width, $"{key}: \"{button.Text}\" is narrower than its text");
                var bounds = button.RectangleToScreen(button.ClientRectangle);
                Assert.True(pageBounds.Contains(bounds), $"{key}: \"{button.Text}\" is outside the page ({bounds} not in {pageBounds})");
            }
            foreach (var label in Sta.All<TextLabel>(page).Where(l => l.Visible && l.AutoSize && l.Text.Length > 0))
                Assert.True(label.Width >= label.GetPreferredSize(new Size(label.MaximumSize.Width, 0)).Width - 1, $"{key}: label \"{label.Text}\" is cut off");

            // No empty band under the page header (the subtitle height is measured at the real width).
            var subtitle = page.Subtitle.RectangleToScreen(page.Subtitle.ClientRectangle);
            var firstCard = Sta.All<Card>(page).Where(c => c.Visible).Min(c => c.RectangleToScreen(c.ClientRectangle).Top);
            Assert.True(firstCard - subtitle.Bottom <= page.LogicalToDeviceUnits(40), $"{key}: gap of {firstCard - subtitle.Bottom}px under the header");

            // Nothing is wider than the layout around a table (a long toolbar must wrap, not widen the page).
            // At high DPI a one-column layout whose column sizes to its content grew past the page when a
            // toolbar was long (Turkish "Take Attendance" at 150 %), so that column must fill the width.
            foreach (var table in Sta.All<TableLayoutPanel>(page).Where(t => t.Visible && t.ColumnCount == 1 && t.Controls.OfType<AppGrid>().Any()))
            {
                Assert.True(table.ColumnStyles.Count == 1 && table.ColumnStyles[0].SizeType != SizeType.AutoSize,
                    $"{key}: the column of the layout around the table sizes to its content");
                foreach (Control c in table.Controls)
                    if (c.Visible)
                        Assert.True(c.Right <= table.ClientSize.Width + 1, $"{key}: {c.GetType().Name} \"{c.Text}\" is {c.Right - table.ClientSize.Width}px wider than its layout");
            }

            // Card titles are never shortened.
            foreach (var card in Sta.All<StatCard>(page))
                Assert.True(card.CaptionFits, $"{key}: card title \"{card.Caption}\" does not fit");

            // The search toolbar never covers the table under it.
            if (page is StudentsPage or CoursesPage)
            {
                var grid = Sta.All<AppGrid>(page).Single();
                var bar = grid.Parent!.Controls.OfType<FlowLayoutPanel>().Single();
                Assert.True(bar.Bottom <= grid.Top, $"{key}: the toolbar overlaps the table");
                foreach (Control c in bar.Controls)
                    Assert.True(c.Bottom <= bar.ClientSize.Height && c.Right <= bar.ClientSize.Width, $"{key}: \"{c.Text}\" sticks out of the toolbar");
            }
        }
    }
}

public static class Sta
{
    public static void Run(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            // An exception in an event handler must fail the test. Without this, Windows Forms
            // shows its modal "unhandled exception" window (off-screen) and the test run hangs.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new Xunit.Sdk.XunitException("UI thread failed: " + error);
    }

    public static IEnumerable<T> All<T>(Control root) where T : Control =>
        root.Controls.OfType<T>().Concat(root.Controls.Cast<Control>().SelectMany(All<T>));
}

/// <summary>
/// The real main window and pages against a temporary demo database (10 students, 4 courses,
/// everyone enrolled). The window is shown off-screen so layout and data binding really run.
/// </summary>
public class UiTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 4, 6);

    private readonly TestDatabase _db = new(seedDemoData: true);
    private readonly string _prefs = Path.Combine(TestDatabase.TempFolder, $"prefs-{Guid.NewGuid():N}.json");
    private readonly FakeDialogs _dialogs = new();

    public void Dispose()
    {
        Theme.Set(ThemeMode.Light);
        if (File.Exists(_prefs)) File.Delete(_prefs);
        _db.Dispose();
    }

    private MainForm Open(Size? size = null)
    {
        var form = Program.CreateMainForm(_dialogs, new JsonPreferencesRepository(_prefs), TestAuth.SignedInAdmin());
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-30000, -30000);
        form.ShowInTaskbar = false;
        if (size != null) form.Size = size.Value;
        form.Show();
        Application.DoEvents();
        return form;
    }

    private static void Select(DataGridView grid, params int[] rows)
    {
        grid.ClearSelection();
        grid.CurrentCell = grid.Rows[rows[0]].Cells[0];
        foreach (int r in rows) grid.Rows[r].Selected = true;
    }

    // ---- main window and navigation ---------------------------------------------------------

    [Fact]
    public void Administrator_window_opens_on_the_dashboard_with_a_menu_of_eleven_pages()
    {
        Sta.Run(() =>
        {
            using var form = Open();

            Assert.Equal(11, form.NavButtons.Count);
            Assert.Contains(PageKey.Users, form.NavButtons.Keys);
            Assert.Contains(PageKey.Notifications, form.NavButtons.Keys);
            Assert.Equal("Ctrl+0", form.NavButtons[PageKey.AuditLog].Shortcut);
            Assert.Equal("", form.NavButtons[PageKey.Backup].Shortcut);           // only ten digits
            Assert.Contains(PageKey.Reports, form.NavButtons.Keys);
            Assert.Contains(PageKey.Backup, form.NavButtons.Keys);
            Assert.IsType<DashboardPage>(form.CurrentPage);
            Assert.True(form.NavButtons[PageKey.Dashboard].Selected);
            Assert.Equal("Dashboard - Student Attendance Management System", form.Text);

            Assert.True(form.Navigate(PageKey.History));
            Assert.IsType<HistoryPage>(form.CurrentPage);
            Assert.False(form.NavButtons[PageKey.Dashboard].Selected);
            Assert.Single(form.Pages.Values, p => p.Visible);
        });
    }

    [Fact]
    public void Every_page_can_be_shown_at_the_minimum_window_size_without_cut_off_buttons()
    {
        Sta.Run(() =>
        {
            using var form = Open();
            form.Size = form.MinimumSize;
            UiLayout.AssertEveryPageFits(form);
        });
    }

    [Fact]
    public void Theme_switch_recolours_the_window_and_is_remembered()
    {
        Sta.Run(() =>
        {
            using var form = Open();
            var grid = form.Page<StudentsPage>().Grid;
            Assert.Equal(Theme.Light.Window, form.BackColor);

            form.ToggleTheme();

            Assert.Equal(ThemeMode.Dark, Theme.Current.Mode);
            Assert.Equal(Theme.Dark.Window, form.BackColor);
            Assert.Equal(Theme.Dark.Surface, grid.BackgroundColor);
            Assert.Equal("Light mode", form.ThemeButton.Text);
            Assert.Equal(ThemeMode.Dark, new PreferencesService(new JsonPreferencesRepository(_prefs)).GetTheme(ThemeMode.Light));

            form.ToggleTheme();
            Assert.Equal(Theme.Light.Window, form.BackColor);
            Assert.Equal("Dark mode", form.ThemeButton.Text);
        });
    }

    // ---- dashboard --------------------------------------------------------------------------

    [Fact]
    public void Dashboard_shows_figures_computed_from_the_database()
    {
        Sta.Run(() =>
        {
            using var form = Open();
            var page = form.Page<DashboardPage>();
            Assert.Equal(("10", "4", "–", "0"), (page.Students.Value, page.Courses.Value, page.Rate.Value, page.Sms.Value));
            Assert.Equal("40 enrollments in 4 courses", page.Students.Detail);
            Assert.Equal("SMS SIMULATED", page.Sms.Caption);
            Assert.Empty(page.AttendanceChart.Weeks);

            // Record a lesson with three absences through the attendance page, then come back.
            form.Navigate(PageKey.Attendance);
            var attendance = form.Page<AttendancePage>();
            attendance.Date.Value = Day;
            attendance.SetStatus(attendance.Sheet!.Entries.Take(3), AttendanceStatus.Absent);
            attendance.Save();
            form.Navigate(PageKey.Dashboard);

            Assert.Equal("70%", page.Rate.Value);
            Assert.Equal("7 present of 10 records", page.Rate.Detail);
            Assert.Equal(("3", "3", "1"), (page.Absences.Value, page.Sms.Value, page.Alerts.Value));
            Assert.Equal(4, page.CourseGrid.Rows.Count);
            Assert.Single(page.LessonGrid.Rows.Cast<DataGridViewRow>());
            Assert.Empty(page.RiskGrid.Rows.Cast<DataGridViewRow>());

            // Both charts show the week of the lesson.
            var week = Assert.Single(page.AttendanceChart.Weeks);
            Assert.Equal((new DateTime(2026, 4, 6), 7, 3, 0), (week.WeekStart, week.Present, week.Absent, week.Excused));
            Assert.Same(page.AttendanceChart.Weeks, page.AbsenceChart.Weeks);
            Assert.Contains("70% attendance", page.AttendanceChart.AccessibleName);
        });
    }

    // ---- students ---------------------------------------------------------------------------

    [Fact]
    public void Student_search_ignores_case_and_turkish_letters_and_combines_with_the_department_filter()
    {
        Sta.Run(() =>
        {
            using var form = Open();
            form.Navigate(PageKey.Students);
            var page = form.Page<StudentsPage>();
            Assert.Equal("10 students", page.Count.Text);

            page.Search.Value = "OZTURK";
            Assert.Equal(new[] { "Ayşe Öztürk" }, page.Shown.Select(s => s.FullName));
            Assert.Equal("1 of 10 students", page.Count.Text);

            page.Search.Value = "irem";
            Assert.Equal(new[] { "İrem Şener" }, page.Shown.Select(s => s.FullName));

            page.Search.Value = "";
            Assert.Equal(new[] { "All departments", "Software Engineering" }, page.Filter!.Items.Cast<string>());
            page.Filter.SelectedIndex = 1;
            Assert.Equal(10, page.Shown.Count);
            page.Search.Value = "nobody";
            Assert.Empty(page.Shown);
            Assert.Equal("No students match the search.", page.Grid.EmptyText);
        });
    }

    [Fact]
    public void Adding_a_student_validates_inline_and_reports_success_without_a_dialog()
    {
        Sta.Run(() =>
        {
            using var form = Open();
            form.Navigate(PageKey.Students);
            var page = form.Page<StudentsPage>();

            page.SaveEditor();                                         // empty form
            Assert.True(page.Errors.Visible);
            Assert.Equal("Student Number is required." + Environment.NewLine + "Full Name is required.", page.Errors.Text);
            Assert.Equal(10, page.Shown.Count);

            page.Inputs[0].Value = "20250101";                         // number of a demo student
            page.Inputs[1].Value = "New Person";
            page.SaveEditor();
            Assert.Equal("Student number 20250101 is already registered.", page.Errors.Text);

            page.Inputs[0].Value = "  20259999 ";
            page.SaveEditor();
            Assert.False(page.Errors.Visible);
            Assert.Equal(11, page.Shown.Count);
            Assert.Equal((MessageKind.Success, "Student New Person (20259999) was added."), (page.Toast.Kind, page.Toast.Message));
            Assert.Equal("New student", page.EditorTitle.Text);                // ready for the next one
            Assert.Empty(_dialogs.Messages);
        });
    }

    [Fact]
    public void Editing_and_deleting_a_student_asks_first_and_reports_the_attendance_that_goes_with_it()
    {
        Sta.Run(() =>
        {
            using var form = Open();
            form.Navigate(PageKey.Students);
            var page = form.Page<StudentsPage>();
            var ali = page.Shown.Single(s => s.FullName == "Ali Yılmaz");
            TestData.Record(ali.StudentID, 1, Day, AttendanceStatus.Absent);
            new AttendanceRepository().SaveAttendance(new() { TestData.Record(ali.StudentID, 1, Day, AttendanceStatus.Absent) });

            Assert.True(page.SelectForEditing(ali));
            Assert.Equal(("Edit student", "Ali Yılmaz", "Save changes"), (page.EditorTitle.Text, page.Inputs[1].Value, page.SaveButton.Text));
            page.Inputs[2].Value = "Computer Engineering";
            page.SaveEditor();
            Assert.Equal("Computer Engineering", new StudentRepository().GetAll().Single(s => s.StudentID == ali.StudentID).Department);
            Assert.Equal("Changes to Ali Yılmaz (20250101) were saved.", page.Toast.Message);

            _dialogs.Answer = false;
            page.DeleteSelected();
            Assert.Equal(10, new StudentRepository().GetAll().Count);
            Assert.Contains("has 1 attendance record.", _dialogs.Questions.Single().Message);

            _dialogs.Answer = true;
            page.DeleteSelected();
            Assert.Equal(9, new StudentRepository().GetAll().Count);
            Assert.Equal("Student Ali Yılmaz (20250101) was deleted.", page.Toast.Message);
            Assert.Equal("New student", page.EditorTitle.Text);
        });
    }

    [Fact]
    public void Unsaved_edits_keep_the_user_on_the_page_unless_they_choose_to_discard()
    {
        Sta.Run(() =>
        {
            using var form = Open();
            form.Navigate(PageKey.Students);
            var page = form.Page<StudentsPage>();
            page.Inputs[1].Value = "Half typed";
            Assert.True(page.IsDirty);

            _dialogs.Answer = false;
            Assert.False(form.Navigate(PageKey.Courses));
            Assert.Same(page, form.CurrentPage);
            Assert.Equal("Half typed", page.Inputs[1].Value);

            _dialogs.Answer = true;
            Assert.True(form.Navigate(PageKey.Courses));
            Assert.False(page.IsDirty);
            Assert.Equal(2, _dialogs.Questions.Count);
        });
    }

    // ---- courses and enrollments ------------------------------------------------------------

    [Fact]
    public void Manage_students_opens_the_enrollments_of_the_selected_course()
    {
        Sta.Run(() =>
        {
            using var form = Open();
            form.Navigate(PageKey.Courses);
            var courses = form.Page<CoursesPage>();
            var os = courses.Shown.Single(c => c.CourseCode == "OS302");
            Assert.False(courses.EnrollmentButton.Visible);
            courses.SelectForEditing(os);
            Assert.True(courses.EnrollmentButton.Visible);

            courses.EnrollmentButton.PerformClick();

            var enrollments = Assert.IsType<EnrollmentsPage>(form.CurrentPage);
            Assert.Equal("Operating Systems", ((Course)enrollments.Course.SelectedItem!).CourseName);
            Assert.Equal("10 of 10 students enrolled", enrollments.Count.Text);
        });
    }

    [Fact]
    public void Enrollment_changes_apply_to_the_shown_students_and_are_saved_together()
    {
        Sta.Run(() =>
        {
            using var form = Open();
            form.Navigate(PageKey.Enrollments);
            var page = form.Page<EnrollmentsPage>();
            int courseId = ((Course)page.Course.SelectedItem!).CourseID;
            Assert.False(page.SaveButton.Enabled);

            page.Search.Value = "ayşe";
            page.SetShown(false);                                   // only Ayşe is shown
            page.Search.Value = "";
            Assert.Equal("9 of 10 students enrolled", page.Count.Text);
            Assert.True(page.IsDirty && page.Unsaved.Visible && page.SaveButton.Enabled);

            Assert.True(page.ShowFilter.SelectValue(EnrollmentsPage.ShowNotEnrolled));
            Assert.Equal(new[] { "Ayşe Öztürk" }, page.Shown.Select(r => r.FullName));
            Assert.True(page.ShowFilter.SelectValue(EnrollmentsPage.ShowAll));

            page.Save();

            Assert.Equal(9, new EnrollmentRepository().GetEnrolledStudentIds(courseId).Count);
            Assert.False(page.IsDirty);
            Assert.StartsWith("Enrollments saved: 9 students take", page.Toast.Message);
        });
    }

    // ---- attendance -------------------------------------------------------------------------

    [Fact]
    public void Saving_attendance_shows_one_summary_for_all_notifications()
    {
        Sta.Run(() =>
        {
            using var form = Open();
            form.Navigate(PageKey.Attendance);
            var page = form.Page<AttendancePage>();
            page.Date.Value = Day;
            Assert.Equal(10, page.Shown.Count);                      // loaded without pressing a button
            Assert.StartsWith("New lesson", page.Info.Text);

            Select(page.Grid, 0, 1, 2, 3);
            page.MarkSelected(AttendanceStatus.Absent);
            Assert.Equal("6 present · 4 absent · 0 excused", page.Counts.Text);
            Assert.True(page.Unsaved.Visible);

            page.Save();

            var summary = Assert.Single(_dialogs.Summaries);           // one window, not one per student
            Assert.Equal((4, true, 4, 6, 4), (summary.Result.StudentsNotified, summary.Result.InstructorAlerted,
                summary.Absent, summary.Present, summary.Result.Notices.Select(n => n.StudentNumber).Distinct().Count()));
            Assert.Equal(10, _db.Scalar("SELECT COUNT(*) FROM Attendance;"));
            Assert.False(page.Unsaved.Visible);
            Assert.Contains("4 SMS messages and 1 instructor alert were sent (simulated).", page.Toast.Message);

            page.Save();                                                // nothing new: no second summary
            Assert.Single(_dialogs.Summaries);
            Assert.EndsWith("No notifications were needed.", page.Toast.Message);
        });
    }

    [Fact]
    public void Changing_the_course_with_unsaved_marks_asks_and_can_be_cancelled()
    {
        Sta.Run(() =>
        {
            using var form = Open();
            form.Navigate(PageKey.Attendance);
            var page = form.Page<AttendancePage>();
            var first = page.Course.SelectedItem;
            page.SetStatus(page.Sheet!.Entries.Take(1), AttendanceStatus.Excused);

            _dialogs.Answer = false;
            page.Course.SelectedIndex = 1;

            Assert.Same(first, page.Course.SelectedItem);                // selection put back
            Assert.Equal(AttendanceStatus.Excused, page.Sheet!.Entries[0].Status);
            Assert.True(page.IsDirty);

            _dialogs.Answer = true;
            page.Course.SelectedIndex = 1;
            Assert.False(page.IsDirty);
            Assert.All(page.Sheet!.Entries, e => Assert.Equal(AttendanceStatus.Present, e.Status));
        });
    }

    [Fact]
    public void Clicking_a_status_cycles_it_and_the_search_only_hides_rows()
    {
        Sta.Run(() =>
        {
            using var form = Open();
            form.Navigate(PageKey.Attendance);
            var page = form.Page<AttendancePage>();
            int status = page.Grid.Columns["Status"]!.Index;

            page.Search.Value = "kaan";
            var kaan = Assert.Single(page.Shown);
            page.Grid.CurrentCell = page.Grid.Rows[0].Cells[status];
            typeof(DataGridView).GetMethod("OnCellClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(page.Grid, new object[] { new DataGridViewCellEventArgs(status, 0) });
            Assert.Equal(AttendanceStatus.Absent, kaan.Status);

            page.Search.Value = "";
            Assert.Equal(10, page.Shown.Count);
            Assert.Equal("9 present · 1 absent · 0 excused", page.Counts.Text);
        });
    }

    [Fact]
    public void A_course_without_students_explains_what_to_do()
    {
        Sta.Run(() =>
        {
            new CourseRepository().Add(new Course { CourseCode = "AAA", CourseName = "Aaa Empty Course" });
            using var form = Open();
            form.Navigate(PageKey.Attendance);
            var page = form.Page<AttendancePage>();

            Assert.Equal("Aaa Empty Course", ((Course)page.Course.SelectedItem!).CourseName);   // first by name
            Assert.Equal("No students are enrolled in this course. Choose its students on the Enrollments page.", page.Info.Text);
            Assert.False(page.SaveButton.Enabled);
            Assert.All(page.MarkButtons, b => Assert.False(b.Enabled));
        });
    }

    // ---- history ----------------------------------------------------------------------------

    [Fact]
    public void History_can_be_filtered_by_date_range_status_and_student()
    {
        Sta.Run(() =>
        {
            var course = new CourseRepository().GetAll().Single(c => c.CourseCode == "OS302");
            var ids = new StudentRepository().GetAll().Select(s => s.StudentID).ToList();
            var repo = new AttendanceRepository();
            for (int week = 0; week < 3; week++)
                repo.SaveAttendance(ids.Select((id, i) => TestData.Record(id, course.CourseID, Day.AddDays(7 * week),
                    i == week ? AttendanceStatus.Absent : AttendanceStatus.Present)).ToList());

            using var form = Open();
            form.Navigate(PageKey.History, course.CourseID);
            var page = form.Page<HistoryPage>();
            Assert.Equal(30, page.Shown.Count);
            Assert.Equal("30 records in 3 lessons · 27 present · 3 absent · 0 excused", page.Count.Text);

            Assert.True(page.Status.SelectValue(AttendanceStatus.Absent));
            Assert.Equal(3, page.Shown.Count);

            page.UseFrom.Checked = true;
            page.From.Value = Day.AddDays(7);
            Assert.Equal(2, page.Shown.Count);
            page.UseTo.Checked = true;
            page.To.Value = Day.AddDays(7);
            Assert.Single(page.Shown);

            page.UseFrom.Checked = false;
            page.UseTo.Checked = false;
            page.Status.SelectedIndex = 0;
            page.Search.Value = "20250103";
            Assert.Equal(3, page.Shown.Count);
            Assert.All(page.Shown, i => Assert.Equal("Can Erdem", i.FullName));
        });
    }

    // ---- dialogs ----------------------------------------------------------------------------

    [Fact]
    public void Save_summary_window_lists_every_notification_in_one_table()
    {
        Sta.Run(() =>
        {
            var notices = new List<StudentAbsenceNotice>
            {
                new("1", AbsencePolicy.BuildStudentMessage(1), "Ali", 1),
                new("2", AbsencePolicy.BuildStudentMessage(4), "Banu", 4)
            };
            var result = new AttendanceSaveResult(5, new InstructorAlert("Math", Day, 3), notices);
            using var dialog = new SaveSummaryDialog(new SaveSummary("Math", Day, 2, 3, 0, result));
            dialog.CreateControl();
            dialog.Grid.CreateControl();

            Assert.Equal("2 SMS messages and 1 instructor alert were sent (simulated).", dialog.Headline.Text);
            Assert.Equal("Instructor alert: 3 students were absent from Math on Mon, 06 Apr 2026.", dialog.AlertLine.Text);
            Assert.Equal(2, ((List<StudentAbsenceNotice>)dialog.Grid.DataSource!).Count);
        });
    }

    [Fact]
    public void Confirmation_dialog_makes_cancel_the_default_answer()
    {
        Sta.Run(() =>
        {
            using var dialog = new MessageDialog(MessageKind.Warning, "Delete?", "Really?", "Delete student", "Cancel", destructive: true);
            dialog.CreateControl();
            var buttons = Sta.All<AppButton>(dialog).ToList();

            Assert.Equal("Cancel", ((AppButton)dialog.ActiveControl!).Text);
            Assert.Same(dialog.CancelButton, dialog.ActiveControl);
            Assert.Null(dialog.AcceptButton);                           // Enter does not delete by accident
            Assert.Equal(ButtonKind.Danger, buttons.Single(b => b.Text == "Delete student").Kind);
        });
    }
}

/// <summary>Pure presentation helpers: search matching and notification texts.</summary>
public class PresentationTextTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("   ", true)]
    [InlineData("ayse", true)]
    [InlineData("ÖZTÜRK", true)]
    [InlineData("ayşe 20250102", true)]       // every word must match some field
    [InlineData("ayşe 20250103", false)]
    [InlineData("xyz", false)]
    public void Search_matches_every_word_ignoring_case_and_accents(string? query, bool expected) =>
        Assert.Equal(expected, ListFilter.Matches(query, "20250102", "Ayşe Öztürk", null));

    [Theory]
    [InlineData("irem", "İrem Şener")]
    [InlineData("IŞIK", "Işık")]
    [InlineData("isik", "Işık")]
    [InlineData("cag", "Çağrı")]
    public void Turkish_letters_match_their_plain_forms(string query, string field) =>
        Assert.True(ListFilter.Matches(query, field));

    [Theory]
    [InlineData(0, false, "No notifications were needed.")]
    [InlineData(1, false, "1 SMS message was sent (simulated).")]
    [InlineData(3, false, "3 SMS messages were sent (simulated).")]
    [InlineData(0, true, "1 instructor alert was sent (simulated).")]
    [InlineData(2, true, "2 SMS messages and 1 instructor alert were sent (simulated).")]
    public void Headline_counts_the_notifications(int sms, bool alert, string expected)
    {
        var notices = Enumerable.Range(1, sms).Select(i => new StudentAbsenceNotice(i.ToString(), "m")).ToList();
        var result = new AttendanceSaveResult(5, alert ? new InstructorAlert("C", DateTime.Today, 3) : null, notices);

        Assert.Equal(expected, NotificationText.Headline(result));
    }

    [Fact]
    public void Texts_use_english_dates_on_any_computer()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");
            Assert.Equal("Thu, 01 Jan 2026", NotificationText.Date(new DateTime(2026, 1, 1)));
            Assert.Equal("70%", DashboardPage.Percent(0.7));
            Assert.Equal("66.7%", DashboardPage.Percent(2.0 / 3));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Status_badges_have_their_own_colours_in_both_themes()
    {
        foreach (var palette in new[] { Theme.Light, Theme.Dark })
        {
            var colours = AttendanceStatus.All.Select(s => StatusColors.Badge(s, palette)).ToList();
            Assert.Equal(3, colours.Distinct().Count());
            Assert.All(colours, c => Assert.NotEqual(c.Back, c.Fore));
        }
        Assert.Equal((Theme.Light.SurfaceAlt, Theme.Light.TextMuted), StatusColors.Badge("Unknown", Theme.Light));
    }

    [Fact]
    public void Dark_theme_text_is_readable_on_its_surfaces()
    {
        foreach (var p in new[] { Theme.Light, Theme.Dark })
        {
            Assert.True(Contrast(p.Text, p.Surface) >= 7, $"{p.Mode}: body text");
            Assert.True(Contrast(p.TextMuted, p.Surface) >= 4.5, $"{p.Mode}: muted text");
            Assert.True(Contrast(p.OnPrimary, p.Primary) >= 4.5, $"{p.Mode}: primary button");
            Assert.True(Contrast(p.AbsentFore, p.AbsentBack) >= 4.5, $"{p.Mode}: absent badge");
            Assert.True(Contrast(p.ExcusedFore, p.ExcusedBack) >= 4.5, $"{p.Mode}: excused badge");
            Assert.True(Contrast(p.PresentFore, p.PresentBack) >= 4.5, $"{p.Mode}: present badge");
        }
    }

    /// <summary>WCAG contrast ratio.</summary>
    private static double Contrast(Color a, Color b)
    {
        static double L(Color c)
        {
            static double Ch(int v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
            return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
        }
        double l1 = L(a), l2 = L(b);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }
}

public class BrandingAndChartTests
{
    [Fact]
    public void Tables_draw_lines_between_rows_but_not_between_columns()
    {
        // A status badge left anti-aliasing switched on, so the cells drawn after it got grey edges.
        Sta.Run(() =>
        {
            using var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-30000, -30000), ShowInTaskbar = false, Size = new Size(500, 300) };
            var grid = new AppGrid { StatusColumn = "Status" };
            grid.AddText("Code", "Code", "Code");
            grid.AddText("Name", "Name", "Name");
            grid.AddText("Status", "Status", "Status");
            grid.DataSource = Enumerable.Range(1, 4).Select(i => new { Code = "C" + i, Name = "Row " + i, Status = "Present" }).ToList();
            form.Controls.Add(grid);
            form.Show();
            Application.DoEvents();

            using var picture = new Bitmap(grid.Width, grid.Height);
            grid.DrawToBitmap(picture, new Rectangle(Point.Empty, grid.Size));
            for (int row = 0; row < 4; row++)
            {
                var cell = grid.GetCellDisplayRectangle(1, row, false);
                int middle = cell.Top + cell.Height / 2;
                int background = picture.GetPixel(cell.Left + 2, middle).ToArgb();
                foreach (int x in new[] { cell.Left, cell.Right - 1 })
                    Assert.True(picture.GetPixel(x, middle).ToArgb() == background, $"row {row}: a column line at x={x}");
                Assert.NotEqual(background, picture.GetPixel(cell.Left + 2, cell.Bottom - 1).ToArgb());     // the line under the row
            }
        });
    }

    [Fact]
    public void Dialogs_show_the_application_icon_in_their_title_bar()
    {
        Sta.Run(() =>
        {
            static byte[] Bytes(Icon icon) { using var s = new MemoryStream(); icon.Save(s); return s.ToArray(); }
            using var logo = Logo.LoadIcon()!;
            var result = new AttendanceSaveResult(1, null, new List<StudentAbsenceNotice>());
            using var summary = new SaveSummaryDialog(new SaveSummary("Math", new DateTime(2026, 4, 6), 1, 0, 0, result));
            using var message = new MessageDialog(MessageKind.Info, "Title", "Text", "OK", null);
            Assert.Equal(Bytes(logo), Bytes(summary.Icon!));
            Assert.Equal(Bytes(logo), Bytes(message.Icon!));
        });
    }

    [Fact]
    public void Program_icon_is_embedded_and_contains_the_usual_windows_sizes()
    {
        using var icon = Logo.LoadIcon();
        Assert.NotNull(icon);

        using var stream = new MemoryStream();
        Logo.WriteIcon(stream, 16, 32, 256);
        var bytes = stream.ToArray();
        Assert.Equal(new byte[] { 0, 0, 1, 0, 3, 0 }, bytes.Take(6).ToArray()); // icon header with 3 images
        Assert.Equal(16, bytes[6]);
        Assert.Equal(0, bytes[6 + 32]); // 256 is written as 0
        using var read = new Icon(new MemoryStream(bytes), new Size(32, 32));
        Assert.Equal(32, read.Width);
    }

    [Fact]
    public void Logo_is_drawn_on_a_transparent_background()
    {
        using var bmp = Logo.Render(64);
        Assert.Equal(0, bmp.GetPixel(0, 0).A);             // rounded corner
        Assert.Equal(255, bmp.GetPixel(32, 6).A);          // tile
        Assert.Equal(Color.White.ToArgb(), bmp.GetPixel(30, 47).ToArgb()); // calendar page
    }

    [Fact]
    public void Week_texts_are_english_and_explain_empty_weeks()
    {
        var culture = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");
            Assert.Equal("09 Mar", WeeklyChart.WeekLabel(new DateTime(2026, 3, 9)));
            Assert.Equal("Week of 09 Mar – 15 Mar 2026: 80% attendance · 8 present · 2 absent · 0 excused",
                WeeklyChart.WeekText(new WeeklyAttendance(new DateTime(2026, 3, 9), 8, 2, 0)));
            Assert.Equal("Week of 16 Mar – 22 Mar 2026: no lessons recorded",
                WeeklyChart.WeekText(new WeeklyAttendance(new DateTime(2026, 3, 16), 0, 0, 0)));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Wrapping_toolbar_height_follows_its_line_breaks()
    {
        using var bar = new FlowLayoutPanel { Width = 200, WrapContents = true, Padding = Padding.Empty };
        for (int i = 0; i < 3; i++) bar.Controls.Add(new Panel { Size = new Size(90, 20), Margin = new Padding(0, 0, 10, 5) });
        // 100 + 100 per line fits 200: two on the first line, one on the second.
        Assert.Equal(50, StudentsPage.WrappedHeight(bar));
        bar.Width = 400;
        Assert.Equal(25, StudentsPage.WrappedHeight(bar));
    }
}
