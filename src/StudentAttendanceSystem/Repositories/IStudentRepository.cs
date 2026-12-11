using System.Collections.Generic;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    /// <summary>Data access for students. Implementations contain SQL only, no business rules.</summary>
    public interface IStudentRepository
    {
        /// <summary>All students, ordered by full name.</summary>
        List<Student> GetAll();

        /// <summary>The student, or null if they do not exist.</summary>
        Student? GetById(int studentId);

        /// <summary>Students enrolled in at least one course of the instructor, ordered by full name.</summary>
        List<Student> GetByInstructor(int userId);

        /// <exception cref="DuplicateStudentNumberException">The student number is already in use.</exception>
        void Add(Student student);

        /// <returns>Number of rows updated (0 if the student no longer exists).</returns>
        /// <exception cref="DuplicateStudentNumberException">The student number belongs to another student.</exception>
        int Update(Student student);

        /// <summary>Deletes the student and their attendance in one transaction.</summary>
        /// <returns>Number of student rows deleted (0 if the student no longer exists).</returns>
        int Delete(int studentId);

        /// <summary>Number of attendance records that belong to the student.</summary>
        int CountAttendanceRecords(int studentId);
    }
}
