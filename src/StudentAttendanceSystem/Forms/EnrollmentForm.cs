using System;
using System.Linq;
using System.Windows.Forms;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>Lets the user tick the students who take one course.</summary>
    public class EnrollmentForm : Form
    {
        private readonly EnrollmentService _service;
        private readonly Course _course;
        private readonly CheckedListBox lstStudents;
        private readonly Label lblCount;

        public EnrollmentForm(EnrollmentService service, Course course)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _course = course ?? throw new ArgumentNullException(nameof(course));

            Text = $"Enrolled Students - {course.CourseName}";
            Width = 460;
            Height = 480;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;

            var lblHelp = new Label
            {
                Text = "Tick the students who take this course. Only they appear on its attendance sheet.",
                Left = 10, Top = 10, Width = 420, Height = 32
            };

            lstStudents = new CheckedListBox { Left = 10, Top = 45, Width = 420, Height = 300, CheckOnClick = true };

            lblCount = new Label { Left = 10, Top = 352, Width = 420, Height = 18 };

            var btnAll = new Button { Text = "Select All", Left = 10, Top = 378, Width = 100 };
            var btnNone = new Button { Text = "Clear All", Left = 115, Top = 378, Width = 100 };
            var btnSave = new Button { Text = "Save", Left = 250, Top = 378, Width = 85 };
            var btnCancel = new Button { Text = "Cancel", Left = 345, Top = 378, Width = 85, DialogResult = DialogResult.Cancel };

            btnAll.Click += (s, e) => SetAll(true);
            btnNone.Click += (s, e) => SetAll(false);
            btnSave.Click += BtnSave_Click;

            AcceptButton = btnSave;
            CancelButton = btnCancel;

            Controls.AddRange(new Control[] { lblHelp, lstStudents, lblCount, btnAll, btnNone, btnSave, btnCancel });

            LoadOptions();

            // ItemCheck fires before the change is applied, so count with the new value.
            lstStudents.ItemCheck += (s, e) =>
            {
                int delta = e.NewValue == e.CurrentValue ? 0 : e.NewValue == CheckState.Checked ? 1 : -1;
                UpdateCount(lstStudents.CheckedItems.Count + delta);
            };
        }

        private void LoadOptions()
        {
            lstStudents.Items.Clear();
            foreach (var option in _service.GetOptions(_course.CourseID))
                lstStudents.Items.Add(option, option.Enrolled);
            UpdateCount(lstStudents.CheckedItems.Count);
        }

        private void SetAll(bool enrolled)
        {
            for (int i = 0; i < lstStudents.Items.Count; i++)
                lstStudents.SetItemChecked(i, enrolled);
        }

        private void UpdateCount(int checkedCount) =>
            lblCount.Text = $"{checkedCount} of {lstStudents.Items.Count} student(s) enrolled";

        private void BtnSave_Click(object? sender, EventArgs e)
        {
            var ids = lstStudents.CheckedItems.OfType<EnrollmentOption>().Select(o => o.Student.StudentID);

            try
            {
                _service.Save(_course.CourseID, ids);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error saving enrollments: " + ex.Message);
            }
        }
    }
}
