using System;
using System.IO;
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
                    MainForm.AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var preferences = new JsonPreferencesRepository(PreferencesPath());
            Theme.Set(new PreferencesService(preferences).GetTheme(Theme.SystemTheme()));

            Application.Run(CreateMainForm(new ThemedDialogs(), preferences));
        }

        /// <summary>User preferences are kept next to the database file.</summary>
        internal static string PreferencesPath() =>
            Path.Combine(Path.GetDirectoryName(Data.Database.GetDatabasePath()) ?? AppContext.BaseDirectory, "preferences.json");

        internal static MainForm CreateMainForm() =>
            CreateMainForm(new ThemedDialogs(), new JsonPreferencesRepository(PreferencesPath()));

        /// <summary>
        /// Composition root: the only place that knows the concrete classes. Every other class
        /// receives its dependencies through its constructor (Forms -> Services -> Repositories).
        /// </summary>
        internal static MainForm CreateMainForm(IUserDialogs dialogs, IPreferencesRepository preferences)
        {
            IStudentRepository studentRepository = new StudentRepository();
            ICourseRepository courseRepository = new CourseRepository();
            IEnrollmentRepository enrollmentRepository = new EnrollmentRepository();
            IAttendanceRepository attendanceRepository = new AttendanceRepository();
            INotificationLogRepository notificationLogRepository = new NotificationLogRepository();
            IDashboardRepository dashboardRepository = new DashboardRepository();
            INotificationSender notifications = new SimulatedNotificationSender();

            var studentService = new StudentService(studentRepository);
            var courseService = new CourseService(courseRepository);
            var enrollmentService = new EnrollmentService(enrollmentRepository, studentRepository);
            var attendanceService = new AttendanceService(
                enrollmentRepository, attendanceRepository, notificationLogRepository, notifications);
            var dashboardService = new DashboardService(dashboardRepository);

            var pages = new PageFactory(studentService, courseService, enrollmentService, attendanceService, dashboardService, dialogs);
            return new MainForm(pages, new PreferencesService(preferences));
        }

        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            new ThemedDialogs().Show(MessageKind.Error, "Unexpected error",
                "Something went wrong and your last action may not have been completed.\n\nDetails: " + e.Exception.Message);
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
