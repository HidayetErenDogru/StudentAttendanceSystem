using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>Start page: summary statistics computed from the records in the database.</summary>
    public sealed class DashboardPage : Page
    {
        private readonly DashboardService _service;

        public DashboardPage(DashboardService service, IUserDialogs dialogs)
            : base(PageKey.Dashboard, "Dashboard", "Overview of students, courses and attendance.", dialogs)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));

            var refresh = new AppButton("Refresh", ButtonKind.Secondary, Glyphs.Refresh);
            refresh.Click += (s, e) => LoadSummary();
            var take = new AppButton("Take attendance", ButtonKind.Primary, Glyphs.Attendance);
            take.Click += (s, e) => RequestNavigation(PageKey.Attendance);
            Actions.Controls.AddRange(new Control[] { refresh, take });

            Students = new StatCard("STUDENTS", Glyphs.Students, p => p.Primary);
            Courses = new StatCard("COURSES", Glyphs.Courses, p => p.Info);
            Rate = new StatCard("ATTENDANCE RATE", Glyphs.Attendance, p => p.Success);
            Absences = new StatCard("ABSENCES", Glyphs.Calendar, p => p.Danger);
            AtRisk = new StatCard("STUDENTS AT RISK", Glyphs.Warning, p => p.Warning);
            Failed = new StatCard("FAILED (ABSENCE)", Glyphs.Error, p => p.Danger);
            Sms = new StatCard("SMS SENT (SIMULATED)", Glyphs.Message, p => p.Info);
            Alerts = new StatCard("INSTRUCTOR ALERTS", Glyphs.Alert, p => p.Warning);

            var cards = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, RowCount = 2, Margin = new Padding(0) };
            for (int i = 0; i < 4; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            var all = new[] { Students, Courses, Rate, Absences, AtRisk, Failed, Sms, Alerts };
            for (int i = 0; i < all.Length; i++)
            {
                all[i].Dock = DockStyle.Fill;
                all[i].Margin = new Padding(i % 4 == 0 ? 0 : 8, i < 4 ? 0 : 8, i % 4 == 3 ? 0 : 8, 8);
                cards.Controls.Add(all[i], i % 4, i / 4);
            }

            CourseGrid = new AppGrid { RateColumn = "Rate", EmptyText = "No courses yet. Add courses on the Courses page." };
            CourseGrid.AddText("Code", "Code", nameof(CourseOverview.CourseCode), 14, 70);
            CourseGrid.AddText("Course", "Course", nameof(CourseOverview.CourseName), 34, 140);
            CourseGrid.AddText("Students", "Students", nameof(CourseOverview.EnrolledStudents), 12, 70, DataGridViewContentAlignment.MiddleCenter);
            CourseGrid.AddText("Lessons", "Lessons", nameof(CourseOverview.Lessons), 12, 70, DataGridViewContentAlignment.MiddleCenter);
            CourseGrid.AddText("Rate", "Attendance", nameof(CourseOverview.AttendanceRate), 28, 150);
            CourseGrid.AddText("AtRisk", "At risk", nameof(CourseOverview.StudentsAtRisk), 10, 60, DataGridViewContentAlignment.MiddleCenter);

            RiskGrid = new AppGrid { EmptyText = "No student is close to the absence limit." };
            RiskGrid.AddText("Student", "Student", nameof(StudentAtRisk.FullName), 34, 120);
            RiskGrid.AddText("Course", "Course", nameof(StudentAtRisk.CourseName), 30, 110);
            RiskGrid.AddText("Absences", "Absences", nameof(StudentAtRisk.Absences), 14, 70, DataGridViewContentAlignment.MiddleCenter);
            RiskGrid.AddText("Risk", "Status", nameof(StudentAtRisk.RiskText), 34, 140);
            RiskGrid.CellFormatting += (s, e) =>
            {
                if (e.RowIndex < 0 || e.CellStyle == null || RiskGrid.Columns[e.ColumnIndex].Name != "Risk") return;
                if (RiskGrid.Rows[e.RowIndex].DataBoundItem is StudentAtRisk r)
                {
                    var p = Theme.Current;
                    e.CellStyle.ForeColor = r.Risk == AbsenceRisk.OneLeft ? p.Text : r.Risk == AbsenceRisk.LastWarning ? p.Warning : p.Danger;
                    e.CellStyle.SelectionForeColor = e.CellStyle.ForeColor;
                    e.CellStyle.Font = r.Risk == AbsenceRisk.OneLeft ? Theme.Body : Theme.BodyBold;
                }
            };

            LessonGrid = new AppGrid { EmptyText = "No attendance has been saved yet." };
            var date = LessonGrid.AddText("Date", "Date", nameof(RecentLesson.Date), 34, 110);
            LessonGrid.AddText("Course", "Course", nameof(RecentLesson.CourseName), 36, 120);
            LessonGrid.AddText("Present", "Present", nameof(RecentLesson.Present), 10, 60, DataGridViewContentAlignment.MiddleCenter);
            LessonGrid.AddText("Absent", "Absent", nameof(RecentLesson.Absent), 10, 60, DataGridViewContentAlignment.MiddleCenter);
            LessonGrid.AddText("Excused", "Excused", nameof(RecentLesson.Excused), 10, 60, DataGridViewContentAlignment.MiddleCenter);
            LessonGrid.CellFormatting += (s, e) =>
            {
                if (e.ColumnIndex == date.Index && e.Value is DateTime d)
                {
                    e.Value = NotificationText.Date(d);
                    e.FormattingApplied = true;
                }
            };

            var lower = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0), Padding = new Padding(0, 8, 0, 0) };
            lower.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56));
            lower.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
            lower.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            lower.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            var courseCard = CardWith("Courses", CourseGrid);
            courseCard.Margin = new Padding(0, 0, 8, 0);
            lower.Controls.Add(courseCard, 0, 0);
            lower.SetRowSpan(courseCard, 2);
            var riskCard = CardWith("Students needing attention", RiskGrid);
            riskCard.Margin = new Padding(8, 0, 0, 8);
            lower.Controls.Add(riskCard, 1, 0);
            var lessonCard = CardWith("Recent lessons", LessonGrid);
            lessonCard.Margin = new Padding(8, 8, 0, 0);
            lower.Controls.Add(lessonCard, 1, 1);

            Body.Controls.Add(lower);
            Body.Controls.Add(cards);
        }

        public StatCard Students { get; }
        public StatCard Courses { get; }
        public StatCard Rate { get; }
        public StatCard Absences { get; }
        public StatCard AtRisk { get; }
        public StatCard Failed { get; }
        public StatCard Sms { get; }
        public StatCard Alerts { get; }
        public AppGrid CourseGrid { get; }
        public AppGrid RiskGrid { get; }
        public AppGrid LessonGrid { get; }
        public DashboardSummary? Summary { get; private set; }

        public override void OnNavigatedTo(object? argument) => LoadSummary();

        public void LoadSummary()
        {
            DashboardSummary? summary = null;
            if (!TryRun("Could not load the dashboard", "The statistics could not be read from the database.", () => summary = _service.GetSummary()))
                return;
            Summary = summary!;
            var t = summary!.Totals;

            Students.SetValue(t.Students.ToString(), $"{t.Enrollments} {NotificationText.Plural(t.Enrollments, "enrollment", "enrollments")} in all courses");
            Courses.SetValue(t.Courses.ToString(), $"{t.Lessons} {NotificationText.Plural(t.Lessons, "lesson", "lessons")} recorded");
            Rate.SetValue(summary.AttendanceRate is double r ? Percent(r) : "–",
                summary.Records == 0 ? "No attendance recorded yet" : $"{t.Present} present of {summary.Records} records");
            Absences.SetValue(t.Absent.ToString(), $"{t.Excused} excused {NotificationText.Plural(t.Excused, "absence", "absences")} not counted");
            AtRisk.SetValue(summary.StudentsAtRisk.ToString(), $"1 or no absences left in a course (limit {AbsencePolicy.MaxAllowedAbsences})");
            Failed.SetValue(summary.StudentsFailed.ToString(), $"More than {AbsencePolicy.MaxAllowedAbsences} absences in a course");
            Sms.SetValue(t.StudentNotifications.ToString(), "Absence messages to students");
            Alerts.SetValue(t.InstructorAlerts.ToString(), $"Lessons with {AbsenceNotificationPlanner.InstructorAlertThreshold} or more absences");

            CourseGrid.DataSource = summary.Courses.ToList();
            RiskGrid.DataSource = summary.AtRisk.ToList();
            LessonGrid.DataSource = summary.RecentLessons.ToList();
            foreach (var g in new[] { CourseGrid, RiskGrid, LessonGrid }) g.ClearSelection();
        }

        public static string Percent(double rate) => (rate * 100).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%";
    }
}
