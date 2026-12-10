using System;
using System.Collections.Generic;
using System.Data.SQLite;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    public class CourseRepository
    {
        public List<Course> GetAll()
        {
            var list = new List<Course>();

            using var conn = Database.GetConnection();
            conn.Open();
            string sql = "SELECT CourseID, CourseCode, CourseName, InstructorName FROM Courses ORDER BY CourseName";

            using var cmd = new SQLiteCommand(sql, conn);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var c = new Course
                {
                    CourseID = reader.GetInt32(0),
                    CourseCode = reader.IsDBNull(1) ? null : reader.GetString(1),
                    CourseName = reader.GetString(2),
                    InstructorName = reader.IsDBNull(3) ? null : reader.GetString(3)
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

            using var cmd = new SQLiteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@code", (object)c.CourseCode ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@name", c.CourseName);
            cmd.Parameters.AddWithValue("@inst", (object)c.InstructorName ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }

        public void Update(Course c)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            string sql = @"UPDATE Courses
                           SET CourseCode = @code,
                               CourseName = @name,
                               InstructorName = @inst
                           WHERE CourseID = @id;";

            using var cmd = new SQLiteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@code", (object)c.CourseCode ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@name", c.CourseName);
            cmd.Parameters.AddWithValue("@inst", (object)c.InstructorName ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@id", c.CourseID);
            cmd.ExecuteNonQuery();
        }

        public void Delete(int courseId)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            string sql = "DELETE FROM Courses WHERE CourseID = @id;";

            using var cmd = new SQLiteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@id", courseId);
            cmd.ExecuteNonQuery();
        }
    }
}
