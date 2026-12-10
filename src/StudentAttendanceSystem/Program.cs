using System;
using System.Threading;
using System.Windows.Forms;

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

            Application.Run(new MainForm());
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
