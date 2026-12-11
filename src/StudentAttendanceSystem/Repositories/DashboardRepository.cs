using System;
using System.Collections.Generic;
using System.Data.SQLite;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    public class DashboardRepository : IDashboardRepository
    {
        public DatabaseTotals GetTotals()
        {
            const string sql = @"
SELECT (SELECT COUNT(*) FROM Students),
       (SELECT COUNT(*) FROM Courses),
       (SELECT COUNT(*) FROM Enrollments),
       (SELECT COUNT(*) FROM (SELECT DISTINCT CourseID, AttendanceDate FROM Attendance)),
       (SELECT COUNT(*) FROM Attendance WHERE Status = 'Present'),
       (SELECT COUNT(*) FROM Attendance WHERE Status = 'Absent'),
       (SELECT COUNT(*) FROM Attendance WHERE Status = 'Excused'),
       (SELECT COUNT(*) FROM Notifications WHERE Kind = 'StudentAbsence'),
       (SELECT COUNT(*) FROM Notifications WHERE Kind = 'InstructorAlert');";

            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SQLiteCommand(sql, conn);
            using var r = cmd.ExecuteReader();
            r.Read();
            return new DatabaseTotals(Int(r, 0), Int(r, 1), Int(r, 2), Int(r, 3), Int(r, 4), Int(r, 5), Int(r, 6), Int(r, 7), Int(r, 8));
        }

        public List<CourseTotals> GetCourseTotals()
        {
            const string sql = @"
SELECT C.CourseID, IFNULL(C.CourseCode, ''), C.CourseName, IFNULL(C.InstructorName, ''),
       (SELECT COUNT(*) FROM Enrollments E WHERE E.CourseID = C.CourseID),
       (SELECT COUNT(DISTINCT A.AttendanceDate) FROM Attendance A WHERE A.CourseID = C.CourseID),
       (SELECT COUNT(*) FROM Attendance A WHERE A.CourseID = C.CourseID AND A.Status = 'Present'),
       (SELECT COUNT(*) FROM Attendance A WHERE A.CourseID = C.CourseID AND A.Status = 'Absent'),
       (SELECT COUNT(*) FROM Attendance A WHERE A.CourseID = C.CourseID AND A.Status = 'Excused')
FROM Courses C
ORDER BY C.CourseName, C.CourseID;";

            var list = new List<CourseTotals>();
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SQLiteCommand(sql, conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new CourseTotals(Int(r, 0), r.GetString(1), r.GetString(2), r.GetString(3), Int(r, 4), Int(r, 5), Int(r, 6), Int(r, 7), Int(r, 8)));
            return list;
        }

        public List<StudentCourseAbsences> GetStudentsWithAbsences(int minimumAbsences)
        {
            const string sql = @"
SELECT S.StudentID, IFNULL(S.StudentNumber, ''), S.FullName, C.CourseID, C.CourseName, COUNT(*) AS Absences
FROM Attendance A
JOIN Students S ON S.StudentID = A.StudentID
JOIN Courses  C ON C.CourseID  = A.CourseID
WHERE A.Status = 'Absent'
GROUP BY S.StudentID, C.CourseID
HAVING COUNT(*) >= @min
ORDER BY Absences DESC, S.FullName, C.CourseName;";

            var list = new List<StudentCourseAbsences>();
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SQLiteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@min", minimumAbsences);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new StudentCourseAbsences(Int(r, 0), r.GetString(1), r.GetString(2), Int(r, 3), r.GetString(4), Int(r, 5)));
            return list;
        }

        public List<LessonTotals> GetRecentLessons(int count)
        {
            const string sql = @"
SELECT C.CourseID, C.CourseName, A.AttendanceDate,
       SUM(A.Status = 'Present'), SUM(A.Status = 'Absent'), SUM(A.Status = 'Excused')
FROM Attendance A
JOIN Courses C ON C.CourseID = A.CourseID
GROUP BY C.CourseID, A.AttendanceDate
ORDER BY A.AttendanceDate DESC, C.CourseName
LIMIT @count;";

            var list = new List<LessonTotals>();
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SQLiteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@count", count);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new LessonTotals(Int(r, 0), r.GetString(1), r.GetString(2), Int(r, 3), Int(r, 4), Int(r, 5)));
            return list;
        }

        public List<DayTotals> GetDailyTotals()
        {
            const string sql = @"
SELECT AttendanceDate, SUM(Status = 'Present'), SUM(Status = 'Absent'), SUM(Status = 'Excused')
FROM Attendance
GROUP BY AttendanceDate
ORDER BY AttendanceDate;";

            var list = new List<DayTotals>();
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SQLiteCommand(sql, conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new DayTotals(r.GetString(0), Int(r, 1), Int(r, 2), Int(r, 3)));
            return list;
        }

        private static int Int(SQLiteDataReader r, int i) => r.IsDBNull(i) ? 0 : Convert.ToInt32(r.GetValue(i));
    }
}
