using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem
{
    public class AttendanceForm : Form
    {
        private ComboBox cmbCourse;
        private DateTimePicker dtpDate;
        private Button btnLoad;
        private Button btnSave;
        private DataGridView grid;
        private Label lblInfo;
        private readonly CourseRepository _courseRepo = new CourseRepository();
        private readonly StudentRepository _studentRepo = new StudentRepository();
        private readonly AttendanceRepository _attendanceRepo = new AttendanceRepository();
        private List<Student> _students = new List<Student>();
        private int? _loadedCourseId = null;

        // Course and date the grid was loaded for. Saving always uses these, never the
        // current selection, so a changed combobox/date can not send attendance to the wrong lesson.
        private DateTime? _loadedDate = null;
        private bool _isDirty;                 // grid has edits that are not saved yet
        private bool _suppressSelectionEvents; // true while we revert a cancelled selection
        private bool _dateDropDownOpen;
        private int _lastCourseIndex = -1;
        private DateTime _lastDate;

        private bool IsLoaded => _loadedCourseId != null && _loadedDate != null;

        public AttendanceForm()
        {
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

            var colId = new DataGridViewTextBoxColumn { HeaderText = "StudentID", DataPropertyName = "StudentID", Visible = false };
            var colNumber = new DataGridViewTextBoxColumn { HeaderText = "Number", DataPropertyName = "StudentNumber", Width = 120 };
            var colName = new DataGridViewTextBoxColumn { HeaderText = "Full Name", DataPropertyName = "FullName", Width = 250 };
            var colStatus = new DataGridViewComboBoxColumn
            {
                HeaderText = "Status",
                DataPropertyName = "Status",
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
            _loadedCourseId = null;
            _loadedDate = null;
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
            var courses = _courseRepo.GetAll();
            cmbCourse.DataSource = courses;
            cmbCourse.DisplayMember = "CourseName";
            cmbCourse.ValueMember = "CourseID";
        }

        private void BtnLoad_Click(object sender, EventArgs e)
        {
            if (cmbCourse.SelectedItem == null)
            {
                MessageBox.Show("Please select a course.");
                return;
            }

            if (!ConfirmDiscardChanges("reload the attendance"))
                return;

            int courseId = (int)cmbCourse.SelectedValue;
            DateTime date = dtpDate.Value.Date;
            _students = _studentRepo.GetAll();

            // Pre-fill statuses that were already saved for this course and day, so saving
            // again updates them instead of resetting everybody to "Present".
            var existing = _attendanceRepo.GetStatusesByCourseAndDate(courseId, date);

            var bindingList = _students.Select(s => new AttendanceRow
            {
                StudentID = s.StudentID,
                StudentNumber = s.StudentNumber,
                FullName = s.FullName,
                Status = existing.TryGetValue(s.StudentID, out var saved) ? saved : AttendanceStatus.Present
            }).ToList();

            grid.DataSource = bindingList;

            _loadedCourseId = courseId;
            _loadedDate = date;
            _lastCourseIndex = cmbCourse.SelectedIndex;
            _lastDate = date;
            _isDirty = false;

            lblInfo.Text = existing.Count > 0
                ? $"Saved attendance loaded ({existing.Count} record(s)). Saving will update it."
                : "";
        }

        private void BtnSave_Click(object sender, EventArgs e)
        {
            if (_loadedCourseId == null || _loadedDate == null)
            {
                MessageBox.Show("Please load students first.");
                return;
            }

            // Make sure an edit still in progress in the grid is included.
            grid.EndEdit();

            if (grid.DataSource is not System.Collections.IEnumerable data)
            {
                MessageBox.Show("No attendance data to save.");
                return;
            }

            var list = new List<AttendanceRecord>();
            foreach (var item in data)
            {
                if (item is AttendanceRow row)
                {
                    list.Add(new AttendanceRecord
                    {
                        StudentID = row.StudentID,
                        CourseID = _loadedCourseId.Value,
                        AttendanceDate = _loadedDate.Value,
                        Status = row.Status ?? AttendanceStatus.Present
                    });
                }
            }

            try
            {
                var changes = _attendanceRepo.SaveAttendance(list);

                // Notifications are based on what actually changed in the database:
                // saving the same attendance again does not repeat SMS or instructor alerts.
                int absentCount = AbsenceNotificationPlanner.AbsentCount(changes);

                if (AbsenceNotificationPlanner.ShouldAlertInstructor(changes))
                {
                    string[] events = new string[]
                    {
                    "University Career Fair",
                    "Guest Speaker Conference",


                    "Tech Workshop",
                    "Student Club Festival",
                    "International Student Day Event"
                    };

                    Random rnd = new Random();
                    string possibleEvent = events[rnd.Next(events.Length)];

                    MessageBox.Show(
                        $"Instructor Notification\n\n" +
                        $"Date: {_loadedDate.Value:dd.MM.yyyy}\n" +
                        $"Absent Students: {absentCount}\n\n" +
                        $"Possible reason:\n{possibleEvent}",
                        "Instructor Alert",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning
                    );
                }

                var studentsToNotify = AbsenceNotificationPlanner.StudentsToNotify(changes);
                if (studentsToNotify.Count > 0)
                {
                    // One query for all absence totals and the already-loaded student list
                    // (previously: two queries plus a full student reload per absent student).
                    var absenceCounts = _attendanceRepo.GetAbsenceCountsByCourse(_loadedCourseId.Value);
                    var studentsById = _students.ToDictionary(s => s.StudentID);

                    foreach (int studentId in studentsToNotify)
                    {
                        string studentNumber = studentsById.TryGetValue(studentId, out var student)
                            ? student.StudentNumber
                            : studentId.ToString();

                        int absences = absenceCounts.TryGetValue(studentId, out var n) ? n : 0;
                        string message = AbsencePolicy.BuildStudentMessage(absences);

                        MessageBox.Show(
                            $"Student Number: {studentNumber}\nMessage: {message}",
                            "SMS Notification",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information
                        );
                    }
                }

                _isDirty = false;
                lblInfo.Text = "";
                MessageBox.Show("Attendance saved.");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error saving attendance: " + ex.Message);
            }
        }

        private class AttendanceRow
        {
            public int StudentID { get; set; }
            public string StudentNumber { get; set; }
            public string FullName { get; set; }
            public string Status { get; set; }
        }
    }
}
