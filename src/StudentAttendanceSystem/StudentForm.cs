using System;
using System.Windows.Forms;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem
{
    public class StudentForm : Form
    {
        private TextBox txtNumber;
        private TextBox txtName;
        private TextBox txtDept;
        private TextBox txtClass;
        private TextBox txtPhone;
        private Button btnAdd;
        private Button btnUpdate;
        private Button btnDelete;
        private DataGridView grid;
        private readonly StudentRepository _repo = new StudentRepository();
        private int? _selectedId = null;

        public StudentForm()
        {
            Text = "Student Management";
            Width = 700;
            Height = 400;
            StartPosition = FormStartPosition.CenterParent;

            Label lblNumber = new Label { Text = "Student Number", Left = 10, Top = 15, Width = 100 };
            Label lblName = new Label { Text = "Full Name", Left = 10, Top = 45, Width = 100 };
            Label lblDept = new Label { Text = "Department", Left = 10, Top = 75, Width = 100 };
            Label lblClass = new Label { Text = "Class Level", Left = 10, Top = 105, Width = 100 };
            Label lblPhone = new Label { Text = "Phone Number", Left = 10, Top = 135, Width = 100 };

            txtNumber = new TextBox { Left = 120, Top = 12, Width = 200 };
            txtName = new TextBox { Left = 120, Top = 42, Width = 200 };
            txtDept = new TextBox { Left = 120, Top = 72, Width = 200 };
            txtClass = new TextBox { Left = 120, Top = 102, Width = 200 };
            txtPhone = new TextBox { Left = 120, Top = 132, Width = 200 };

            btnAdd = new Button { Text = "Add", Left = 350, Top = 12, Width = 80 };
            btnUpdate = new Button { Text = "Update", Left = 350, Top = 42, Width = 80 };
            btnDelete = new Button { Text = "Delete", Left = 350, Top = 72, Width = 80 };

            btnAdd.Click += BtnAdd_Click;
            btnUpdate.Click += BtnUpdate_Click;
            btnDelete.Click += BtnDelete_Click;

            grid = new DataGridView { Left = 10, Top = 175, Width = 660, Height = 165, ReadOnly = true, AutoGenerateColumns = true };
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.MultiSelect = false;
            grid.CellClick += Grid_CellClick;

            Controls.AddRange(new Control[] {
                lblNumber, lblName, lblDept, lblClass, lblPhone,
                txtNumber, txtName, txtDept, txtClass, txtPhone,
                btnAdd, btnUpdate, btnDelete,
                grid
            });

            LoadStudents();
        }

        private void LoadStudents()
        {
            grid.DataSource = _repo.GetAll();
            if (grid.Columns["StudentID"] != null)
                grid.Columns["StudentID"].Visible = false;
        }

        /// <summary>Reads the text boxes; optional fields that are left empty become NULL.</summary>
        private Student ReadInputs() => new Student
        {
            StudentNumber = txtNumber.Text.Trim(),
            FullName = txtName.Text.Trim(),
            Department = InputValidator.TextOrNull(txtDept.Text),
            ClassLevel = InputValidator.TextOrNull(txtClass.Text),
            PhoneNumber = InputValidator.TextOrNull(txtPhone.Text)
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
            txtNumber.Clear();
            txtName.Clear();
            txtDept.Clear();
            txtClass.Clear();
            txtPhone.Clear();
            grid.ClearSelection();
        }

        private void BtnAdd_Click(object? sender, EventArgs e)
        {
            var s = ReadInputs();
            if (!ShowErrorsIfInvalid(InputValidator.ValidateStudent(s))) return;

            try
            {
                _repo.Add(s);
                LoadStudents();
                ClearForm();
            }
            catch (DuplicateStudentNumberException)
            {
                MessageBox.Show($"Student number {s.StudentNumber} is already registered.", "Duplicate Student Number",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error adding student: " + ex.Message);
            }
        }

        private void BtnUpdate_Click(object? sender, EventArgs e)
        {
            if (_selectedId == null)
            {
                MessageBox.Show("Please select a student.");
                return;
            }

            var s = ReadInputs();
            s.StudentID = _selectedId.Value;
            if (!ShowErrorsIfInvalid(InputValidator.ValidateStudent(s))) return;

            try
            {
                if (_repo.Update(s) == 0)
                    MessageBox.Show("This student no longer exists. The list has been refreshed.");

                LoadStudents();
                ClearForm();
            }
            catch (DuplicateStudentNumberException)
            {
                MessageBox.Show($"Student number {s.StudentNumber} belongs to another student.", "Duplicate Student Number",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error updating student: " + ex.Message);
            }
        }

        private void BtnDelete_Click(object? sender, EventArgs e)
        {
            if (_selectedId == null)
            {
                MessageBox.Show("Please select a student.");
                return;
            }

            try
            {
                int attendanceCount = _repo.CountAttendanceRecords(_selectedId.Value);
                string question = attendanceCount > 0
                    ? $"This student has {attendanceCount} attendance record(s).\n" +
                      "The student and all of these records will be permanently deleted.\n\nContinue?"
                    : "The student will be permanently deleted.\n\nContinue?";

                if (MessageBox.Show(question, "Confirm Delete", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;

                if (_repo.Delete(_selectedId.Value) == 0)
                    MessageBox.Show("This student no longer exists. The list has been refreshed.");

                LoadStudents();
                ClearForm();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error deleting student. No data was deleted.\n\n" + ex.Message);
            }
        }

        private void Grid_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var row = grid.Rows[e.RowIndex];

            _selectedId = (int)row.Cells["StudentID"].Value;
            txtNumber.Text = row.Cells["StudentNumber"].Value?.ToString();
            txtName.Text = row.Cells["FullName"].Value?.ToString();
            txtDept.Text = row.Cells["Department"].Value?.ToString();
            txtClass.Text = row.Cells["ClassLevel"].Value?.ToString();
            txtPhone.Text = row.Cells["PhoneNumber"].Value?.ToString();
        }
    }
}
