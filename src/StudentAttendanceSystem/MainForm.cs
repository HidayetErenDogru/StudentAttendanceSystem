using System;
using System.Windows.Forms;

namespace StudentAttendanceSystem
{
    public class MainForm : Form
    {
        private Button btnStudents;
        private Button btnCourses;
        private Button btnAttendance;
        private Button btnHistory;

        public MainForm()
        {
            InitializeCustomUI();
        }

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
            btnStudents.Click += (s, e) => new StudentForm().ShowDialog();
            Controls.Add(btnStudents);

            // COURSE BUTTON
            btnCourses = new Button();
            btnCourses.Text = "Manage Courses";
            btnCourses.Width = 200;
            btnCourses.Height = 40;
            btnCourses.Left = 100;
            btnCourses.Top = 80;
            btnCourses.Click += (s, e) => new CourseForm().ShowDialog();
            Controls.Add(btnCourses);

            // ATTENDANCE BUTTON
            btnAttendance = new Button();
            btnAttendance.Text = "Take Attendance";
            btnAttendance.Width = 200;
            btnAttendance.Height = 40;
            btnAttendance.Left = 100;
            btnAttendance.Top = 130;
            btnAttendance.Click += (s, e) => new AttendanceForm().ShowDialog();
            Controls.Add(btnAttendance);

            // HISTORY BUTTON
            btnHistory = new Button();
            btnHistory.Text = "Attendance History";
            btnHistory.Width = 200;
            btnHistory.Height = 40;
            btnHistory.Left = 100;
            btnHistory.Top = 180;
            btnHistory.Click += (s, e) => new AttendanceHistoryForm().ShowDialog();
            Controls.Add(btnHistory);
        }
    }
}
