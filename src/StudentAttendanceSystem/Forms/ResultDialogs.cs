using System.Windows.Forms;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>Shows a <see cref="ServiceResult"/> to the user in the same style on every screen.</summary>
    internal static class ResultDialogs
    {
        /// <summary>Shows the problem in a failed result; does nothing for a successful one.</summary>
        public static void ShowProblem(ServiceResult result)
        {
            switch (result.Status)
            {
                case ResultStatus.ValidationFailed:
                    MessageBox.Show(result.Message, "Missing Information", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    break;
                case ResultStatus.Duplicate:
                    MessageBox.Show(result.Message, "Duplicate Student Number", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    break;
                case ResultStatus.NotFound:
                    MessageBox.Show(result.Message);
                    break;
            }
        }

        /// <summary>Asks before a permanent delete; "No" is the default button.</summary>
        public static bool ConfirmDelete(string what, int attendanceCount)
        {
            string question = attendanceCount > 0
                ? $"This {what} has {attendanceCount} attendance record(s).\n" +
                  $"The {what} and all of these records will be permanently deleted.\n\nContinue?"
                : $"The {what} will be permanently deleted.\n\nContinue?";

            return MessageBox.Show(question, "Confirm Delete", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }
    }
}
