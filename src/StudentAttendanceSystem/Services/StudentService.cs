using System;
using System.Collections.Generic;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;

namespace StudentAttendanceSystem.Services
{
    /// <summary>Use cases of the student management screen: validation and rules live here, not in the form.</summary>
    public class StudentService
    {
        private readonly IStudentRepository _students;

        public StudentService(IStudentRepository students)
        {
            _students = students ?? throw new ArgumentNullException(nameof(students));
        }

        public List<Student> GetAll() => _students.GetAll();

        public ServiceResult Add(Student input)
        {
            var student = Normalize(input);
            var errors = InputValidator.ValidateStudent(student);
            if (errors.Count > 0) return ServiceResult.Invalid(errors);

            try
            {
                _students.Add(student);
                return ServiceResult.Success();
            }
            catch (DuplicateStudentNumberException)
            {
                return ServiceResult.Duplicate($"Student number {student.StudentNumber} is already registered.");
            }
        }

        public ServiceResult Update(Student input)
        {
            var student = Normalize(input);
            var errors = InputValidator.ValidateStudent(student);
            if (errors.Count > 0) return ServiceResult.Invalid(errors);

            try
            {
                return _students.Update(student) == 0
                    ? ServiceResult.NotFound("This student no longer exists. The list has been refreshed.")
                    : ServiceResult.Success();
            }
            catch (DuplicateStudentNumberException)
            {
                return ServiceResult.Duplicate($"Student number {student.StudentNumber} belongs to another student.");
            }
        }

        /// <summary>How many attendance records would be deleted together with the student.</summary>
        public int CountAttendanceRecords(int studentId) => _students.CountAttendanceRecords(studentId);

        /// <summary>Deletes the student and all of their attendance in one transaction.</summary>
        public ServiceResult Delete(int studentId) =>
            _students.Delete(studentId) == 0
                ? ServiceResult.NotFound("This student no longer exists. The list has been refreshed.")
                : ServiceResult.Success();

        /// <summary>Required fields are trimmed; empty optional fields become NULL.</summary>
        private static Student Normalize(Student s) => new()
        {
            StudentID = s.StudentID,
            StudentNumber = (s.StudentNumber ?? "").Trim(),
            FullName = (s.FullName ?? "").Trim(),
            Department = InputValidator.TextOrNull(s.Department),
            ClassLevel = InputValidator.TextOrNull(s.ClassLevel),
            PhoneNumber = InputValidator.TextOrNull(s.PhoneNumber)
        };
    }
}
