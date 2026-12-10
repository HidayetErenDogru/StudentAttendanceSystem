using System;
using System.Windows.Forms;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    public class AttendanceHistoryForm : Form
    {
        private ComboBox cmbCourse;
        private DateTimePicker dtpDate;
        private CheckBox chkUseDate;
        private Button btnSearch;
        private DataGridView grid;

        private readonly CourseService _courses;
        private readonly AttendanceService _attendance;

        public AttendanceHistoryForm(CourseService courses, AttendanceService attendance)
        {
            _courses = courses ?? throw new ArgumentNullException(nameof(courses));
            _attendance = attendance ?? throw new ArgumentNullException(nameof(attendance));

            Text = "Attendance History";
            Width = 800;
            Height = 450;
            StartPosition = FormStartPosition.CenterParent;

            Label lblCourse = new Label { Text = "Course", Left = 10, Top = 15, Width = 60 };
            cmbCourse = new ComboBox { Left = 80, Top = 12, Width = 250, DropDownStyle = ComboBoxStyle.DropDownList };

            chkUseDate = new CheckBox { Text = "Filter by Date", Left = 350, Top = 15, Width = 120 };
            dtpDate = new DateTimePicker { Left = 480, Top = 12, Width = 150, Format = DateTimePickerFormat.Short, Enabled = false };

            chkUseDate.CheckedChanged += (s, e) => dtpDate.Enabled = chkUseDate.Checked;

            btnSearch = new Button { Text = "Search", Left = 640, Top = 10, Width = 100 };
            btnSearch.Click += BtnSearch_Click;

            grid = new DataGridView
            {
                Left = 10,
                Top = 50,
                Width = 760,
                Height = 340,
                ReadOnly = true,
                AutoGenerateColumns = true
            };

            grid.CellFormatting += GridCellFormatting;

            Controls.AddRange(new Control[]
            {
                lblCourse, cmbCourse, chkUseDate, dtpDate, btnSearch, grid
            });

            LoadCourses();
        }

        private void LoadCourses()
        {
            var courses = _courses.GetAll();
            cmbCourse.DataSource = courses;
            cmbCourse.DisplayMember = "CourseName";
            cmbCourse.ValueMember = "CourseID";
        }

        private void BtnSearch_Click(object? sender, EventArgs e)
        {
            if (cmbCourse.SelectedValue is not int courseId)
            {
                MessageBox.Show("Please select a course.");
                return;
            }

            DateTime? date = chkUseDate.Checked ? dtpDate.Value.Date : null;

            try
            {
                grid.DataSource = _attendance.GetHistory(courseId, date);

                var idColumn = grid.Columns["AttendanceID"];
                if (idColumn != null)
                    idColumn.Visible = false;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error loading attendance history: " + ex.Message, "Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>Highlights only Absent (red) and Excused (amber) rows; Present keeps the default colors.</summary>
        private void GridCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.CellStyle == null) return;

            if (grid.Rows[e.RowIndex].DataBoundItem is not AttendanceHistoryItem item) return;

            var colors = StatusColors.For(item.Status);
            if (colors == null) return;

            e.CellStyle.BackColor = colors.Value.Back;
            e.CellStyle.ForeColor = colors.Value.Fore;
        }
    }
}

