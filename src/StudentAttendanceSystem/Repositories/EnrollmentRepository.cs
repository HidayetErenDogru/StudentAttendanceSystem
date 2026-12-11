using System.Collections.Generic;
using Microsoft.Data.Sqlite;
using System.Linq;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    public class EnrollmentRepository : IEnrollmentRepository
    {
        public List<Student> GetStudentsByCourse(int courseId)
        {
            var list = new List<Student>();

            using var conn = Database.GetConnection();
            conn.Open();

            using var cmd = new SqliteCommand(@"
SELECT S.StudentID, S.StudentNumber, S.FullName, S.Department, S.ClassLevel, S.PhoneNumber
FROM Enrollments E
JOIN Students S ON S.StudentID = E.StudentID
WHERE E.CourseID = @cid
ORDER BY S.FullName COLLATE NAME;", conn);
            cmd.Parameters.AddWithValue("@cid", courseId);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new Student
                {
                    StudentID = reader.GetInt32(0),
                    StudentNumber = reader.IsDBNull(1) ? "" : reader.GetString(1),
                    FullName = reader.GetString(2),
                    Department = reader.IsDBNull(3) ? null : reader.GetString(3),
                    ClassLevel = reader.IsDBNull(4) ? null : reader.GetString(4),
                    PhoneNumber = reader.IsDBNull(5) ? null : reader.GetString(5)
                });
            }

            return list;
        }

        public HashSet<int> GetEnrolledStudentIds(int courseId)
        {
            var ids = new HashSet<int>();

            using var conn = Database.GetConnection();
            conn.Open();

            using var cmd = new SqliteCommand("SELECT StudentID FROM Enrollments WHERE CourseID = @cid;", conn);
            cmd.Parameters.AddWithValue("@cid", courseId);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                ids.Add(reader.GetInt32(0));

            return ids;
        }

        public void SetEnrollments(int courseId, IEnumerable<int> studentIds)
        {
            var wanted = studentIds.Distinct().ToList();

            using var conn = Database.GetConnection();
            conn.Open();
            using var tx = conn.BeginTransaction();

            try
            {
                using (var clear = new SqliteCommand("DELETE FROM Enrollments WHERE CourseID = @cid;", conn, tx))
                {
                    clear.Parameters.AddWithValue("@cid", courseId);
                    clear.ExecuteNonQuery();
                }

                using (var insert = new SqliteCommand("INSERT INTO Enrollments (StudentID, CourseID) VALUES (@sid, @cid);", conn, tx))
                {
                    var sid = insert.Parameters.Add("@sid", SqliteType.Integer);
                    insert.Parameters.AddWithValue("@cid", courseId);
                    foreach (int id in wanted)
                    {
                        sid.Value = id;
                        insert.ExecuteNonQuery();
                    }
                }

                tx.Commit();
            }
            catch
            {
                tx.Rollback();
                throw;
            }
        }
    }
}
