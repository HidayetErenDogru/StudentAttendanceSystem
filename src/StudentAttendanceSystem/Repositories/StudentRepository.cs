using System;
using System.Collections.Generic;
using System.Data.SQLite;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    public class StudentRepository : IStudentRepository
    {
        /// <summary>Tables with a StudentID foreign key (fixed names, never user input).</summary>
        private static readonly string[] DependentTables = { "Attendance", "Enrollments", "Notifications" };

        public List<Student> GetAll() =>
            Query("SELECT StudentID, StudentNumber, FullName, Department, ClassLevel, PhoneNumber FROM Students ORDER BY FullName", null);

        public Student? GetById(int studentId) =>
            Query("SELECT StudentID, StudentNumber, FullName, Department, ClassLevel, PhoneNumber FROM Students WHERE StudentID = @user", studentId) is { Count: 1 } list ? list[0] : null;

        public List<Student> GetByInstructor(int userId) =>
            Query(@"SELECT StudentID, StudentNumber, FullName, Department, ClassLevel, PhoneNumber FROM Students
                    WHERE StudentID IN (SELECT E.StudentID FROM Enrollments E
                                        JOIN Courses C ON C.CourseID = E.CourseID
                                        WHERE C.InstructorUserID = @user)
                    ORDER BY FullName", userId);

        private static List<Student> Query(string sql, int? userId)
        {
            var list = new List<Student>();

            using var conn = Database.GetConnection();
            conn.Open();

            using var cmd = new SQLiteCommand(sql, conn);
            if (userId != null) cmd.Parameters.AddWithValue("@user", userId.Value);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var s = new Student
                {
                    StudentID = reader.GetInt32(0),
                    StudentNumber = reader.IsDBNull(1) ? "" : reader.GetString(1),
                    FullName = reader.GetString(2),
                    Department = reader.IsDBNull(3) ? null : reader.GetString(3),
                    ClassLevel = reader.IsDBNull(4) ? null : reader.GetString(4),
                    PhoneNumber = reader.IsDBNull(5) ? null : reader.GetString(5)
                };
                list.Add(s);
            }

            return list;
        }

        /// <exception cref="DuplicateStudentNumberException">The student number is already in use.</exception>
        public void Add(Student s)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            string sql = @"INSERT INTO Students (StudentNumber, FullName, Department, ClassLevel, PhoneNumber)
                           VALUES (@num, @name, @dep, @class, @phone);";

            using var cmd = new SQLiteCommand(sql, conn);
            AddStudentParameters(cmd, s);
            ExecuteTranslatingDuplicates(cmd, s);
            s.StudentID = (int)conn.LastInsertRowId;
        }

        /// <returns>Number of rows updated (0 if the student no longer exists).</returns>
        /// <exception cref="DuplicateStudentNumberException">The student number belongs to another student.</exception>
        public int Update(Student s)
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
            AddStudentParameters(cmd, s);
            cmd.Parameters.AddWithValue("@id", s.StudentID);
            return ExecuteTranslatingDuplicates(cmd, s);
        }

        private static void AddStudentParameters(SQLiteCommand cmd, Student s)
        {
            cmd.Parameters.AddWithValue("@num", (object?)s.StudentNumber ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@name", s.FullName);
            cmd.Parameters.AddWithValue("@dep", (object?)s.Department ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@class", (object?)s.ClassLevel ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@phone", (object?)s.PhoneNumber ?? DBNull.Value);
        }

        private static int ExecuteTranslatingDuplicates(SQLiteCommand cmd, Student s)
        {
            try
            {
                return cmd.ExecuteNonQuery();
            }
            catch (SQLiteException ex) when (IsDuplicateStudentNumber(ex))
            {
                throw new DuplicateStudentNumberException(s.StudentNumber, ex);
            }
        }

        private static bool IsDuplicateStudentNumber(SQLiteException ex) =>
            (ex.ResultCode == SQLiteErrorCode.Constraint || ex.ResultCode == SQLiteErrorCode.Constraint_Unique)
            && ex.Message.Contains("Students.StudentNumber", StringComparison.OrdinalIgnoreCase);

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
                // Rows that reference the student must go first (foreign keys are enforced).
                foreach (string table in DependentTables)
                {
                    using var cmd = new SQLiteCommand($"DELETE FROM {table} WHERE StudentID = @id;", conn, tx);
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
