using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    public class AttendanceRepository : IAttendanceRepository
    {
        /// <summary>
        /// Saves (inserts or updates) the records in one transaction and reports, for each record,
        /// the status stored before and after the save.
        /// </summary>
        public List<AttendanceChange> SaveAttendance(List<AttendanceRecord> records) =>
            SaveAttendance(records, _ => [], DateTime.UtcNow).Changes;

        /// <summary>
        /// Saves the records, asks <paramref name="plan"/> which notifications the changes call for and
        /// queues them, all in one transaction: if anything fails, nothing is stored.
        /// </summary>
        public AttendanceSaveOutcome SaveAttendance(List<AttendanceRecord> records,
            Func<AttendanceSaveChanges, IReadOnlyList<NewOutboxMessage>> plan, DateTime nowUtc)
        {
            ArgumentNullException.ThrowIfNull(records);
            ArgumentNullException.ThrowIfNull(plan);
            if (records.Count == 0) return new([], []);

            using var conn = Database.GetConnection();
            conn.Open();
            using var tx = conn.BeginTransaction();

            var changes = Upsert(conn, tx, records);
            var messages = plan(new AttendanceSaveChanges(changes, courseId => AbsenceCounts(conn, tx, courseId)));
            var outboxIds = new List<long?>(messages.Count);
            foreach (var message in messages)
                outboxIds.Add(NotificationOutboxRepository.EnqueueOnce(conn, tx, message, nowUtc));

            tx.Commit();
            return new(changes, outboxIds);
        }

        private static List<AttendanceChange> Upsert(SqliteConnection conn, SqliteTransaction tx, List<AttendanceRecord> records)
        {
            var changes = new List<AttendanceChange>();
            foreach (var r in records)
            {
                string date = DbDate.ToDb(r.AttendanceDate);

                string? previous;
                using (var read = new SqliteCommand(
                    "SELECT Status FROM Attendance WHERE StudentID = @sid AND CourseID = @cid AND AttendanceDate = @date;",
                    conn, tx))
                {
                    read.Parameters.AddWithValue("@sid", r.StudentID);
                    read.Parameters.AddWithValue("@cid", r.CourseID);
                    read.Parameters.AddWithValue("@date", date);
                    previous = read.ExecuteScalar() as string;
                }

                // UPSERT: a second save for the same student/course/date updates the record
                // instead of being silently ignored, so mistakes can be corrected.
                string sql = @"INSERT INTO Attendance
                               (StudentID, CourseID, AttendanceDate, Status, Notes)
                               VALUES (@sid, @cid, @date, @status, @notes)
                               ON CONFLICT(StudentID, CourseID, AttendanceDate)
                               DO UPDATE SET Status = excluded.Status,
                                             Notes  = excluded.Notes;";

                using (var cmd = new SqliteCommand(sql, conn, tx))
                {
                    cmd.Parameters.AddWithValue("@sid", r.StudentID);
                    cmd.Parameters.AddWithValue("@cid", r.CourseID);
                    cmd.Parameters.AddWithValue("@date", date);
                    cmd.Parameters.AddWithValue("@status", r.Status);
                    cmd.Parameters.AddWithValue("@notes", (object?)r.Notes ?? DBNull.Value);
                    cmd.ExecuteNonQuery();
                }

                changes.Add(new AttendanceChange(r.StudentID, r.CourseID, previous, r.Status));
            }
            return changes;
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

            using var cmd = new SqliteCommand(
                "SELECT StudentID, Status FROM Attendance WHERE CourseID = @cid AND AttendanceDate = @date;", conn);
            cmd.Parameters.AddWithValue("@cid", courseId);
            cmd.Parameters.AddWithValue("@date", DbDate.ToDb(date));

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                result[reader.GetInt32(0)] = reader.GetString(1);

            return result;
        }

        /// <summary>
        /// Attendance history of a course, optionally limited to one day.
        /// Newest first, then by student name. Missing optional values are returned as "".
        /// </summary>
        public List<AttendanceHistoryItem> GetHistory(int courseId, DateTime? date)
        {
            var list = new List<AttendanceHistoryItem>();

            using var conn = Database.GetConnection();
            conn.Open();

            string sql = @"
SELECT
    A.AttendanceID,
    S.StudentNumber,
    S.FullName,
    C.CourseName,
    A.AttendanceDate,
    A.Status
FROM Attendance A
JOIN Students S ON S.StudentID = A.StudentID
JOIN Courses C ON C.CourseID = A.CourseID
WHERE A.CourseID = @cid";

            if (date.HasValue)
                sql += " AND A.AttendanceDate = @date";

            sql += " ORDER BY A.AttendanceDate DESC, S.FullName COLLATE NAME ASC;";

            using var cmd = new SqliteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@cid", courseId);
            if (date.HasValue)
                cmd.Parameters.AddWithValue("@date", DbDate.ToDb(date.Value));

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new AttendanceHistoryItem
                {
                    AttendanceID = reader.GetInt32(0),
                    StudentNumber = reader.IsDBNull(1) ? "" : reader.GetString(1),
                    FullName = reader.IsDBNull(2) ? "" : reader.GetString(2),
                    CourseName = reader.IsDBNull(3) ? "" : reader.GetString(3),
                    AttendanceDate = reader.IsDBNull(4) ? "" : reader.GetString(4),
                    Status = reader.IsDBNull(5) ? "" : reader.GetString(5)
                });
            }

            return list;
        }

        /// <summary>Total absences per student in a course (one query for all students).</summary>
        public Dictionary<int, int> GetAbsenceCountsByCourse(int courseId)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            return AbsenceCounts(conn, null, courseId);
        }

        private static Dictionary<int, int> AbsenceCounts(SqliteConnection conn, SqliteTransaction? tx, int courseId)
        {
            var result = new Dictionary<int, int>();
            using var cmd = new SqliteCommand(
                "SELECT StudentID, COUNT(*) FROM Attendance WHERE CourseID = @cid AND Status = @absent GROUP BY StudentID;",
                conn, tx);
            cmd.Parameters.AddWithValue("@cid", courseId);
            cmd.Parameters.AddWithValue("@absent", AttendanceStatus.Absent);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                result[reader.GetInt32(0)] = Convert.ToInt32(reader.GetValue(1));

            return result;
        }

        public int GetAbsenceCountByStudentAndCourse(int studentId, int courseId)
        {
            using var conn = Database.GetConnection();
            conn.Open();

            // "+CourseID" keeps SQLite from choosing the index of the whole course (50,000 entries in a
            // large school); the unique index on student, course and date finds this student's records.
            string sql = @"SELECT COUNT(*)
                   FROM Attendance
                   WHERE StudentID = @sid
                     AND +CourseID = @cid
                     AND Status = @absent;";

            using var cmd = new SqliteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@sid", studentId);
            cmd.Parameters.AddWithValue("@cid", courseId);
            cmd.Parameters.AddWithValue("@absent", AttendanceStatus.Absent);

            return Convert.ToInt32(cmd.ExecuteScalar());
        }
    }
}
