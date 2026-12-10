using System;
using System.Diagnostics.CodeAnalysis;
using System.Windows.Forms;

namespace StudentAttendanceSystem.Forms
{
    public class MainForm : Form
    {
        private Button btnStudents;
        private Button btnCourses;
        private Button btnAttendance;
        private Button btnHistory;
        private readonly FormFactory _forms;

        public MainForm(FormFactory forms)
        {
            _forms = forms ?? throw new ArgumentNullException(nameof(forms));
            InitializeCustomUI();
        }

        // Tells the compiler that this method assigns the button fields, so the constructor
        // leaves them non-null (fixes CS8618 without suppressing it).
        [MemberNotNull(nameof(btnStudents), nameof(btnCourses), nameof(btnAttendance), nameof(btnHistory))]
        private void InitializeCustomUI()
        {
            Text = "Student Attendance Management System";
            Width = 400;
            Height = 300;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;

            // STUDENT BUTTON
            btnStudents = new Button();
            btnStudents.Text = "Manage Students";
            btnStudents.Width = 200;
            btnStudents.Height = 40;
            btnStudents.Left = 100;
            btnStudents.Top = 30;
            btnStudents.Click += (s, e) => ShowDialogAndDispose(_forms.CreateStudentForm());
            Controls.Add(btnStudents);

            // COURSE BUTTON
            btnCourses = new Button();
            btnCourses.Text = "Manage Courses";
            btnCourses.Width = 200;
            btnCourses.Height = 40;
            btnCourses.Left = 100;
            btnCourses.Top = 80;
            btnCourses.Click += (s, e) => ShowDialogAndDispose(_forms.CreateCourseForm());
            Controls.Add(btnCourses);

            // ATTENDANCE BUTTON
            btnAttendance = new Button();
            btnAttendance.Text = "Take Attendance";
            btnAttendance.Width = 200;
            btnAttendance.Height = 40;
            btnAttendance.Left = 100;
            btnAttendance.Top = 130;
            btnAttendance.Click += (s, e) => ShowDialogAndDispose(_forms.CreateAttendanceForm());
            Controls.Add(btnAttendance);

            // HISTORY BUTTON
            btnHistory = new Button();
            btnHistory.Text = "Attendance History";
            btnHistory.Width = 200;
            btnHistory.Height = 40;
            btnHistory.Left = 100;
            btnHistory.Top = 180;
            btnHistory.Click += (s, e) => ShowDialogAndDispose(_forms.CreateHistoryForm());
            Controls.Add(btnHistory);
        }

        /// <summary>Shows a modal window and releases it afterwards (ShowDialog does not dispose).</summary>
        private void ShowDialogAndDispose(Form form)
        {
            using (form)
            {
                form.ShowDialog(this);
            }
        }
    }
}
