using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using StudentAttendanceSystem.Localization;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>Start page: summary statistics computed from the records in the database.</summary>
    public sealed class DashboardPage : Page
    {
        private readonly DashboardService _service;

        public DashboardPage(DashboardService service, IUserDialogs dialogs)
            : base(PageKey.Dashboard, L.T("Dashboard"), L.T("Overview of students, courses and attendance."), dialogs)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));

            var refresh = new AppButton(L.T("Refresh"), ButtonKind.Secondary, Glyphs.Refresh);
            refresh.Click += (s, e) => LoadSummary();
            var take = new AppButton(L.T("Take attendance"), ButtonKind.Primary, Glyphs.Attendance);
            take.Click += (s, e) => RequestNavigation(PageKey.Attendance);
            Actions.Controls.AddRange(new Control[] { refresh, take });

            Students = new StatCard(Caption(L.T("Students")), Glyphs.Students, p => p.Primary);
            Courses = new StatCard(Caption(L.T("Courses")), Glyphs.Courses, p => p.Info);
            Rate = new StatCard(Caption(L.T("Attendance rate")), Glyphs.Attendance, p => p.Success);
            Absences = new StatCard(Caption(L.T("Absences")), Glyphs.Calendar, p => p.Danger);
            AtRisk = new StatCard(Caption(L.T("At risk")), Glyphs.Warning, p => p.Warning, compact: true);
            Failed = new StatCard(Caption(L.T("Failed", "course result")), Glyphs.Error, p => p.Danger, compact: true);
            Sms = new StatCard(Caption(L.T("SMS simulated")), Glyphs.Message, p => p.Info, compact: true);
            Alerts = new StatCard(Caption(L.T("Alerts")), Glyphs.Alert, p => p.Warning, compact: true);

            var cards = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, RowCount = 2, Margin = new Padding(0) };
            for (int i = 0; i < 4; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            var all = new[] { Students, Courses, Rate, Absences, AtRisk, Failed, Sms, Alerts };
            for (int i = 0; i < all.Length; i++)
            {
                all[i].Dock = DockStyle.Fill;
                all[i].Margin = new Padding(i % 4 == 0 ? 0 : 6, 0, i % 4 == 3 ? 0 : 6, 12);
                cards.Controls.Add(all[i], i % 4, i / 4);
            }
            CourseGrid = new AppGrid { RateColumn = "Rate", EmptyText = L.T("No courses yet. Add courses on the Courses page.") };
            CourseGrid.AddText("Code", L.T("Code"), nameof(CourseOverview.CourseCode), fit: true);
            CourseGrid.AddText("Course", L.T("Course"), nameof(CourseOverview.CourseName), 55, 120);
            CourseGrid.AddText("Students", L.T("Students"), nameof(CourseOverview.EnrolledStudents), align: DataGridViewContentAlignment.MiddleCenter, fit: true);
            CourseGrid.AddText("Lessons", L.T("Lessons"), nameof(CourseOverview.Lessons), align: DataGridViewContentAlignment.MiddleCenter, fit: true);
            CourseGrid.AddText("Rate", L.T("Attendance"), nameof(CourseOverview.AttendanceRate), 45, 140);
            CourseGrid.AddText("AtRisk", L.T("At risk"), nameof(CourseOverview.StudentsAtRisk), align: DataGridViewContentAlignment.MiddleCenter, fit: true);

            RiskGrid = new AppGrid { EmptyText = L.T("No student is close to the absence limit.") };
            RiskGrid.AddText("Student", L.T("Student"), nameof(StudentAtRisk.FullName), 40, 100);
            RiskGrid.AddText("Course", L.T("Course"), nameof(StudentAtRisk.CourseName), 35, 90);
            RiskGrid.AddText("Absences", L.T("Absences"), nameof(StudentAtRisk.Absences), align: DataGridViewContentAlignment.MiddleCenter, fit: true);
            RiskGrid.AddText("Risk", L.T("Status"), nameof(StudentAtRisk.RiskText), fit: true);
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

            LessonGrid = new AppGrid { EmptyText = L.T("No attendance has been saved yet.") };
            var date = LessonGrid.AddText("Date", L.T("Date"), nameof(RecentLesson.Date), fit: true);
            LessonGrid.AddText("Course", L.T("Course"), nameof(RecentLesson.CourseName), 100, 100);
            LessonGrid.AddText("Present", L.T("Present"), nameof(RecentLesson.Present), align: DataGridViewContentAlignment.MiddleCenter, fit: true);
            LessonGrid.AddText("Absent", L.T("Absent"), nameof(RecentLesson.Absent), align: DataGridViewContentAlignment.MiddleCenter, fit: true);
            LessonGrid.AddText("Excused", L.T("Excused"), nameof(RecentLesson.Excused), align: DataGridViewContentAlignment.MiddleCenter, fit: true);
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
            var attendanceSection = Section(L.T("Weekly attendance"), L.F("Share of records marked Present, last {0} weeks.", DashboardService.WeekCount), AttendanceChart);
            attendanceSection.Margin = new Padding(0, 4, 6, 12);
            var absenceSection = Section(L.T("Weekly absences"), L.F("Absences per week, last {0} weeks. Excused absences do not count.", DashboardService.WeekCount), AbsenceChart);
            absenceSection.Margin = new Padding(6, 4, 0, 12);
            charts.Controls.Add(attendanceSection, 0, 0);
            charts.Controls.Add(absenceSection, 1, 0);
            stack.Controls.Add(charts);
            stack.Controls.Add(Section(L.T("Courses"), L.T("Attendance rate and students close to the absence limit, per course."), CourseGrid));
            stack.Controls.Add(Section(L.T("Students needing attention"), L.F("Students with 1 or no absences left in a course, or past the limit of {0}.", AbsencePolicy.MaxAllowedAbsences), RiskGrid));
            stack.Controls.Add(Section(L.T("Recent lessons"), L.T("The last lessons with saved attendance."), LessonGrid));
            PageScroll.Controls.Add(stack);
            Body.Controls.Add(PageScroll);
        }

        public ScrollPanel PageScroll { get; }

        /// <summary>A card with a heading, a short explanation and a table that is as tall as its rows.</summary>
        /// <summary>A card caption in the capitals of the language ("ÖĞRENCİLER", not "ÖĞRENCILER").</summary>
        private static string Caption(string text) => text.ToUpper(L.Culture);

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
            if (!TryRun(L.T("Could not load the dashboard"), L.T("The statistics could not be read from the database."), () => summary = _service.GetSummary()))
                return;
            Summary = summary!;
            var t = summary!.Totals;

            Students.SetValue(t.Students.ToString(), L.F("{0} in {1}", L.Plural(t.Enrollments, "{0} enrollment", "{0} enrollments"), L.Plural(t.Courses, "{0} course", "{0} courses")));
            Courses.SetValue(t.Courses.ToString(), L.Plural(t.Lessons, "{0} lesson recorded", "{0} lessons recorded"));
            Rate.SetValue(summary.AttendanceRate is double r ? Percent(r) : "–",
                summary.Records == 0 ? L.T("No attendance recorded yet") : L.F("{0} present of {1} records", t.Present, summary.Records));
            Absences.SetValue(t.Absent.ToString(), L.Plural(t.Excused, "{0} excused absence not counted", "{0} excused absences not counted"));
            AtRisk.SetValue(summary.StudentsAtRisk.ToString(), L.F("1 or no absences left in a course (limit {0})", AbsencePolicy.MaxAllowedAbsences));
            Failed.SetValue(summary.StudentsFailed.ToString(), L.F("More than {0} absences in a course", AbsencePolicy.MaxAllowedAbsences));
            Sms.SetValue(t.StudentNotifications.ToString(), L.T("Absence messages to students (simulated, no real SMS is sent)"));
            Alerts.SetValue(t.InstructorAlerts.ToString(), L.F("Instructor alerts: lessons with {0} or more absences", AbsenceNotificationPlanner.InstructorAlertThreshold));

            CourseGrid.DataSource = summary.Courses.ToList();
            RiskGrid.DataSource = summary.AtRisk.ToList();
            LessonGrid.DataSource = summary.RecentLessons.ToList();
            AttendanceChart.SetWeeks(summary.Weeks);
            AbsenceChart.SetWeeks(summary.Weeks);
            foreach (var g in new[] { CourseGrid, RiskGrid, LessonGrid }) g.ClearSelection();
        }

        public static string Percent(double rate) => L.Percent(rate);
    }
}
