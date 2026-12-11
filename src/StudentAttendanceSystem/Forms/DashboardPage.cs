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
            AtRisk = new StatCard("AT RISK", Glyphs.Warning, p => p.Warning, compact: true);
            Failed = new StatCard("FAILED", Glyphs.Error, p => p.Danger, compact: true);
            Sms = new StatCard("SMS SIMULATED", Glyphs.Message, p => p.Info, compact: true);
            Alerts = new StatCard("ALERTS", Glyphs.Alert, p => p.Warning, compact: true);

            var cards = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, RowCount = 2, Margin = new Padding(0) };
            for (int i = 0; i < 4; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            var all = new[] { Students, Courses, Rate, Absences, AtRisk, Failed, Sms, Alerts };
            for (int i = 0; i < all.Length; i++)
            {
                all[i].Dock = DockStyle.Fill;
                all[i].Margin = new Padding(i % 4 == 0 ? 0 : 6, 0, i % 4 == 3 ? 0 : 6, 12);
                cards.Controls.Add(all[i], i % 4, i / 4);
            }
            CourseGrid = new AppGrid { RateColumn = "Rate", EmptyText = "No courses yet. Add courses on the Courses page." };
            CourseGrid.AddText("Code", "Code", nameof(CourseOverview.CourseCode), fit: true);
            CourseGrid.AddText("Course", "Course", nameof(CourseOverview.CourseName), 55, 120);
            CourseGrid.AddText("Students", "Students", nameof(CourseOverview.EnrolledStudents), align: DataGridViewContentAlignment.MiddleCenter, fit: true);
            CourseGrid.AddText("Lessons", "Lessons", nameof(CourseOverview.Lessons), align: DataGridViewContentAlignment.MiddleCenter, fit: true);
            CourseGrid.AddText("Rate", "Attendance", nameof(CourseOverview.AttendanceRate), 45, 140);
            CourseGrid.AddText("AtRisk", "At risk", nameof(CourseOverview.StudentsAtRisk), align: DataGridViewContentAlignment.MiddleCenter, fit: true);

            RiskGrid = new AppGrid { EmptyText = "No student is close to the absence limit." };
            RiskGrid.AddText("Student", "Student", nameof(StudentAtRisk.FullName), 40, 100);
            RiskGrid.AddText("Course", "Course", nameof(StudentAtRisk.CourseName), 35, 90);
            RiskGrid.AddText("Absences", "Absences", nameof(StudentAtRisk.Absences), align: DataGridViewContentAlignment.MiddleCenter, fit: true);
            RiskGrid.AddText("Risk", "Status", nameof(StudentAtRisk.RiskText), fit: true);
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
            var date = LessonGrid.AddText("Date", "Date", nameof(RecentLesson.Date), fit: true);
            LessonGrid.AddText("Course", "Course", nameof(RecentLesson.CourseName), 100, 100);
            LessonGrid.AddText("Present", "Present", nameof(RecentLesson.Present), align: DataGridViewContentAlignment.MiddleCenter, fit: true);
            LessonGrid.AddText("Absent", "Absent", nameof(RecentLesson.Absent), align: DataGridViewContentAlignment.MiddleCenter, fit: true);
            LessonGrid.AddText("Excused", "Excused", nameof(RecentLesson.Excused), align: DataGridViewContentAlignment.MiddleCenter, fit: true);
            LessonGrid.CellFormatting += (s, e) =>
            {
                if (e.ColumnIndex == date.Index && e.Value is DateTime d)
                {
                    e.Value = NotificationText.Date(d);
                    e.FormattingApplied = true;
                }
            };

            CourseGrid.FitRows = 12;
            RiskGrid.FitRows = 10;
            LessonGrid.FitRows = DashboardService.RecentLessonCount;

            // One scrolling column: the tables are full width, so no column is cut off on small
            // or scaled screens, and each table is as tall as its rows.
            PageScroll = new ScrollPanel { Dock = DockStyle.Fill };
            var stack = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Margin = new Padding(0), Padding = new Padding(0, 0, 4, 0) };
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            cards.Dock = DockStyle.Fill;
            stack.Controls.Add(cards);
            AttendanceChart = new WeeklyChart(WeeklyChartKind.AttendanceRate);
            AbsenceChart = new WeeklyChart(WeeklyChartKind.Absences);
            var charts = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
            charts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            charts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            var attendanceSection = Section("Weekly attendance", $"Share of records marked Present, last {DashboardService.WeekCount} weeks.", AttendanceChart);
            attendanceSection.Margin = new Padding(0, 4, 6, 12);
            var absenceSection = Section("Weekly absences", $"Absences per week, last {DashboardService.WeekCount} weeks. Excused absences do not count.", AbsenceChart);
            absenceSection.Margin = new Padding(6, 4, 0, 12);
            charts.Controls.Add(attendanceSection, 0, 0);
            charts.Controls.Add(absenceSection, 1, 0);
            stack.Controls.Add(charts);
            stack.Controls.Add(Section("Courses", "Attendance rate and students close to the absence limit, per course.", CourseGrid));
            stack.Controls.Add(Section("Students needing attention", $"Students with 1 or no absences left in a course, or past the limit of {AbsencePolicy.MaxAllowedAbsences}.", RiskGrid));
            stack.Controls.Add(Section("Recent lessons", "The last lessons with saved attendance.", LessonGrid));
            PageScroll.Controls.Add(stack);
            Body.Controls.Add(PageScroll);
        }

        public ScrollPanel PageScroll { get; }

        /// <summary>A card with a heading, a short explanation and a table that is as tall as its rows.</summary>
        private static Card Section(string heading, string description, Control content)
        {
            var card = new Card { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 12), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            var layout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Margin = new Padding(0) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.Controls.Add(new TextLabel(heading, TextStyle.Heading) { Margin = new Padding(0, 0, 0, 2) });
            layout.Controls.Add(new TextLabel(description, TextStyle.Muted, wrap: true) { Margin = new Padding(0, 0, 0, 8) });
            content.Dock = DockStyle.Top;
            content.Margin = new Padding(0);
            content.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            layout.Controls.Add(content);
            card.Controls.Add(layout);
            return card;
        }
        public StatCard Students { get; }
        public StatCard Courses { get; }
        public StatCard Rate { get; }
        public StatCard Absences { get; }
        public StatCard AtRisk { get; }
        public StatCard Failed { get; }
        public StatCard Sms { get; }
        public StatCard Alerts { get; }
        public WeeklyChart AttendanceChart { get; }
        public WeeklyChart AbsenceChart { get; }
        public AppGrid CourseGrid { get; }
        public AppGrid RiskGrid { get; }
        public AppGrid LessonGrid { get; }
        public DashboardSummary? Summary { get; private set; }

        public override void OnNavigatedTo(object? argument)
        {
            LoadSummary();
            PageScroll.ScrollToTop();
        }

        public void LoadSummary()
        {
            DashboardSummary? summary = null;
            if (!TryRun("Could not load the dashboard", "The statistics could not be read from the database.", () => summary = _service.GetSummary()))
                return;
            Summary = summary!;
            var t = summary!.Totals;

            Students.SetValue(t.Students.ToString(), $"{t.Enrollments} {NotificationText.Plural(t.Enrollments, "enrollment", "enrollments")} in {t.Courses} {NotificationText.Plural(t.Courses, "course", "courses")}");
            Courses.SetValue(t.Courses.ToString(), $"{t.Lessons} {NotificationText.Plural(t.Lessons, "lesson", "lessons")} recorded");
            Rate.SetValue(summary.AttendanceRate is double r ? Percent(r) : "–",
                summary.Records == 0 ? "No attendance recorded yet" : $"{t.Present} present of {summary.Records} records");
            Absences.SetValue(t.Absent.ToString(), $"{t.Excused} excused {NotificationText.Plural(t.Excused, "absence", "absences")} not counted");
            AtRisk.SetValue(summary.StudentsAtRisk.ToString(), $"1 or no absences left in a course (limit {AbsencePolicy.MaxAllowedAbsences})");
            Failed.SetValue(summary.StudentsFailed.ToString(), $"More than {AbsencePolicy.MaxAllowedAbsences} absences in a course");
            Sms.SetValue(t.StudentNotifications.ToString(), "Absence messages to students (simulated, no real SMS is sent)");
            Alerts.SetValue(t.InstructorAlerts.ToString(), $"Instructor alerts: lessons with {AbsenceNotificationPlanner.InstructorAlertThreshold} or more absences");

            CourseGrid.DataSource = summary.Courses.ToList();
            RiskGrid.DataSource = summary.AtRisk.ToList();
            LessonGrid.DataSource = summary.RecentLessons.ToList();
            AttendanceChart.SetWeeks(summary.Weeks);
            AbsenceChart.SetWeeks(summary.Weeks);
            foreach (var g in new[] { CourseGrid, RiskGrid, LessonGrid }) g.ClearSelection();
        }

        public static string Percent(double rate) => (rate * 100).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%";
    }
}
