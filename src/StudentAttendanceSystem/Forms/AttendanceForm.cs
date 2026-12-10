using System;
using System.Windows.Forms;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    public class AttendanceForm : Form
    {
        private ComboBox cmbCourse;
        private DateTimePicker dtpDate;
        private Button btnLoad;
        private Button btnSave;
        private DataGridView grid;
        private Label lblInfo;
        private readonly CourseService _courses;
        private readonly AttendanceService _attendance;

        // The lesson (course + day) the grid was loaded for. Saving always uses the sheet,
        // never the current selection, so a changed combobox/date can not send attendance to the wrong lesson.
        private AttendanceSheet? _sheet;
        private bool _isDirty;                 // grid has edits that are not saved yet
        private bool _suppressSelectionEvents; // true while we revert a cancelled selection
        private bool _dateDropDownOpen;
        private int _lastCourseIndex = -1;
        private DateTime _lastDate;

        private bool IsLoaded => _sheet != null;

        public AttendanceForm(CourseService courses, AttendanceService attendance)
        {
            _courses = courses ?? throw new ArgumentNullException(nameof(courses));
            _attendance = attendance ?? throw new ArgumentNullException(nameof(attendance));

            Text = "Take Attendance";
            Width = 800;
            Height = 450;
            StartPosition = FormStartPosition.CenterParent;

            Label lblCourse = new Label { Text = "Course", Left = 10, Top = 15, Width = 60 };
            Label lblDate = new Label { Text = "Date", Left = 10, Top = 45, Width = 60 };

            cmbCourse = new ComboBox { Left = 80, Top = 12, Width = 250, DropDownStyle = ComboBoxStyle.DropDownList };
            dtpDate = new DateTimePicker { Left = 80, Top = 42, Width = 150, Format = DateTimePickerFormat.Short };

            btnLoad = new Button { Text = "Load Students", Left = 350, Top = 25, Width = 120 };
            btnSave = new Button { Text = "Save Attendance", Left = 480, Top = 25, Width = 140 };

            btnLoad.Click += BtnLoad_Click;
            btnSave.Click += BtnSave_Click;

            lblInfo = new Label { Left = 350, Top = 58, Width = 420, Height = 18, ForeColor = System.Drawing.Color.DarkBlue };

            grid = new DataGridView { Left = 10, Top = 80, Width = 760, Height = 320, AutoGenerateColumns = false };
            grid.AllowUserToAddRows = false;

            var colId = new DataGridViewTextBoxColumn { HeaderText = "StudentID", DataPropertyName = nameof(AttendanceEntry.StudentID), Visible = false };
            var colNumber = new DataGridViewTextBoxColumn { HeaderText = "Number", DataPropertyName = nameof(AttendanceEntry.StudentNumber), Width = 120 };
            var colName = new DataGridViewTextBoxColumn { HeaderText = "Full Name", DataPropertyName = nameof(AttendanceEntry.FullName), Width = 250 };
            var colStatus = new DataGridViewComboBoxColumn
            {
                HeaderText = "Status",
                DataPropertyName = nameof(AttendanceEntry.Status),
                Width = 120,
                DataSource = AttendanceStatus.All
            };

            grid.Columns.AddRange(colId, colNumber, colName, colStatus);

            Controls.AddRange(new Control[] { lblCourse, lblDate, cmbCourse, dtpDate, btnLoad, btnSave, lblInfo, grid });

            LoadCourses();

            _lastCourseIndex = cmbCourse.SelectedIndex;
            _lastDate = dtpDate.Value.Date;

            // Attach after LoadCourses so filling the combobox does not count as a user change.
            cmbCourse.SelectedIndexChanged += CmbCourse_SelectedIndexChanged;
            dtpDate.ValueChanged += DtpDate_ValueChanged;
            dtpDate.DropDown += (s, e) => _dateDropDownOpen = true;
            dtpDate.CloseUp += (s, e) => { _dateDropDownOpen = false; DtpDate_ValueChanged(s, e); };

            // Commit combobox edits immediately so CellValueChanged tracks unsaved changes.
            grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (grid.IsCurrentCellDirty)
                    grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            grid.CellValueChanged += (s, e) =>
            {
                if (e.RowIndex >= 0 && IsLoaded)
                    _isDirty = true;
            };

            FormClosing += AttendanceForm_FormClosing;
        }

        private bool ConfirmDiscardChanges(string action)
        {
            if (!_isDirty) return true;

            return MessageBox.Show(
                $"You have unsaved attendance changes.\n\nDiscard them and {action}?",
                "Unsaved Changes",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        /// <summary>Forgets the loaded lesson; the user must press "Load Students" again.</summary>
        private void ClearLoadedAttendance()
        {
            if (!IsLoaded) return;

            grid.DataSource = null;
            _sheet = null;
            _isDirty = false;
            lblInfo.Text = "Course or date changed. Click \"Load Students\" to continue.";
        }

        private void CmbCourse_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (_suppressSelectionEvents || cmbCourse.SelectedIndex == _lastCourseIndex)
                return;

            if (!ConfirmDiscardChanges("change the course"))
            {
                _suppressSelectionEvents = true;
                cmbCourse.SelectedIndex = _lastCourseIndex;
                _suppressSelectionEvents = false;
                return;
            }

            _lastCourseIndex = cmbCourse.SelectedIndex;
            ClearLoadedAttendance();
        }

        private void DtpDate_ValueChanged(object? sender, EventArgs e)
        {
            // While the calendar is open, wait for CloseUp so we ask only once.
            if (_suppressSelectionEvents || _dateDropDownOpen || dtpDate.Value.Date == _lastDate)
                return;

            if (!ConfirmDiscardChanges("change the date"))
            {
                _suppressSelectionEvents = true;
                dtpDate.Value = _lastDate;
                _suppressSelectionEvents = false;
                return;
            }

            _lastDate = dtpDate.Value.Date;
            ClearLoadedAttendance();
        }

        private void AttendanceForm_FormClosing(object? sender, FormClosingEventArgs e)
        {
            if (!ConfirmDiscardChanges("close the window"))
                e.Cancel = true;
        }

        private void LoadCourses()
        {
            cmbCourse.DataSource = _courses.GetAll();
            cmbCourse.DisplayMember = nameof(Course.CourseName);
            cmbCourse.ValueMember = nameof(Course.CourseID);
        }

        private void BtnLoad_Click(object? sender, EventArgs e)
        {
            if (cmbCourse.SelectedItem is not Course course)
            {
                MessageBox.Show("Please select a course.");
                return;
            }

            if (!ConfirmDiscardChanges("reload the attendance"))
                return;

            try
            {
                _sheet = _attendance.LoadSheet(course, dtpDate.Value.Date);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error loading students: " + ex.Message);
                return;
            }

            grid.DataSource = _sheet.Entries;

            _lastCourseIndex = cmbCourse.SelectedIndex;
            _lastDate = _sheet.Date;
            _isDirty = false;

            lblInfo.Text = _sheet.Entries.Count == 0
                ? "No students are enrolled in this course (Manage Courses > Students...)."
                : _sheet.SavedRecordCount > 0
                    ? $"Saved attendance loaded ({_sheet.SavedRecordCount} record(s)). Saving will update it."
                    : "";
        }

        private void BtnSave_Click(object? sender, EventArgs e)
        {
            if (_sheet == null)
            {
                MessageBox.Show("Please load students first.");
                return;
            }

            // Make sure an edit still in progress in the grid is included.
            grid.EndEdit();

            try
            {
                // The service saves, then sends the instructor alert and SMS notices if needed.
                _attendance.Save(_sheet);

                _isDirty = false;
                lblInfo.Text = "";
                MessageBox.Show("Attendance saved.");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error saving attendance: " + ex.Message);
            }
        }
    }
}
