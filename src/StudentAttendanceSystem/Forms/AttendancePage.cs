using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using StudentAttendanceSystem.Localization;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>
    /// Take attendance for one lesson (course + day). The sheet loads as soon as a course and date
    /// are chosen; saving shows one summary of all notifications instead of a window per student.
    /// </summary>
    public sealed class AttendancePage : Page
    {
        private readonly CourseService _courses;
        private readonly AttendanceService _attendance;

        // The lesson the grid was loaded for. Saving always uses the sheet, never the current
        // selection, so a changed course or date can never send attendance to the wrong lesson.
        private AttendanceSheet? _sheet;
        private bool _isDirty;
        private bool _suppress;
        private bool _dateDropDownOpen;
        private int? _lastCourseId;
        private DateTime _lastDate;

        public AttendancePage(CourseService courses, AttendanceService attendance, IUserDialogs dialogs)
            : base(PageKey.Attendance, L.T("Take Attendance"), L.T("Choose a course and a date, mark each student, then save."), dialogs)
        {
            _courses = courses ?? throw new ArgumentNullException(nameof(courses));
            _attendance = attendance ?? throw new ArgumentNullException(nameof(attendance));

            Course = new AppComboBox { Width = 300, Margin = new Padding(0, 0, 16, 8), AccessibleName = L.T("Course") };
            Course.SelectedIndexChanged += Course_SelectedIndexChanged;
            Date = new DateTimePicker
            {
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "yyyy-MM-dd",
                Width = 150,
                Font = Theme.Body,
                Margin = new Padding(0, 4, 16, 8),
                AccessibleName = L.T("Date")
            };
            Date.Value = DateTime.Today;
            _lastDate = Date.Value.Date;
            Date.ValueChanged += Date_ValueChanged;
            Date.DropDown += (s, e) => _dateDropDownOpen = true;
            Date.CloseUp += (s, e) => { _dateDropDownOpen = false; Date_ValueChanged(s, e); };
            var today = new AppButton(L.T("Today"), ButtonKind.Ghost, Glyphs.Calendar);
            today.Click += (s, e) => Date.Value = DateTime.Today;

            Info = new TextLabel("", TextStyle.Muted, wrap: true) { Margin = new Padding(0, 0, 0, 8) };

            Search = new InputBox(L.T("Find a student"), Glyphs.Search) { Width = 240, Margin = new Padding(0, 0, 12, 8) };
            Search.Box.TextChanged += (s, e) => ApplyFilter();
            var markPresent = new AppButton(L.T("Present"), ButtonKind.Secondary) { AccessibleDescription = L.T("Mark the selected students present (P)") };
            markPresent.Click += (s, e) => MarkSelected(AttendanceStatus.Present);
            var markAbsent = new AppButton(L.T("Absent"), ButtonKind.Secondary) { AccessibleDescription = L.T("Mark the selected students absent (A)") };
            markAbsent.Click += (s, e) => MarkSelected(AttendanceStatus.Absent);
            var markExcused = new AppButton(L.T("Excused"), ButtonKind.Secondary) { AccessibleDescription = L.T("Mark the selected students excused (E)") };
            markExcused.Click += (s, e) => MarkSelected(AttendanceStatus.Excused);
            var allPresent = new AppButton(L.T("Everyone present"), ButtonKind.Ghost);
            allPresent.Click += (s, e) => MarkAllPresent();
            MarkButtons = new[] { markPresent, markAbsent, markExcused, allPresent };
            Counts = new TextLabel("", TextStyle.Strong) { Margin = new Padding(8, 9, 0, 8) };

            Grid = new AppGrid { MultiSelect = true, StatusColumn = "Status", EmptyText = L.T("Choose a course to load its students.") };
            Grid.AddText("Number", L.T("Number"), nameof(AttendanceEntry.StudentNumber), fit: true);
            Grid.AddText("FullName", L.T("Full name"), nameof(AttendanceEntry.FullName), 60, 140);
            Grid.AddText("Status", L.T("Status"), nameof(AttendanceEntry.Status), 40, 110);
            Grid.CellClick += Grid_CellClick;
            Grid.KeyDown += Grid_KeyDown;

            var hint = new TextLabel(L.T("Tip: click a status to change it, or select rows and press P, A or E."), TextStyle.Small) { Margin = new Padding(0, 8, 0, 0) };

            var content = new TableLayoutPanel { ColumnCount = 1, RowCount = 5 };

            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));     // the toolbars wrap instead of widening the page
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.Controls.Add(Toolbar(InlineLabel(L.T("Course")), Course, InlineLabel(L.T("Date")), Date, today), 0, 0);
            content.Controls.Add(Info, 0, 1);
            content.Controls.Add(Toolbar(Search, markPresent, markAbsent, markExcused, allPresent, Counts), 0, 2);
            content.Controls.Add(Grid, 0, 3);
            content.Controls.Add(hint, 0, 4);

            SaveButton = new AppButton(L.T("Save attendance"), ButtonKind.Primary, Glyphs.Save);
            SaveButton.Click += (s, e) => Save();
            Unsaved = new TextLabel(L.T("Unsaved changes"), TextStyle.Strong) { Colour = p => p.Warning, Margin = new Padding(0, 9, 12, 0), Visible = false };
            Actions.Controls.AddRange(new Control[] { Unsaved, SaveButton });

            Body.Controls.Add(CardWith(null, content));
            UpdateState();
        }

        public AppComboBox Course { get; }
        public DateTimePicker Date { get; }
        public TextLabel Info { get; }
        public InputBox Search { get; }
        public IReadOnlyList<AppButton> MarkButtons { get; }
        public TextLabel Counts { get; }
        public AppGrid Grid { get; }
        public AppButton SaveButton { get; }
        public TextLabel Unsaved { get; }

        public AttendanceSheet? Sheet => _sheet;
        public bool IsDirty => _isDirty;
        public IReadOnlyList<AttendanceEntry> Shown => (Grid.DataSource as List<AttendanceEntry>) ?? new List<AttendanceEntry>();

        // ---- navigation ------------------------------------------------------------------------

        /// <summary>Argument: a course ID to open.</summary>
        public override void OnNavigatedTo(object? argument)
        {
            int? wanted = argument as int? ?? _lastCourseId;
            List<Course> courses = new();
            if (!TryRun(L.T("Could not load the courses"), L.T("The course list could not be read from the database."), () => courses = _courses.GetAll()))
                return;

            _suppress = true;
            Course.DataSource = courses;
            Course.DisplayMember = nameof(Models.Course.CourseName);
            int index = wanted == null ? -1 : courses.FindIndex(c => c.CourseID == wanted);
            Course.SelectedIndex = index >= 0 ? index : courses.Count > 0 ? 0 : -1;
            _suppress = false;

            if (courses.Count == 0)
            {
                ClearSheet();
                Grid.EmptyText = L.T("There are no courses yet. Add a course on the Courses page first.");
                Info.Text = "";
                return;
            }
            LoadSheet();
        }

        public override bool CanLeave()
        {
            if (!_isDirty) return true;
            if (!ConfirmDiscard(L.T("this attendance sheet"))) return false;
            _isDirty = false;
            UpdateState();
            return true;
        }

        // ---- choosing the lesson ---------------------------------------------------------------

        private void Course_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (_suppress) return;
            var selected = (Course.SelectedItem as Course)?.CourseID;
            if (selected == _lastCourseId && _sheet != null) return;

            if (_isDirty && !ConfirmDiscard(L.T("this attendance sheet")))
            {
                _suppress = true;
                Course.SelectedIndex = (Course.DataSource as List<Course>)?.FindIndex(c => c.CourseID == _lastCourseId) ?? -1;
                _suppress = false;
                return;
            }
            LoadSheet();
        }

        private void Date_ValueChanged(object? sender, EventArgs e)
        {
            // While the calendar is open, wait for CloseUp so we ask only once.
            if (_suppress || _dateDropDownOpen || Date.Value.Date == _lastDate) return;

            if (_isDirty && !ConfirmDiscard(L.T("this attendance sheet")))
            {
                _suppress = true;
                Date.Value = _lastDate;
                _suppress = false;
                return;
            }
            LoadSheet();
        }

        /// <summary>Loads the lesson of the selected course and date (unsaved marks are dropped).</summary>
        public void LoadSheet()
        {
            if (Course.SelectedItem is not Course course)
            {
                ClearSheet();
                return;
            }

            AttendanceSheet? sheet = null;
            if (!TryRun(L.T("Could not load the attendance sheet"), L.T("The students of this course could not be read."), () => sheet = _attendance.LoadSheet(course, Date.Value.Date)))
            {
                ClearSheet();
                return;
            }

            _sheet = sheet;
            _lastCourseId = course.CourseID;
            _lastDate = sheet!.Date;
            _isDirty = false;

            Info.Text = sheet.Entries.Count == 0
                ? L.T("No students are enrolled in this course. Choose its students on the Enrollments page.")
                : sheet.SavedRecordCount > 0
                    ? L.F("Attendance for this lesson was already saved ({0}). Saving again updates it.", L.Plural(sheet.SavedRecordCount, "{0} record", "{0} records"))
                    : L.T("New lesson: every student starts as Present. Mark the absent and excused students, then save.");
            Info.Colour = sheet.Entries.Count == 0 ? p => p.Warning : null;
            Info.ApplyTheme(Theme.Current);
            Grid.EmptyText = sheet.Entries.Count == 0
                ? L.T("No students are enrolled in this course.")
                : L.T("No students match the search.");
            ApplyFilter();
        }

        private void ClearSheet()
        {
            _sheet = null;
            _isDirty = false;
            Grid.DataSource = null;
            Grid.EmptyText = L.T("Choose a course to load its students.");
            UpdateState();
        }

        private void ApplyFilter()
        {
            if (_sheet == null) { UpdateState(); return; }
            Grid.DataSource = _sheet.Entries.Where(e => ListFilter.Matches(Search.Value, e.StudentNumber, e.FullName)).ToList();
            Grid.ClearSelection();
            UpdateState();
        }

        private void UpdateState()
        {
            bool loaded = _sheet != null && _sheet.Entries.Count > 0;
            Counts.Text = loaded ? NotificationText.StatusCounts(_sheet!.Entries.Select(e => e.Status)) : "";
            foreach (var b in MarkButtons) b.Enabled = loaded;
            Search.Enabled = loaded;
            SaveButton.Enabled = loaded;
            Unsaved.Visible = _isDirty;
        }

        // ---- marking ---------------------------------------------------------------------------

        private static string Next(string? status) => status switch
        {
            AttendanceStatus.Present or null => AttendanceStatus.Absent,
            AttendanceStatus.Absent => AttendanceStatus.Excused,
            _ => AttendanceStatus.Present
        };

        private void Grid_CellClick(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || Grid.Columns[e.ColumnIndex].Name != "Status") return;
            var entry = Shown[e.RowIndex];
            SetStatus(new[] { entry }, Next(entry.Status));
        }

        private void Grid_KeyDown(object? sender, KeyEventArgs e)
        {
            string? status = e.KeyCode switch
            {
                Keys.P => AttendanceStatus.Present,
                Keys.A => AttendanceStatus.Absent,
                Keys.E => AttendanceStatus.Excused,
                _ => null
            };
            if (status != null && !e.Control && !e.Alt)
            {
                MarkSelected(status);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Space)
            {
                foreach (var entry in SelectedEntries()) SetStatus(new[] { entry }, Next(entry.Status));
                e.Handled = true;
            }
        }

        private List<AttendanceEntry> SelectedEntries()
        {
            var shown = Shown;
            var rows = Grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Index).ToList();
            if (rows.Count == 0 && Grid.CurrentRow != null) rows.Add(Grid.CurrentRow.Index);
            return rows.Where(i => i >= 0 && i < shown.Count).OrderBy(i => i).Select(i => shown[i]).ToList();
        }

        /// <summary>Marks the selected rows; tells the user when nothing is selected.</summary>
        public void MarkSelected(string status)
        {
            var entries = SelectedEntries();
            if (entries.Count == 0)
            {
                Notify(MessageKind.Info, L.T("Select one or more students in the list first."));
                return;
            }
            SetStatus(entries, status);
        }

        public void MarkAllPresent()
        {
            if (_sheet == null) return;
            SetStatus(_sheet.Entries, AttendanceStatus.Present);
        }

        public void SetStatus(IEnumerable<AttendanceEntry> entries, string status)
        {
            bool changed = false;
            foreach (var entry in entries)
            {
                if (entry.Status == status) continue;
                entry.Status = status;
                changed = true;
            }
            if (!changed) return;
            _isDirty = true;
            Grid.Invalidate();
            UpdateState();
        }

        // ---- saving ----------------------------------------------------------------------------

        public void Save()
        {
            if (_sheet == null) return;
            var sheet = _sheet;
            Grid.EndEdit();

            AttendanceSaveResult? result = null;
            if (!TryRun(L.T("Attendance could not be saved"), L.T("No attendance was saved for this lesson. Please try again."),
                    () => result = _attendance.Save(sheet)))
                return;

            _isDirty = false;
            var statuses = sheet.Entries.Select(e => e.Status ?? AttendanceStatus.Present).ToList();
            string lesson = L.F("{0} on {1}", sheet.Course.CourseName, NotificationText.Date(sheet.Date));
            Info.Text = L.F("Attendance for this lesson is saved ({0}). Saving again updates it.", L.Plural(sheet.Entries.Count, "{0} record", "{0} records"));
            Info.Colour = null;
            Info.ApplyTheme(Theme.Current);
            UpdateState();

            Notify(MessageKind.Success, L.F("Attendance saved for {0}.", lesson) + " " + NotificationText.Headline(result!));
            if (result!.HasNotifications)
            {
                Dialogs.ShowSaveSummary(new SaveSummary(sheet.Course.CourseName, sheet.Date,
                    statuses.Count(s => s == AttendanceStatus.Present),
                    statuses.Count(s => s == AttendanceStatus.Absent),
                    statuses.Count(s => s == AttendanceStatus.Excused),
                    result));
            }
        }
    }
}
