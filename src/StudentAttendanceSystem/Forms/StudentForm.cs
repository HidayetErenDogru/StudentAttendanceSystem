using System;
using System.Windows.Forms;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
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
        private readonly StudentService _service;
        private int? _selectedId = null;

        public StudentForm(StudentService service)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));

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
            grid.DataSource = _service.GetAll();
            if (grid.Columns["StudentID"] is DataGridViewColumn idColumn)
                idColumn.Visible = false;
        }

        /// <summary>Copies the text boxes into a Student; the service trims and validates.</summary>
        private Student ReadInputs() => new Student
        {
            StudentNumber = txtNumber.Text,
            FullName = txtName.Text,
            Department = txtDept.Text,
            ClassLevel = txtClass.Text,
            PhoneNumber = txtPhone.Text
        };

        /// <summary>Refreshes the list after a change (or when the record no longer exists).</summary>
        private void AfterChange(ServiceResult result)
        {
            if (result.Status is ResultStatus.ValidationFailed or ResultStatus.Duplicate)
            {
                ResultDialogs.ShowProblem(result);   // keep the inputs so the user can fix them
                return;
            }

            ResultDialogs.ShowProblem(result);       // NotFound: tell the user, then refresh
            LoadStudents();
            ClearForm();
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
            try
            {
                AfterChange(_service.Add(ReadInputs()));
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

            try
            {
                AfterChange(_service.Update(s));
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
                int attendanceCount = _service.CountAttendanceRecords(_selectedId.Value);
                if (!ResultDialogs.ConfirmDelete("student", attendanceCount))
                    return;

                AfterChange(_service.Delete(_selectedId.Value));
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error deleting student. No data was deleted.\n\n" + ex.Message);
            }
        }

        private void Grid_CellClick(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;

            // Read the bound Student object instead of untyped cell values.
            if (grid.Rows[e.RowIndex].DataBoundItem is not Student student) return;

            _selectedId = student.StudentID;
            txtNumber.Text = student.StudentNumber;
            txtName.Text = student.FullName;
            txtDept.Text = student.Department;
            txtClass.Text = student.ClassLevel;
            txtPhone.Text = student.PhoneNumber;
        }
    }
}
