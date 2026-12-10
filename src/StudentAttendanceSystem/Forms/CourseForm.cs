using System;
using System.Windows.Forms;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    public class CourseForm : Form
    {
        private TextBox txtCode;
        private TextBox txtName;
        private TextBox txtInst;
        private Button btnAdd;
        private Button btnUpdate;
        private Button btnDelete;
        private Button btnEnrollment;
        private DataGridView grid;
        private readonly CourseService _service;
        private readonly EnrollmentService _enrollments;
        private int? _selectedId = null;
        private Course? _selectedCourse;

        public CourseForm(CourseService service, EnrollmentService enrollments)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _enrollments = enrollments ?? throw new ArgumentNullException(nameof(enrollments));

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

            btnEnrollment = new Button { Text = "Students...", Left = 440, Top = 12, Width = 110 };
            btnEnrollment.Click += BtnEnrollment_Click;

            grid = new DataGridView { Left = 10, Top = 140, Width = 660, Height = 200, ReadOnly = true, AutoGenerateColumns = true };
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.MultiSelect = false;
            grid.CellClick += Grid_CellClick;

            Controls.AddRange(new Control[] {
                lblCode, lblName, lblInst,
                txtCode, txtName, txtInst,
                btnAdd, btnUpdate, btnDelete, btnEnrollment,
                grid
            });

            LoadCourses();
        }

        private void LoadCourses()
        {
            grid.DataSource = _service.GetAll();
            if (grid.Columns["CourseID"] is DataGridViewColumn idColumn)
                idColumn.Visible = false;
        }

        /// <summary>Copies the text boxes into a Course; the service trims and validates.</summary>
        private Course ReadInputs() => new Course
        {
            CourseCode = txtCode.Text,
            CourseName = txtName.Text,
            InstructorName = txtInst.Text
        };

        /// <summary>Refreshes the list after a change (or when the record no longer exists).</summary>
        private void AfterChange(ServiceResult result)
        {
            if (result.Status == ResultStatus.ValidationFailed)
            {
                ResultDialogs.ShowProblem(result);   // keep the inputs so the user can fix them
                return;
            }

            ResultDialogs.ShowProblem(result);       // NotFound: tell the user, then refresh
            LoadCourses();
            ClearForm();
        }

        /// <summary>Clears the inputs and the selection so a deleted/old record can not be edited by mistake.</summary>
        private void ClearForm()
        {
            _selectedId = null;
            _selectedCourse = null;
            txtCode.Clear();
            txtName.Clear();
            txtInst.Clear();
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

            try
            {
                AfterChange(_service.Update(c));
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
                int attendanceCount = _service.CountAttendanceRecords(_selectedId.Value);
                if (!ResultDialogs.ConfirmDelete("course", attendanceCount))
                    return;

                AfterChange(_service.Delete(_selectedId.Value));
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
            _selectedCourse = course;
            txtCode.Text = course.CourseCode;
            txtName.Text = course.CourseName;
            txtInst.Text = course.InstructorName;
        }

        /// <summary>Opens the list of students who take the selected course.</summary>
        private void BtnEnrollment_Click(object? sender, EventArgs e)
        {
            if (_selectedCourse == null)
            {
                MessageBox.Show("Please select a course.");
                return;
            }

            try
            {
                using var form = new EnrollmentForm(_enrollments, _selectedCourse);
                form.ShowDialog(this);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error loading enrollments: " + ex.Message);
            }
        }
    }
}
