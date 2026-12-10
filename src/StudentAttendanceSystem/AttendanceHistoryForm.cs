using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Data;
using System.Data.SQLite;
using System.Drawing;

namespace StudentAttendanceSystem
{
    public class AttendanceHistoryForm : Form
    {
        private ComboBox cmbCourse;
        private DateTimePicker dtpDate;
        private CheckBox chkUseDate;
        private Button btnSearch;
        private DataGridView grid;

        private readonly CourseRepository _courseRepo = new CourseRepository();

        public AttendanceHistoryForm()
        {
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
            var courses = _courseRepo.GetAll();
            cmbCourse.DataSource = courses;
            cmbCourse.DisplayMember = "CourseName";
            cmbCourse.ValueMember = "CourseID";
        }

        private void BtnSearch_Click(object? sender, EventArgs e)
        {
            if (cmbCourse.SelectedItem == null)
            {
                MessageBox.Show("Please select a course.");
                return;
            }

            int courseId = (int)cmbCourse.SelectedValue;

            using var conn = Database.GetConnection();
            conn.Open();

            string sql = @"
SELECT 
    A.AttendanceID,
    S.StudentNumber,
    S.FullName,
    C.CourseName,
    A.AttendanceDate,
    A.Status
FROM Attendance A
JOIN Students S ON S.StudentID = A.StudentID
JOIN Courses C ON C.CourseID = A.CourseID
WHERE A.CourseID = @cid
";

            if (chkUseDate.Checked)
                sql += " AND A.AttendanceDate = @date";

            sql += " ORDER BY A.AttendanceDate DESC, S.FullName ASC";

            using var cmd = new SQLiteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@cid", courseId);

            if (chkUseDate.Checked)
                cmd.Parameters.AddWithValue("@date", dtpDate.Value.ToString("yyyy-MM-dd"));

            using var reader = cmd.ExecuteReader();

            var list = new List<dynamic>();
            while (reader.Read())
            {
                list.Add(new
                {
                    AttendanceID = reader.GetInt32(0),
                    StudentNumber = reader.GetString(1),
                    FullName = reader.GetString(2),
                    CourseName = reader.GetString(3),
                    AttendanceDate = reader.GetString(4),
                    Status = reader.GetString(5)
                });
            }

            grid.DataSource = list;
            if (grid.Columns["AttendanceID"] != null)
                grid.Columns["AttendanceID"].Visible = false;
        }

        private void GridCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0) return;

            grid.Rows[e.RowIndex].DefaultCellStyle.BackColor = Color.Red;
            grid.Rows[e.RowIndex].DefaultCellStyle.ForeColor = Color.White;
        }
    }
    }


