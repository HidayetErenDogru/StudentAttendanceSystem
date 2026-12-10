using System;
using System.Windows.Forms;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem
{
    public class CourseForm : Form
    {
        private TextBox txtCode;
        private TextBox txtName;
        private TextBox txtInst;
        private Button btnAdd;
        private Button btnUpdate;
        private Button btnDelete;
        private DataGridView grid;
        private readonly CourseRepository _repo = new CourseRepository();
        private int? _selectedId = null;

        public CourseForm()
        {
            Text = "Course Management";
            Width = 700;
            Height = 400;
            StartPosition = FormStartPosition.CenterParent;

            Label lblCode = new Label { Text = "Course Code", Left = 10, Top = 15, Width = 100 };
            Label lblName = new Label { Text = "Course Name", Left = 10, Top = 45, Width = 100 };
            Label lblInst = new Label { Text = "Instructor", Left = 10, Top = 75, Width = 100 };

            txtCode = new TextBox { Left = 120, Top = 12, Width = 200 };
            txtName = new TextBox { Left = 120, Top = 42, Width = 200 };
            txtInst = new TextBox { Left = 120, Top = 72, Width = 200 };

            btnAdd = new Button { Text = "Add", Left = 350, Top = 12, Width = 80 };
            btnUpdate = new Button { Text = "Update", Left = 350, Top = 42, Width = 80 };
            btnDelete = new Button { Text = "Delete", Left = 350, Top = 72, Width = 80 };

            btnAdd.Click += BtnAdd_Click;
            btnUpdate.Click += BtnUpdate_Click;
            btnDelete.Click += BtnDelete_Click;

            grid = new DataGridView { Left = 10, Top = 140, Width = 660, Height = 200, ReadOnly = true, AutoGenerateColumns = true };
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.MultiSelect = false;
            grid.CellClick += Grid_CellClick;

            Controls.AddRange(new Control[] {
                lblCode, lblName, lblInst,
                txtCode, txtName, txtInst,
                btnAdd, btnUpdate, btnDelete,
                grid
            });

            LoadCourses();
        }

        private void LoadCourses()
        {
            grid.DataSource = _repo.GetAll();
            if (grid.Columns["CourseID"] != null)
                grid.Columns["CourseID"].Visible = false;
        }

        private void BtnAdd_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtName.Text))
            {
                MessageBox.Show("Course Name is required.");
                return;
            }

            var c = new Course
            {
                CourseCode = txtCode.Text.Trim(),
                CourseName = txtName.Text.Trim(),
                InstructorName = txtInst.Text.Trim()
            };

            try
            {
                _repo.Add(c);
                LoadCourses();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error adding course: " + ex.Message);
            }
        }

        private void BtnUpdate_Click(object sender, EventArgs e)
        {
            if (_selectedId == null)
            {
                MessageBox.Show("Please select a course.");
                return;
            }

            var c = new Course
            {
                CourseID = _selectedId.Value,
                CourseCode = txtCode.Text.Trim(),
                CourseName = txtName.Text.Trim(),
                InstructorName = txtInst.Text.Trim()
            };

            try
            {
                _repo.Update(c);
                LoadCourses();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error updating course: " + ex.Message);
            }
        }

        private void BtnDelete_Click(object sender, EventArgs e)
        {
            if (_selectedId == null)
            {
                MessageBox.Show("Please select a course.");
                return;
            }

            try
            {
                int attendanceCount = _repo.CountAttendanceRecords(_selectedId.Value);
                string question = attendanceCount > 0
                    ? $"This course has {attendanceCount} attendance record(s).\n" +
                      "The course and all of these records will be permanently deleted.\n\nContinue?"
                    : "The course will be permanently deleted.\n\nContinue?";

                if (MessageBox.Show(question, "Confirm Delete", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;

                _repo.Delete(_selectedId.Value);
                LoadCourses();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error deleting course. No data was deleted.\n\n" + ex.Message);
            }
        }

        private void Grid_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var row = grid.Rows[e.RowIndex];

            _selectedId = (int)row.Cells["CourseID"].Value;
            txtCode.Text = row.Cells["CourseCode"].Value?.ToString();
            txtName.Text = row.Cells["CourseName"].Value?.ToString();
            txtInst.Text = row.Cells["InstructorName"].Value?.ToString();
        }
    }
}
