using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using StudentAttendanceSystem.Forms;
using StudentAttendanceSystem.Localization;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Reports;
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

            // Nothing works without a data folder that can be written to; say so before anything uses it.
            if (DataFolderProblem(Data.Database.GetDataFolder()) is string problem)
            {
                L.Use(L.SystemLanguage());
                MessageBox.Show(problem, L.T(MainForm.AppTitle), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var preferences = new JsonPreferencesRepository(PreferencesPath());
            L.Use(new PreferencesService(preferences).GetLanguage(L.SystemLanguage()));
            Theme.Set(new PreferencesService(preferences).GetTheme(Theme.SystemTheme()));

            // One copy per database: a second one would work on the same file (and could restore over it).
            using var claim = ClaimDataFolder(Data.Database.GetDataFolder());
            if (claim == null)
            {
                MessageBox.Show(L.T("The application is already open from this folder, possibly by another Windows user. Switch to the open window, or close it first."),
                    L.T(MainForm.AppTitle), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (!OpenDatabase(out var report, out bool unlockedWithRecoveryKey))
                return;

            // Sign-in comes first: the main window only opens for a signed-in user.
            var auth = CreateAuthService(new PasswordHasher());
            DatabaseSecurityService.RecordStartup(auth.Audit, report.EncryptedExistingDatabase, report.EncryptedBackups, unlockedWithRecoveryKey);
            BackupService.RunAutomaticBackup(new BackupRepository(), auth.Audit);
            _ = Task.Run(SendWaitingNotifications);   // never delays the sign-in window
            Application.Run(new AppShell(auth, () =>
            {
                var main = CreateMainForm(new ThemedDialogs(), preferences, auth);
                main.AskToStoreRecoveryKey = true;
                return main;
            }, preferences: new PreferencesService(preferences), addDemoData: Data.Database.AddDemoData));
        }

        /// <summary>
        /// Sends notifications left waiting when the program last closed, on a worker thread. A failure,
        /// or closing the program before it finishes, only delays them: the main window tries again every
        /// minute, and a message is claimed in the database before it is sent, so none is sent twice.
        /// </summary>
        private static void SendWaitingNotifications()
        {
            try { NotificationDispatcher.Dispatch(new NotificationOutboxRepository(), new SimulatedNotificationSender(), DateTime.UtcNow); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { /* retried by the main window */ }
        }

        /// <summary>
        /// Opens (and if needed creates, encrypts and upgrades) the database. When its key can not
        /// be read on this computer, asks for the recovery key. False when the application must close.
        /// </summary>
        private static bool OpenDatabase(out Data.MigrationReport report, out bool unlockedWithRecoveryKey)
        {
            unlockedWithRecoveryKey = false;
            while (true)
            {
                try
                {
                    report = Data.Database.InitializeDatabase();
                    return true;
                }
                catch (Data.DatabaseLockedException locked)
                {
                    using var unlock = new UnlockDatabaseForm(locked.Message, Data.Database.UnlockWithRecoveryKey);
                    if (unlock.ShowDialog() != DialogResult.OK)
                    {
                        report = null!;
                        return false;
                    }
                    unlockedWithRecoveryKey = true;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        L.T("The database could not be opened, so the application will close.") + "\n\n" + ex.Message,
                        L.T(MainForm.AppTitle), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    report = null!;
                    return false;
                }
            }
        }

        /// <summary>
        /// The message shown when the database can not be kept in <paramref name="folder"/>, in the
        /// current language; null when it can. The technical details stay in English.
        /// </summary>
        internal static string? DataFolderProblem(string folder) =>
            Data.Database.CheckDataFolder(folder) is Exception ex
                ? L.F("The application can not save its data in {0}.", folder) + "\n\n"
                  + L.T("Move the application folder to a folder you can write to, for example in Documents, and start it again. Folders such as Program Files can not be changed without administrator rights.")
                  + "\n\n" + L.F("Details: {0}", ex.Message)
                : null;

        /// <summary>
        /// Claims the data folder for this process: a named mutex that lives as long as the returned
        /// object. Null when another process (of any Windows user) already holds it. Copies started from
        /// different folders use different databases and do not get in each other's way.
        /// </summary>
        internal static Mutex? ClaimDataFolder(string dataFolder)
        {
            string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataFolder)).ToUpperInvariant();
            string id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(folder)))[..32];
            try
            {
                var mutex = new Mutex(initiallyOwned: false, @"Global\StudentAttendanceSystem-" + id, out bool createdNew);
                if (createdNew) return mutex;
                mutex.Dispose();
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;    // created by another Windows user who is running it
            }
        }

        /// <summary>User preferences are kept next to the database file.</summary>
        internal static string PreferencesPath() =>
            Path.Combine(Path.GetDirectoryName(Data.Database.GetDatabasePath()) ?? AppContext.BaseDirectory, "preferences.json");

        /// <summary>Sign-in service with its own session. The hasher is a parameter so tests can use fewer iterations.</summary>
        internal static AuthService CreateAuthService(PasswordHasher hasher)
        {
            var session = new SessionContext();
            return new(new UserRepository(), hasher, session, new AuditTrail(new AuditLogRepository(), session));
        }

        /// <summary>
        /// Composition root: the only place that knows the concrete classes. Every other class
        /// receives its dependencies through its constructor (Forms -> Services -> Repositories).
        /// </summary>
        /// <param name="sender">Sends SMS and alerts; the simulation when null (tests pass their own).</param>
        internal static MainForm CreateMainForm(IUserDialogs dialogs, IPreferencesRepository preferences, AuthService auth, INotificationSender? sender = null)
        {
            IStudentRepository studentRepository = new StudentRepository();
            ICourseRepository courseRepository = new CourseRepository();
            IEnrollmentRepository enrollmentRepository = new EnrollmentRepository();
            IAttendanceRepository attendanceRepository = new AttendanceRepository();
            INotificationOutboxRepository outboxRepository = new NotificationOutboxRepository();
            IDashboardRepository dashboardRepository = new DashboardRepository();
            INotificationSender notifications = sender ?? new SimulatedNotificationSender();

            IUserRepository userRepository = new UserRepository();

            // Every service checks the signed-in user's permissions itself; the pages only hide what is not allowed.
            var access = new Authorizer(userRepository, courseRepository, auth.Session, auth.Audit);
            var studentService = new StudentService(studentRepository, access);
            var courseService = new CourseService(courseRepository, access);
            var enrollmentService = new EnrollmentService(enrollmentRepository, studentRepository, access);
            var attendanceService = new AttendanceService(
                enrollmentRepository, attendanceRepository, outboxRepository, notifications, access);
            var dashboardService = new DashboardService(dashboardRepository, access);
            var userService = new UserService(userRepository, courseRepository, auth.Hasher, access);
            var auditLogService = new AuditLogService(new AuditLogRepository(), access);
            var securityService = new DatabaseSecurityService(new DatabaseKeyRepository(), access);
            var backupService = new BackupService(new BackupRepository(), access);
            var notificationService = new NotificationService(outboxRepository, notifications, access);
            var reportService = new ReportService(new ReportRepository(), access,
                new IReportWriter[] { new ExcelReportWriter(), new PdfReportWriter(), new CsvReportWriter() });

            var pages = new PageFactory(access, studentService, courseService, enrollmentService, attendanceService, dashboardService, userService, auditLogService, securityService, backupService, notificationService, reportService, dialogs);
            return new MainForm(pages, new PreferencesService(preferences), auth)
            {
                AutomaticBackup = () => BackupService.RunAutomaticBackup(new BackupRepository(), auth.Audit)
            };
        }

        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            var (title, message) = UnexpectedErrorText(e.Exception);
            new ThemedDialogs().Show(MessageKind.Error, title, message);
        }

        /// <summary>The error window shown when an action fails unexpectedly, in the current language; the details stay English.</summary>
        internal static (string Title, string Message) UnexpectedErrorText(Exception error)
        {
            return (L.T("Unexpected error"),
                L.T("Something went wrong and your last action may not have been completed.") + "\n\n" + L.F("Details: {0}", error.Message));
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            string message = (e.ExceptionObject as Exception)?.Message ?? L.T("Unknown error.");
            MessageBox.Show(
                L.T("A fatal error occurred and the application must close.") + "\n\n" + message,
                L.T("Fatal Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
