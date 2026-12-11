using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using StudentAttendanceSystem.Localization;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>One student in the enrollment table; the check box edits <see cref="Enrolled"/>.</summary>
    public sealed class EnrollmentRow
    {
        public EnrollmentRow(Student student, bool enrolled)
        {
            Student = student;
            Enrolled = enrolled;
        }

        public Student Student { get; }
        public bool Enrolled { get; set; }
        public string StudentNumber => Student.StudentNumber;
        public string FullName => Student.FullName;
        public string Department => Student.Department ?? "";
    }

    /// <summary>Choose which students take a course. Only enrolled students appear on its attendance sheet.</summary>
    public sealed class EnrollmentsPage : Page
    {
        public const string ShowAll = "All students";
        public const string ShowEnrolled = "Enrolled only";
        public const string ShowNotEnrolled = "Not enrolled only";

        private readonly EnrollmentService _service;
        private readonly CourseService _courses;
        private List<EnrollmentRow> _rows = new();
        private HashSet<int> _loaded = new();
        private int? _courseId;
        private bool _suppress;

        public EnrollmentsPage(EnrollmentService service, CourseService courses, IUserDialogs dialogs)
            : base(PageKey.Enrollments, L.T("Enrollments"), L.T("Choose the students who take each course. Only they appear on its attendance sheet."), dialogs)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _courses = courses ?? throw new ArgumentNullException(nameof(courses));

            Course = new AppComboBox { Width = 300, Margin = new Padding(0, 0, 16, 8), AccessibleName = L.T("Course") };
            Course.SelectedIndexChanged += Course_SelectedIndexChanged;
            Search = new InputBox(L.T("Search students"), Glyphs.Search) { Width = 260, Margin = new Padding(0, 0, 12, 8) };
            Search.Box.TextChanged += (s, e) => ApplyFilter();
            ShowFilter = new AppComboBox { Width = 180, Margin = new Padding(0, 0, 12, 8), AccessibleName = L.T("Show") };
            ShowFilter.Items.AddRange(new object[] { new Choice(ShowAll, L.T(ShowAll)), new Choice(ShowEnrolled, L.T(ShowEnrolled)), new Choice(ShowNotEnrolled, L.T(ShowNotEnrolled)) });
            ShowFilter.SelectedIndex = 0;
            ShowFilter.SelectedIndexChanged += (s, e) => ApplyFilter();

            Grid = new AppGrid { ReadOnly = false, EmptyText = "" };
            var check = new DataGridViewCheckBoxColumn
            {
                Name = "Enrolled",
                HeaderText = L.T("Enrolled"),
                DataPropertyName = nameof(EnrollmentRow.Enrolled),
                AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
            Grid.Columns.Add(check);
            Grid.AddText("Number", L.T("Number"), nameof(EnrollmentRow.StudentNumber), fit: true).ReadOnly = true;
            Grid.AddText("FullName", L.T("Full name"), nameof(EnrollmentRow.FullName), 38, 140).ReadOnly = true;
            Grid.AddText("Department", L.T("Department"), nameof(EnrollmentRow.Department), 30, 110).ReadOnly = true;
            Grid.MultiSelect = true;
            Grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (Grid.IsCurrentCellDirty) Grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            Grid.CellValueChanged += (s, e) => UpdateState();
            Grid.KeyDown += Grid_KeyDown;
            Grid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0 && e.ColumnIndex > 0) Toggle(new[] { e.RowIndex }); };

            var selectShown = new AppButton(L.T("Enroll all shown"), ButtonKind.Secondary);
            selectShown.Click += (s, e) => SetShown(true);
            var clearShown = new AppButton(L.T("Remove all shown"), ButtonKind.Secondary);
            clearShown.Click += (s, e) => SetShown(false);
            Count = new TextLabel("", TextStyle.Muted) { Margin = new Padding(8, 9, 0, 8) };

            var content = new TableLayoutPanel { ColumnCount = 1, RowCount = 3 };

            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));     // the toolbars wrap instead of widening the page
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            content.Controls.Add(Toolbar(InlineLabel(L.T("Course")), Course, Search, ShowFilter), 0, 0);
            content.Controls.Add(Toolbar(selectShown, clearShown, Count), 0, 1);
            content.Controls.Add(Grid, 0, 2);

            SaveButton = new AppButton(L.T("Save enrollments"), ButtonKind.Primary, Glyphs.Save);
            SaveButton.Click += (s, e) => Save();
            DiscardButton = new AppButton(L.T("Discard changes"), ButtonKind.Secondary);
            DiscardButton.Click += (s, e) => LoadCourse();
            Unsaved = new TextLabel(L.T("Unsaved changes"), TextStyle.Strong) { Colour = p => p.Warning, Margin = new Padding(0, 9, 12, 0), Visible = false };
            Actions.Controls.AddRange(new Control[] { Unsaved, DiscardButton, SaveButton });

            Body.Controls.Add(CardWith(null, content));
            UpdateState();
        }

        public AppComboBox Course { get; }
        public InputBox Search { get; }
        public AppComboBox ShowFilter { get; }
        public AppGrid Grid { get; }
        public TextLabel Count { get; }
        public TextLabel Unsaved { get; }
        public AppButton SaveButton { get; }
        public AppButton DiscardButton { get; }

        public IReadOnlyList<EnrollmentRow> Rows => _rows;
        public IReadOnlyList<EnrollmentRow> Shown => (Grid.DataSource as List<EnrollmentRow>) ?? new List<EnrollmentRow>();
        public bool IsDirty => _courseId != null && !_rows.Where(r => r.Enrolled).Select(r => r.Student.StudentID).ToHashSet().SetEquals(_loaded);

        public override void OnNavigatedTo(object? argument)
        {
            int? wanted = argument as int? ?? _courseId;
            List<Course> courses = new();
            if (!TryRun(L.T("Could not load the courses"), L.T("The course list could not be read from the database."), () => courses = _courses.GetAll()))
                return;

            _suppress = true;
            Course.DataSource = courses;
            Course.DisplayMember = nameof(Models.Course.CourseName);
            int index = wanted == null ? -1 : courses.FindIndex(c => c.CourseID == wanted);
            Course.SelectedIndex = index >= 0 ? index : courses.Count > 0 ? 0 : -1;
            _suppress = false;
            LoadCourse();
        }

        public override bool CanLeave()
        {
            if (!IsDirty) return true;
            if (!ConfirmDiscard(L.T("the enrollments"))) return false;
            LoadCourse();
            return true;
        }

        private void Course_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (_suppress) return;
            var selected = (Course.SelectedItem as Course)?.CourseID;
            if (selected == _courseId) return;
            if (IsDirty && !ConfirmDiscard(L.T("the enrollments")))
            {
                _suppress = true;
                int back = (Course.DataSource as List<Course>)?.FindIndex(c => c.CourseID == _courseId) ?? -1;
                Course.SelectedIndex = back;
                _suppress = false;
                return;
            }
            LoadCourse();
        }

        /// <summary>Loads the students of the selected course (forgetting unsaved ticks).</summary>
        private void LoadCourse()
        {
            _courseId = (Course.SelectedItem as Course)?.CourseID;
            _rows = new();
            _loaded = new();
            if (_courseId is int id)
            {
                TryRun(L.T("Could not load the enrollments"), L.T("The student list could not be read from the database."), () =>
                {
                    _rows = _service.GetOptions(id).Select(o => new EnrollmentRow(o.Student, o.Enrolled)).ToList();
                    _loaded = _rows.Where(r => r.Enrolled).Select(r => r.Student.StudentID).ToHashSet();
                });
            }
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            string show = ShowFilter.Selected as string ?? ShowAll;
            var shown = _rows
                .Where(r => show == ShowAll || (show == ShowEnrolled) == r.Enrolled)
                .Where(r => ListFilter.Matches(Search.Value, r.StudentNumber, r.FullName, r.Department))
                .ToList();
            Grid.DataSource = shown;
            Grid.ClearSelection();
            Grid.EmptyText = _courseId == null
                ? L.T("There are no courses yet. Add a course on the Courses page first.")
                : _rows.Count == 0
                    ? L.T("There are no students yet. Add students on the Students page first.")
                    : L.T("No students match the search.");
            UpdateState();
        }

        private void UpdateState()
        {
            int enrolled = _rows.Count(r => r.Enrolled);
            Count.Text = _courseId == null ? "" : L.F("{0} of {1} enrolled", enrolled, L.Plural(_rows.Count, "{0} student", "{0} students"));
            bool dirty = IsDirty;
            Unsaved.Visible = dirty;
            SaveButton.Enabled = dirty;
            DiscardButton.Enabled = dirty;
        }

        private void Grid_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space && Grid.CurrentCell?.ColumnIndex != 0)
            {
                Toggle(Grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Index));
                e.Handled = true;
            }
        }

        private void Toggle(IEnumerable<int> rowIndexes)
        {
            var shown = Shown;
            foreach (int i in rowIndexes.Where(i => i >= 0 && i < shown.Count))
                shown[i].Enrolled = !shown[i].Enrolled;
            Grid.Refresh();
            UpdateState();
        }

        /// <summary>Ticks or unticks every row the search and filter currently show.</summary>
        public void SetShown(bool enrolled)
        {
            foreach (var row in Shown) row.Enrolled = enrolled;
            Grid.Refresh();
            UpdateState();
        }

        public void Save()
        {
            if (_courseId is not int id) return;
            Grid.EndEdit();
            var ids = _rows.Where(r => r.Enrolled).Select(r => r.Student.StudentID).ToList();
            if (!TryRun(L.T("Enrollments could not be saved"), L.T("The enrollment list was not changed."), () => _service.Save(id, ids)))
                return;

            string course = (Course.SelectedItem as Course)?.CourseName ?? L.T("the course");
            LoadCourse();
            Notify(MessageKind.Success, L.F("Enrollments saved: {0}", L.F(ids.Count == 1 ? "{0} student takes {1}." : "{0} students take {1}.", ids.Count, course)));
        }
    }
}
