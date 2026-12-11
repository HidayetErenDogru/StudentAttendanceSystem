using System;
using Microsoft.Data.Sqlite;
using System.Globalization;
using StudentAttendanceSystem.Data;

namespace StudentAttendanceSystem.Repositories
{
    public class NotificationLogRepository : INotificationLogRepository
    {
        public bool TryRecordStudentAbsence(int courseId, DateTime date, int studentId) =>
            TryRecord("StudentAbsence", courseId, date, studentId);

        public bool TryRecordInstructorAlert(int courseId, DateTime date) =>
            TryRecord("InstructorAlert", courseId, date, null);

        /// <summary>INSERT OR IGNORE against the unique lesson index: 1 row = first time, 0 rows = already sent.</summary>
        private static bool TryRecord(string kind, int courseId, DateTime date, int? studentId)
        {
            using var conn = Database.GetConnection();
            conn.Open();

            using var cmd = new SqliteCommand(@"
INSERT OR IGNORE INTO Notifications (Kind, CourseID, AttendanceDate, StudentID, SentAt)
VALUES (@kind, @cid, @date, @sid, @sent);", conn);
            cmd.Parameters.AddWithValue("@kind", kind);
            cmd.Parameters.AddWithValue("@cid", courseId);
            cmd.Parameters.AddWithValue("@date", DbDate.ToDb(date));
            cmd.Parameters.AddWithValue("@sid", (object?)studentId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@sent", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));

            return cmd.ExecuteNonQuery() == 1;
        }
    }
}
