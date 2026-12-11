using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using StudentAttendanceSystem.Localization;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>Saved attendance of a course, filterable by date range, status and student.</summary>
    public sealed class HistoryPage : Page
    {
        public const string AllStatuses = "All statuses";

        private readonly CourseService _courses;
        private readonly AttendanceService _attendance;
        private List<AttendanceHistoryItem> _items = new();
        private bool _suppress;

        public HistoryPage(CourseService courses, AttendanceService attendance, IUserDialogs dialogs)
            : base(PageKey.History, L.T("Attendance History"), L.T("Saved attendance of each course. Filter by date, status or student."), dialogs)
        {
            _courses = courses ?? throw new ArgumentNullException(nameof(courses));
            _attendance = attendance ?? throw new ArgumentNullException(nameof(attendance));

            Course = new AppComboBox { Width = 300, Margin = new Padding(0, 0, 16, 8), AccessibleName = L.T("Course") };
            Course.SelectedIndexChanged += (s, e) => { if (!_suppress) LoadHistory(); };

            UseFrom = new CheckBox { Text = L.T("From"), AutoSize = true, Margin = new Padding(0, 8, 4, 8), Font = Theme.Body };
            From = DatePicker();
            UseTo = new CheckBox { Text = L.T("To"), AutoSize = true, Margin = new Padding(0, 8, 4, 8), Font = Theme.Body };
            To = DatePicker();
            UseFrom.CheckedChanged += (s, e) => { From.Enabled = UseFrom.Checked; ApplyFilter(); };
            UseTo.CheckedChanged += (s, e) => { To.Enabled = UseTo.Checked; ApplyFilter(); };
            From.ValueChanged += (s, e) => ApplyFilter();
            To.ValueChanged += (s, e) => ApplyFilter();

            Status = new AppComboBox { Width = 160, Margin = new Padding(0, 0, 16, 8), AccessibleName = L.T("Status") };
            Status.Items.Add(L.T(AllStatuses));
            foreach (var status in AttendanceStatus.All) Status.Items.Add(new Choice(status, L.T(status)));
            Status.SelectedIndex = 0;
            Status.SelectedIndexChanged += (s, e) => ApplyFilter();

            Search = new InputBox(L.T("Search student"), Glyphs.Search) { Width = 240, Margin = new Padding(0, 0, 12, 8) };
            Search.Box.TextChanged += (s, e) => ApplyFilter();
            var clear = new AppButton(L.T("Clear filters"), ButtonKind.Ghost);
            clear.Click += (s, e) => ClearFilters();
            Count = new TextLabel("", TextStyle.Strong) { Margin = new Padding(0, 0, 0, 8) };

            Grid = new AppGrid { StatusColumn = "Status", EmptyText = L.T("Choose a course to see its attendance.") };
            var date = Grid.AddText("Date", L.T("Date"), nameof(AttendanceHistoryItem.AttendanceDate), fit: true);
            Grid.AddText("Number", L.T("Number"), nameof(AttendanceHistoryItem.StudentNumber), fit: true);
            Grid.AddText("FullName", L.T("Full name"), nameof(AttendanceHistoryItem.FullName), 60, 140);
            Grid.AddText("Status", L.T("Status"), nameof(AttendanceHistoryItem.Status), 40, 110);
            Grid.CellFormatting += (s, e) =>
            {
                if (e.ColumnIndex == date.Index && e.Value is string iso
                    && DateTime.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                {
                    e.Value = NotificationText.Date(d);
                    e.FormattingApplied = true;
                }
            };

            var content = new TableLayoutPanel { ColumnCount = 1, RowCount = 4 };

            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));     // the toolbars wrap instead of widening the page
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            content.Controls.Add(Toolbar(InlineLabel(L.T("Course")), Course, UseFrom, From, UseTo, To), 0, 0);
            content.Controls.Add(Toolbar(Status, Search, clear), 0, 1);
            content.Controls.Add(Count, 0, 2);
            content.Controls.Add(Grid, 0, 3);

            var refresh = new AppButton(L.T("Refresh"), ButtonKind.Secondary, Glyphs.Refresh);
            refresh.Click += (s, e) => LoadHistory();
            Actions.Controls.Add(refresh);

            Body.Controls.Add(CardWith(null, content));
        }

        private static DateTimePicker DatePicker() => new()
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "yyyy-MM-dd",
            Width = 130,
            Font = Theme.Body,
            Enabled = false,
            Margin = new Padding(0, 4, 16, 8),
            Value = DateTime.Today
        };

        public AppComboBox Course { get; }
        public CheckBox UseFrom { get; }
        public DateTimePicker From { get; }
        public CheckBox UseTo { get; }
        public DateTimePicker To { get; }
        public AppComboBox Status { get; }
        public InputBox Search { get; }
        public TextLabel Count { get; }
        public AppGrid Grid { get; }

        public IReadOnlyList<AttendanceHistoryItem> Shown => (Grid.DataSource as List<AttendanceHistoryItem>) ?? new List<AttendanceHistoryItem>();

        /// <summary>Argument: a course ID to open.</summary>
        public override void OnNavigatedTo(object? argument)
        {
            int? wanted = argument as int? ?? (Course.SelectedItem as Course)?.CourseID;
            List<Course> courses = new();
            if (!TryRun(L.T("Could not load the courses"), L.T("The course list could not be read from the database."), () => courses = _courses.GetAll()))
                return;

            _suppress = true;
            Course.DataSource = courses;
            Course.DisplayMember = nameof(Models.Course.CourseName);
            int index = wanted == null ? -1 : courses.FindIndex(c => c.CourseID == wanted);
            Course.SelectedIndex = index >= 0 ? index : courses.Count > 0 ? 0 : -1;
            _suppress = false;
            LoadHistory();
        }

        private void LoadHistory()
        {
            _items = new();
            if (Course.SelectedItem is Course course)
            {
                TryRun(L.T("Could not load the attendance history"), L.T("The history could not be read from the database."),
                    () => _items = _attendance.GetHistory(course.CourseID, null));
                Grid.EmptyText = _items.Count == 0
                    ? L.T("No attendance has been saved for this course yet.")
                    : L.T("No records match the filters.");
            }
            else
            {
                Grid.EmptyText = L.T("There are no courses yet.");
            }
            ApplyFilter();
        }

        private void ClearFilters()
        {
            _suppress = true;
            UseFrom.Checked = false;
            UseTo.Checked = false;
            Status.SelectedIndex = 0;
            Search.Value = "";
            _suppress = false;
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            if (_suppress) return;
            string? from = UseFrom.Checked ? DbDateText(From.Value) : null;
            string? to = UseTo.Checked ? DbDateText(To.Value) : null;
            string? status = Status.SelectedIndex > 0 ? Status.Selected as string : null;

            var shown = _items
                .Where(i => from == null || string.CompareOrdinal(i.AttendanceDate, from) >= 0)
                .Where(i => to == null || string.CompareOrdinal(i.AttendanceDate, to) <= 0)
                .Where(i => status == null || i.Status == status)
                .Where(i => ListFilter.Matches(Search.Value, i.StudentNumber, i.FullName))
                .ToList();

            Grid.DataSource = shown;
            Grid.ClearSelection();
            int lessons = shown.Select(i => i.AttendanceDate).Distinct().Count();
            Count.Text = _items.Count == 0
                ? ""
                : L.F("{0} in {1}", L.Plural(shown.Count, "{0} record", "{0} records"), L.Plural(lessons, "{0} lesson", "{0} lessons")) + " · "
                  + NotificationText.StatusCounts(shown.Select(i => i.Status));
        }

        private static string DbDateText(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
