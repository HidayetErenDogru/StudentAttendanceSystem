using System;
using System.Collections.Generic;
using System.Data.SQLite;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    public class StudentRepository
    {
        public List<Student> GetAll()
        {
            var list = new List<Student>();

            using var conn = Database.GetConnection();
            conn.Open();
            string sql = "SELECT StudentID, StudentNumber, FullName, Department, ClassLevel, PhoneNumber FROM Students ORDER BY FullName";

            using var cmd = new SQLiteCommand(sql, conn);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var s = new Student
                {
                    StudentID = reader.GetInt32(0),
                    StudentNumber = reader.IsDBNull(1) ? null : reader.GetString(1),
                    FullName = reader.GetString(2),
                    Department = reader.IsDBNull(3) ? null : reader.GetString(3),
                    ClassLevel = reader.IsDBNull(4) ? null : reader.GetString(4),
                    PhoneNumber = reader.IsDBNull(5) ? null : reader.GetString(5)
                };
                list.Add(s);
            }

            return list;
        }

        public void Add(Student s)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            string sql = @"INSERT INTO Students (StudentNumber, FullName, Department, ClassLevel, PhoneNumber)
                           VALUES (@num, @name, @dep, @class, @phone);";

            using var cmd = new SQLiteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@num", (object)s.StudentNumber ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@name", s.FullName);
            cmd.Parameters.AddWithValue("@dep", (object)s.Department ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@class", (object)s.ClassLevel ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@phone", (object)s.PhoneNumber ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }

        public void Update(Student s)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            string sql = @"UPDATE Students
                           SET StudentNumber = @num,
                               FullName = @name,
                               Department = @dep,
                               ClassLevel = @class,
                               PhoneNumber = @phone 
                           WHERE StudentID = @id;";

            using var cmd = new SQLiteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@num", (object)s.StudentNumber ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@name", s.FullName);
            cmd.Parameters.AddWithValue("@dep", (object)s.Department ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@class", (object)s.ClassLevel ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@phone", (object)s.PhoneNumber ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@id", s.StudentID);
            cmd.ExecuteNonQuery();
        }

        /// <summary>Number of attendance records that belong to the student.</summary>
        public int CountAttendanceRecords(int studentId)
        {
            using var conn = Database.GetConnection();
            conn.Open();

            using var cmd = new SQLiteCommand("SELECT COUNT(*) FROM Attendance WHERE StudentID = @id;", conn);
            cmd.Parameters.AddWithValue("@id", studentId);
            return Convert.ToInt32(cmd.ExecuteScalar());
        }

        /// <summary>
        /// Deletes the student together with their attendance records in one transaction.
        /// If anything fails, the transaction is rolled back and nothing is deleted.
        /// </summary>
        /// <returns>Number of student rows deleted (0 if the student no longer exists).</returns>
        public int Delete(int studentId)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            using var tx = conn.BeginTransaction();

            try
            {
                using (var cmd = new SQLiteCommand("DELETE FROM Attendance WHERE StudentID = @id;", conn, tx))
                {
                    cmd.Parameters.AddWithValue("@id", studentId);
                    cmd.ExecuteNonQuery();
                }

                int deleted;
                using (var cmd = new SQLiteCommand("DELETE FROM Students WHERE StudentID = @id;", conn, tx))
                {
                    cmd.Parameters.AddWithValue("@id", studentId);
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
