using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    /// <summary>
    /// Read-only queries for reports. <c>instructorUserId</c> limits the result to that instructor's
    /// courses (null: every course); <c>courseId</c> to one course (null: every course in scope).
    /// Dates are inclusive.
    /// </summary>
    public interface IReportRepository
    {
        List<ReportStudentRow> GetStudentRows(DateTime from, DateTime to, int? courseId, int? instructorUserId);

        List<ReportCourseRow> GetCourseRows(DateTime from, DateTime to, int? courseId, int? instructorUserId);

        List<ReportRecordRow> GetRecords(DateTime from, DateTime to, int? courseId, int? instructorUserId);
    }

    public sealed class ReportRepository : IReportRepository
    {
        private const string Scope = @"
WITH Scope AS (SELECT CourseID FROM Courses
               WHERE (@inst IS NULL OR InstructorUserID = @inst) AND (@course IS NULL OR CourseID = @course))";

        public List<ReportStudentRow> GetStudentRows(DateTime from, DateTime to, int? courseId, int? instructorUserId)
        {
            // The records are counted in one pass (a query per student and status took 40 seconds for
            // 5,000 students with 100 lessons each). Enrolled students, and students who have records in
            // the course without being enrolled now.
            const string sql = Scope + @",
Counts AS MATERIALIZED (
    SELECT CourseID, StudentID,
           SUM(Status = 'Present' AND AttendanceDate BETWEEN @from AND @to) AS Present,
           SUM(Status = 'Absent'  AND AttendanceDate BETWEEN @from AND @to) AS Absent,
           SUM(Status = 'Excused' AND AttendanceDate BETWEEN @from AND @to) AS Excused,
           SUM(Status = 'Absent') AS AllAbsences
    FROM Attendance WHERE CourseID IN (SELECT CourseID FROM Scope)
    GROUP BY CourseID, StudentID),
Pairs AS (SELECT CourseID, StudentID FROM Enrollments WHERE CourseID IN (SELECT CourseID FROM Scope)
          UNION
          SELECT CourseID, StudentID FROM Counts)
SELECT C.CourseID, IFNULL(C.CourseCode, ''), C.CourseName, S.StudentID, IFNULL(S.StudentNumber, ''), S.FullName,
       IFNULL(K.Present, 0), IFNULL(K.Absent, 0), IFNULL(K.Excused, 0), IFNULL(K.AllAbsences, 0)
FROM Pairs P
JOIN Courses  C ON C.CourseID  = P.CourseID
JOIN Students S ON S.StudentID = P.StudentID
LEFT JOIN Counts K ON K.CourseID = P.CourseID AND K.StudentID = P.StudentID
ORDER BY C.CourseName COLLATE NAME, C.CourseID, S.StudentNumber, S.FullName COLLATE NAME;";

            var list = new List<ReportStudentRow>();
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = Command(sql, conn, from, to, courseId, instructorUserId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new ReportStudentRow(Int(r, 0), r.GetString(1), r.GetString(2), Int(r, 3), r.GetString(4), r.GetString(5),
                    Int(r, 6), Int(r, 7), Int(r, 8), Int(r, 9)));
            return list;
        }

        public List<ReportCourseRow> GetCourseRows(DateTime from, DateTime to, int? courseId, int? instructorUserId)
        {
            const string sql = Scope + @"
SELECT C.CourseID, IFNULL(C.CourseCode, ''), C.CourseName, IFNULL(C.InstructorName, ''),
       (SELECT COUNT(*) FROM Enrollments E WHERE E.CourseID = C.CourseID),
       (SELECT COUNT(DISTINCT A.AttendanceDate) FROM Attendance A WHERE A.CourseID = C.CourseID AND A.AttendanceDate BETWEEN @from AND @to),
       (SELECT COUNT(*) FROM Attendance A WHERE A.CourseID = C.CourseID AND A.Status = 'Present' AND A.AttendanceDate BETWEEN @from AND @to),
       (SELECT COUNT(*) FROM Attendance A WHERE A.CourseID = C.CourseID AND A.Status = 'Absent'  AND A.AttendanceDate BETWEEN @from AND @to),
       (SELECT COUNT(*) FROM Attendance A WHERE A.CourseID = C.CourseID AND A.Status = 'Excused' AND A.AttendanceDate BETWEEN @from AND @to)
FROM Courses C
WHERE C.CourseID IN (SELECT CourseID FROM Scope)
ORDER BY C.CourseName COLLATE NAME, C.CourseID;";

            var list = new List<ReportCourseRow>();
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = Command(sql, conn, from, to, courseId, instructorUserId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new ReportCourseRow(Int(r, 0), r.GetString(1), r.GetString(2), r.GetString(3), Int(r, 4), Int(r, 5), Int(r, 6), Int(r, 7), Int(r, 8)));
            return list;
        }

        public List<ReportRecordRow> GetRecords(DateTime from, DateTime to, int? courseId, int? instructorUserId)
        {
            const string sql = Scope + @"
SELECT A.AttendanceDate, IFNULL(C.CourseCode, ''), C.CourseName, IFNULL(S.StudentNumber, ''), S.FullName, A.Status
FROM Attendance A
JOIN Courses  C ON C.CourseID  = A.CourseID
JOIN Students S ON S.StudentID = A.StudentID
WHERE A.CourseID IN (SELECT CourseID FROM Scope) AND A.AttendanceDate BETWEEN @from AND @to
ORDER BY A.AttendanceDate, C.CourseName COLLATE NAME, S.StudentNumber, S.FullName COLLATE NAME;";

            var list = new List<ReportRecordRow>();
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = Command(sql, conn, from, to, courseId, instructorUserId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new ReportRecordRow(DbDate.FromDb(r.GetString(0)), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5)));
            return list;
        }

        private static SqliteCommand Command(string sql, SqliteConnection conn, DateTime from, DateTime to, int? courseId, int? instructorUserId)
        {
            var cmd = new SqliteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@inst", (object?)instructorUserId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@course", (object?)courseId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@from", DbDate.ToDb(from));
            cmd.Parameters.AddWithValue("@to", DbDate.ToDb(to));
            return cmd;
        }

        private static int Int(SqliteDataReader r, int i) => r.IsDBNull(i) ? 0 : Convert.ToInt32(r.GetValue(i));
    }
}
