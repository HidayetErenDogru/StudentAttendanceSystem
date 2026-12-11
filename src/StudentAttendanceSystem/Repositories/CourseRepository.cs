using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    public class CourseRepository : ICourseRepository
    {
        /// <summary>Tables with a CourseID foreign key (fixed names, never user input).</summary>
        private static readonly string[] DependentTables = { "Attendance", "Enrollments", "Notifications", "Outbox" };

        private const string Columns = "CourseID, CourseCode, CourseName, InstructorName, InstructorUserID";

        public List<Course> GetAll() => Query($"SELECT {Columns} FROM Courses ORDER BY CourseName COLLATE NAME", null);

        public Course? GetById(int courseId) =>
            Query($"SELECT {Columns} FROM Courses WHERE CourseID = @id", courseId) is { Count: 1 } list ? list[0] : null;

        private static List<Course> Query(string sql, int? courseId)
        {
            var list = new List<Course>();

            using var conn = Database.GetConnection();
            conn.Open();

            using var cmd = new SqliteCommand(sql, conn);
            if (courseId != null) cmd.Parameters.AddWithValue("@id", courseId.Value);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var c = new Course
                {
                    CourseID = reader.GetInt32(0),
                    CourseCode = reader.IsDBNull(1) ? null : reader.GetString(1),
                    CourseName = reader.GetString(2),
                    InstructorName = reader.IsDBNull(3) ? null : reader.GetString(3),
                    InstructorUserID = reader.IsDBNull(4) ? null : reader.GetInt32(4)
                };
                list.Add(c);
            }

            return list;
        }

        public void Add(Course c)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            string sql = @"INSERT INTO Courses (CourseCode, CourseName, InstructorName)
                           VALUES (@code, @name, @inst);";

            using var cmd = new SqliteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@code", (object?)c.CourseCode ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@name", c.CourseName);
            cmd.Parameters.AddWithValue("@inst", (object?)c.InstructorName ?? DBNull.Value);
            cmd.ExecuteNonQuery();
            c.CourseID = (int)conn.LastInsertRowId();
        }

        /// <returns>Number of rows updated (0 if the course no longer exists).</returns>
        public int Update(Course c)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            string sql = @"UPDATE Courses
                           SET CourseCode = @code,
                               CourseName = @name,
                               InstructorName = @inst
                           WHERE CourseID = @id;";

            using var cmd = new SqliteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@code", (object?)c.CourseCode ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@name", c.CourseName);
            cmd.Parameters.AddWithValue("@inst", (object?)c.InstructorName ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@id", c.CourseID);
            return cmd.ExecuteNonQuery();
        }

        /// <summary>Number of attendance records that belong to the course.</summary>
        public int CountAttendanceRecords(int courseId)
        {
            using var conn = Database.GetConnection();
            conn.Open();

            using var cmd = new SqliteCommand("SELECT COUNT(*) FROM Attendance WHERE CourseID = @id;", conn);
            cmd.Parameters.AddWithValue("@id", courseId);
            return Convert.ToInt32(cmd.ExecuteScalar());
        }

        public void AssignToInstructor(int userId, IReadOnlyCollection<int> courseIds, string instructorName)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            using var tx = conn.BeginTransaction();
            try
            {
                using (var clear = new SqliteCommand("UPDATE Courses SET InstructorUserID = NULL WHERE InstructorUserID = @user;", conn, tx))
                {
                    clear.Parameters.AddWithValue("@user", userId);
                    clear.ExecuteNonQuery();
                }
                foreach (int courseId in courseIds)
                {
                    using var assign = new SqliteCommand(
                        "UPDATE Courses SET InstructorUserID = @user, InstructorName = @name WHERE CourseID = @course;", conn, tx);
                    assign.Parameters.AddWithValue("@user", userId);
                    assign.Parameters.AddWithValue("@name", instructorName);
                    assign.Parameters.AddWithValue("@course", courseId);
                    assign.ExecuteNonQuery();
                }
                tx.Commit();
            }
            catch
            {
                tx.Rollback();
                throw;
            }
        }

        /// <summary>
        /// Deletes the course together with its attendance records in one transaction.
        /// If anything fails, the transaction is rolled back and nothing is deleted.
        /// </summary>
        /// <returns>Number of course rows deleted (0 if the course no longer exists).</returns>
        public int Delete(int courseId)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            using var tx = conn.BeginTransaction();

            try
            {
                // Rows that reference the course must go first (foreign keys are enforced).
                foreach (string table in DependentTables)
                {
                    using var cmd = new SqliteCommand($"DELETE FROM {table} WHERE CourseID = @id;", conn, tx);
                    cmd.Parameters.AddWithValue("@id", courseId);
                    cmd.ExecuteNonQuery();
                }

                int deleted;
                using (var cmd = new SqliteCommand("DELETE FROM Courses WHERE CourseID = @id;", conn, tx))
                {
                    cmd.Parameters.AddWithValue("@id", courseId);
                    deleted = cmd.ExecuteNonQuery();
                }

                tx.Commit();
                return deleted;
            }
            catch
            {
                tx.Rollback();
                throw;
            }
        }
    }
}
