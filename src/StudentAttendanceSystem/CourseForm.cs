using System;
using System.Windows.Forms;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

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
            if (grid.Columns["CourseID"] is DataGridViewColumn idColumn)
                idColumn.Visible = false;
        }

        /// <summary>Reads the text boxes; optional fields that are left empty become NULL.</summary>
        private Course ReadInputs() => new Course
        {
            CourseCode = InputValidator.TextOrNull(txtCode.Text),
            CourseName = txtName.Text.Trim(),
            InstructorName = InputValidator.TextOrNull(txtInst.Text)
        };

        /// <summary>Shows validation errors; returns true when the input is valid.</summary>
        private static bool ShowErrorsIfInvalid(System.Collections.Generic.List<string> errors)
        {
            if (errors.Count == 0) return true;
            MessageBox.Show(string.Join("\n", errors), "Missing Information",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        /// <summary>Clears the inputs and the selection so a deleted/old record can not be edited by mistake.</summary>
        private void ClearForm()
        {
            _selectedId = null;
            txtCode.Clear();
            txtName.Clear();
            txtInst.Clear();
            grid.ClearSelection();
        }

        private void BtnAdd_Click(object? sender, EventArgs e)
        {
            var c = ReadInputs();
            if (!ShowErrorsIfInvalid(InputValidator.ValidateCourse(c))) return;

            try
            {
                _repo.Add(c);
                LoadCourses();
                ClearForm();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error adding course: " + ex.Message);
            }
        }

        private void BtnUpdate_Click(object? sender, EventArgs e)
        {
            if (_selectedId == null)
            {
                MessageBox.Show("Please select a course.");
                return;
            }

            var c = ReadInputs();
            c.CourseID = _selectedId.Value;
            if (!ShowErrorsIfInvalid(InputValidator.ValidateCourse(c))) return;

            try
            {
                if (_repo.Update(c) == 0)
                    MessageBox.Show("This course no longer exists. The list has been refreshed.");

                LoadCourses();
                ClearForm();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error updating course: " + ex.Message);
            }
        }

        private void BtnDelete_Click(object? sender, EventArgs e)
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

                if (_repo.Delete(_selectedId.Value) == 0)
                    MessageBox.Show("This course no longer exists. The list has been refreshed.");

                LoadCourses();
                ClearForm();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error deleting course. No data was deleted.\n\n" + ex.Message);
            }
        }

        private void Grid_CellClick(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;

            // Read the bound Course object instead of untyped cell values.
            if (grid.Rows[e.RowIndex].DataBoundItem is not Course course) return;

            _selectedId = course.CourseID;
            txtCode.Text = course.CourseCode;
            txtName.Text = course.CourseName;
            txtInst.Text = course.InstructorName;
        }
    }
}
