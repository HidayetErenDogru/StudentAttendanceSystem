using System;
using System.Collections.Generic;
using System.Data.SQLite;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    public class AttendanceRepository
    {
        public void SaveAttendance(List<AttendanceRecord> records)
        {
            if (records.Count == 0) return;

            using var conn = Database.GetConnection();
            conn.Open();

            using var tx = conn.BeginTransaction();

            foreach (var r in records)
            {
                // UPSERT: a second save for the same student/course/date updates the record
                // instead of being silently ignored, so mistakes can be corrected.
                string sql = @"INSERT INTO Attendance
                               (StudentID, CourseID, AttendanceDate, Status, Notes)
                               VALUES (@sid, @cid, @date, @status, @notes)
                               ON CONFLICT(StudentID, CourseID, AttendanceDate)
                               DO UPDATE SET Status = excluded.Status,
                                             Notes  = excluded.Notes;";

                using var cmd = new SQLiteCommand(sql, conn, tx);
                cmd.Parameters.AddWithValue("@sid", r.StudentID);
                cmd.Parameters.AddWithValue("@cid", r.CourseID);
                cmd.Parameters.AddWithValue("@date", DbDate.ToDb(r.AttendanceDate));
                cmd.Parameters.AddWithValue("@status", r.Status);
                cmd.Parameters.AddWithValue("@notes", (object)r.Notes ?? DBNull.Value);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }

        /// <summary>
        /// Statuses already saved for a course on a given day, keyed by StudentID.
        /// Used to pre-fill the attendance grid so a re-save does not overwrite earlier entries.
        /// </summary>
        public Dictionary<int, string> GetStatusesByCourseAndDate(int courseId, DateTime date)
        {
            var result = new Dictionary<int, string>();

            using var conn = Database.GetConnection();
            conn.Open();

            using var cmd = new SQLiteCommand(
                "SELECT StudentID, Status FROM Attendance WHERE CourseID = @cid AND AttendanceDate = @date;", conn);
            cmd.Parameters.AddWithValue("@cid", courseId);
            cmd.Parameters.AddWithValue("@date", DbDate.ToDb(date));

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                result[reader.GetInt32(0)] = reader.GetString(1);

            return result;
        }

        public int GetAbsenceCountByStudentAndCourse(int studentId, int courseId)
        {
            using var conn = Database.GetConnection();
            conn.Open();

            string sql = @"SELECT COUNT(*) 
                   FROM Attendance
                   WHERE StudentID = @sid 
                     AND CourseID = @cid
                     AND Status = 'Absent';";

            using var cmd = new SQLiteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@sid", studentId);
            cmd.Parameters.AddWithValue("@cid", courseId);

            return Convert.ToInt32(cmd.ExecuteScalar());
        }
        public int GetRemainingAbsenceRight(int studentId, int courseId)
        {
            int absenceCount = GetAbsenceCountByStudentAndCourse(studentId, courseId);
            return 3 - absenceCount;
        }

        public bool IsFailedDueToAbsenteeism(int studentId, int courseId)
        {
            int absenceCount = GetAbsenceCountByStudentAndCourse(studentId, courseId);
            return absenceCount >= 4;
        }
    }
}
