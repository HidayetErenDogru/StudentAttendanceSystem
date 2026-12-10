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
        private int? _selectedCourseId = null;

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

            _selectedCourseId = (int)cmbCourse.SelectedValue;
            _students = _studentRepo.GetAll();

            // Pre-fill statuses that were already saved for this course and day, so saving
            // again updates them instead of resetting everybody to "Present".
            var existing = _attendanceRepo.GetStatusesByCourseAndDate(_selectedCourseId.Value, dtpDate.Value.Date);

            var bindingList = _students.Select(s => new AttendanceRow
            {
                StudentID = s.StudentID,
                StudentNumber = s.StudentNumber,
                FullName = s.FullName,
                Status = existing.TryGetValue(s.StudentID, out var saved) ? saved : "Present"
            }).ToList();

            grid.DataSource = bindingList;

            lblInfo.Text = existing.Count > 0
                ? $"Saved attendance loaded ({existing.Count} record(s)). Saving will update it."
                : "";
        }

        private void BtnSave_Click(object sender, EventArgs e)
        {
            if (_selectedCourseId == null)
            {
                MessageBox.Show("Please load students first.");
                return;
            }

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
                        CourseID = _selectedCourseId.Value,
                        AttendanceDate = dtpDate.Value.Date,
                        Status = row.Status ?? "Present"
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
                        $"Date: {dtpDate.Value:dd.MM.yyyy}\n" +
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
                    var absenceCounts = _attendanceRepo.GetAbsenceCountsByCourse(_selectedCourseId.Value);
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
