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
                string sql = @"INSERT OR IGNORE INTO Attendance
                               (StudentID, CourseID, AttendanceDate, Status, Notes)
                               VALUES (@sid, @cid, @date, @status, @notes);";

                using var cmd = new SQLiteCommand(sql, conn, tx);
                cmd.Parameters.AddWithValue("@sid", r.StudentID);
                cmd.Parameters.AddWithValue("@cid", r.CourseID);
                cmd.Parameters.AddWithValue("@date", r.AttendanceDate.ToString("yyyy-MM-dd"));
                cmd.Parameters.AddWithValue("@status", r.Status);
                cmd.Parameters.AddWithValue("@notes", (object)r.Notes ?? DBNull.Value);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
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
