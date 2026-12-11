using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    /// <summary>
    /// Every query is limited to the courses in scope: all courses when the instructor is null,
    /// otherwise only the courses assigned to that instructor.
    /// </summary>
    public class DashboardRepository : IDashboardRepository
    {
        /// <summary>The courses in scope, as a common table expression used by every query.</summary>
        private const string Scope =
            "WITH Scope AS (SELECT CourseID FROM Courses WHERE @inst IS NULL OR InstructorUserID = @inst)\n";

        public DatabaseTotals GetTotals(int? instructorUserId)
        {
            const string sql = Scope + @"
SELECT CASE WHEN @inst IS NULL THEN (SELECT COUNT(*) FROM Students)
            ELSE (SELECT COUNT(DISTINCT StudentID) FROM Enrollments WHERE CourseID IN (SELECT CourseID FROM Scope)) END,
       (SELECT COUNT(*) FROM Scope),
       (SELECT COUNT(*) FROM Enrollments WHERE CourseID IN (SELECT CourseID FROM Scope)),
       (SELECT COUNT(*) FROM (SELECT DISTINCT CourseID, AttendanceDate FROM Attendance WHERE CourseID IN (SELECT CourseID FROM Scope))),
       (SELECT COUNT(*) FROM Attendance WHERE Status = 'Present' AND CourseID IN (SELECT CourseID FROM Scope)),
       (SELECT COUNT(*) FROM Attendance WHERE Status = 'Absent'  AND CourseID IN (SELECT CourseID FROM Scope)),
       (SELECT COUNT(*) FROM Attendance WHERE Status = 'Excused' AND CourseID IN (SELECT CourseID FROM Scope)),
       (SELECT COUNT(*) FROM Notifications WHERE Kind = 'StudentAbsence'  AND CourseID IN (SELECT CourseID FROM Scope)),
       (SELECT COUNT(*) FROM Notifications WHERE Kind = 'InstructorAlert' AND CourseID IN (SELECT CourseID FROM Scope));";

            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = Command(sql, conn, instructorUserId);
            using var r = cmd.ExecuteReader();
            r.Read();
            return new DatabaseTotals(Int(r, 0), Int(r, 1), Int(r, 2), Int(r, 3), Int(r, 4), Int(r, 5), Int(r, 6), Int(r, 7), Int(r, 8));
        }

        public List<CourseTotals> GetCourseTotals(int? instructorUserId)
        {
            const string sql = Scope + @"
SELECT C.CourseID, IFNULL(C.CourseCode, ''), C.CourseName, IFNULL(C.InstructorName, ''),
       (SELECT COUNT(*) FROM Enrollments E WHERE E.CourseID = C.CourseID),
       (SELECT COUNT(DISTINCT A.AttendanceDate) FROM Attendance A WHERE A.CourseID = C.CourseID),
       (SELECT COUNT(*) FROM Attendance A WHERE A.CourseID = C.CourseID AND A.Status = 'Present'),
       (SELECT COUNT(*) FROM Attendance A WHERE A.CourseID = C.CourseID AND A.Status = 'Absent'),
       (SELECT COUNT(*) FROM Attendance A WHERE A.CourseID = C.CourseID AND A.Status = 'Excused')
FROM Courses C
WHERE C.CourseID IN (SELECT CourseID FROM Scope)
ORDER BY C.CourseName COLLATE NAME, C.CourseID;";

            var list = new List<CourseTotals>();
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = Command(sql, conn, instructorUserId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new CourseTotals(Int(r, 0), r.GetString(1), r.GetString(2), r.GetString(3), Int(r, 4), Int(r, 5), Int(r, 6), Int(r, 7), Int(r, 8)));
            return list;
        }

        public List<StudentCourseAbsences> GetStudentsWithAbsences(int minimumAbsences, int? instructorUserId)
        {
            const string sql = Scope + @"
SELECT S.StudentID, IFNULL(S.StudentNumber, ''), S.FullName, C.CourseID, C.CourseName, COUNT(*) AS Absences
FROM Attendance A
JOIN Students S ON S.StudentID = A.StudentID
JOIN Courses  C ON C.CourseID  = A.CourseID
WHERE A.Status = 'Absent' AND C.CourseID IN (SELECT CourseID FROM Scope)
GROUP BY S.StudentID, C.CourseID
HAVING COUNT(*) >= @min
ORDER BY Absences DESC, S.FullName COLLATE NAME, C.CourseName COLLATE NAME;";

            var list = new List<StudentCourseAbsences>();
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = Command(sql, conn, instructorUserId);
            cmd.Parameters.AddWithValue("@min", minimumAbsences);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new StudentCourseAbsences(Int(r, 0), r.GetString(1), r.GetString(2), Int(r, 3), r.GetString(4), Int(r, 5)));
            return list;
        }

        public List<LessonTotals> GetRecentLessons(int count, int? instructorUserId)
        {
            const string sql = Scope + @"
SELECT C.CourseID, C.CourseName, A.AttendanceDate,
       SUM(A.Status = 'Present'), SUM(A.Status = 'Absent'), SUM(A.Status = 'Excused')
FROM Attendance A
JOIN Courses C ON C.CourseID = A.CourseID
WHERE C.CourseID IN (SELECT CourseID FROM Scope)
GROUP BY C.CourseID, A.AttendanceDate
ORDER BY A.AttendanceDate DESC, C.CourseName COLLATE NAME
LIMIT @count;";

            var list = new List<LessonTotals>();
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = Command(sql, conn, instructorUserId);
            cmd.Parameters.AddWithValue("@count", count);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new LessonTotals(Int(r, 0), r.GetString(1), r.GetString(2), Int(r, 3), Int(r, 4), Int(r, 5)));
            return list;
        }

        public List<DayTotals> GetDailyTotals(int? instructorUserId)
        {
            const string sql = Scope + @"
SELECT AttendanceDate, SUM(Status = 'Present'), SUM(Status = 'Absent'), SUM(Status = 'Excused')
FROM Attendance
WHERE CourseID IN (SELECT CourseID FROM Scope)
GROUP BY AttendanceDate
ORDER BY AttendanceDate;";

            var list = new List<DayTotals>();
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = Command(sql, conn, instructorUserId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new DayTotals(r.GetString(0), Int(r, 1), Int(r, 2), Int(r, 3)));
            return list;
        }

        private static SqliteCommand Command(string sql, SqliteConnection conn, int? instructorUserId)
        {
            var cmd = new SqliteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@inst", (object?)instructorUserId ?? DBNull.Value);
            return cmd;
        }

        private static int Int(SqliteDataReader r, int i) => r.IsDBNull(i) ? 0 : Convert.ToInt32(r.GetValue(i));
    }
}
