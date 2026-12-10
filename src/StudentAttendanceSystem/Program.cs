using System;
using System.Threading;
using System.Windows.Forms;
using StudentAttendanceSystem.Forms;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            // High DPI mode, visual styles and text rendering come from the project file
            // (ApplicationHighDpiMode etc.), generated into ApplicationConfiguration by the SDK.
            ApplicationConfiguration.Initialize();

            // Last-resort error handling: show a readable message instead of a crash dialog.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += OnThreadException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

            try
            {
                Data.Database.InitializeDatabase();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "The database could not be opened, so the application will close.\n\n" + ex.Message,
                    "Student Attendance System", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            Application.Run(CreateMainForm());
        }

        /// <summary>
        /// Composition root: the only place that knows the concrete classes. Every other class
        /// receives its dependencies through its constructor (Forms -> Services -> Repositories).
        /// </summary>
        internal static MainForm CreateMainForm()
        {
            IStudentRepository studentRepository = new StudentRepository();
            ICourseRepository courseRepository = new CourseRepository();
            IEnrollmentRepository enrollmentRepository = new EnrollmentRepository();
            IAttendanceRepository attendanceRepository = new AttendanceRepository();
            INotificationLogRepository notificationLogRepository = new NotificationLogRepository();
            INotificationSender notifications = new MessageBoxNotificationSender();

            var studentService = new StudentService(studentRepository);
            var courseService = new CourseService(courseRepository);
            var enrollmentService = new EnrollmentService(enrollmentRepository, studentRepository);
            var attendanceService = new AttendanceService(
                enrollmentRepository, attendanceRepository, notificationLogRepository, notifications);

            return new MainForm(new FormFactory(studentService, courseService, enrollmentService, attendanceService));
        }

        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            MessageBox.Show(
                "An unexpected error occurred. Your last action may not have been completed.\n\n" + e.Exception.Message,
                "Unexpected Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            string message = (e.ExceptionObject as Exception)?.Message ?? "Unknown error.";
            MessageBox.Show(
                "A fatal error occurred and the application must close.\n\n" + message,
                "Fatal Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
