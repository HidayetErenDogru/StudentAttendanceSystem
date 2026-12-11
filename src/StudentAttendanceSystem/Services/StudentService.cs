using System;
using System.Collections.Generic;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Services
{
    /// <summary>Use cases of the student management screen: validation and rules live here, not in the form.</summary>
    public class StudentService
    {
        private readonly IStudentRepository _students;
        private readonly Authorizer _access;

        public StudentService(IStudentRepository students, Authorizer access)
        {
            _students = students ?? throw new ArgumentNullException(nameof(students));
            _access = access ?? throw new ArgumentNullException(nameof(access));
        }

        /// <summary>Administrators see every student; instructors only the students of their own courses.</summary>
        public List<Student> GetAll()
        {
            var user = _access.Require(Permission.ViewStudents);
            return _access.CourseScope(user) is int instructor ? _students.GetByInstructor(instructor) : _students.GetAll();
        }

        public ServiceResult Add(Student input)
        {
            _access.Require(Permission.ManageStudents);
            var student = Normalize(input);
            var errors = InputValidator.ValidateStudent(student);
            if (errors.Count > 0) return Audited(AuditAction.StudentCreated, ServiceResult.Invalid(errors), null);

            try
            {
                _students.Add(student);
                return Audited(AuditAction.StudentCreated, ServiceResult.Success(), student.StudentID);
            }
            catch (DuplicateStudentNumberException)
            {
                return Audited(AuditAction.StudentCreated, ServiceResult.Duplicate(L.F("Student number {0} is already registered.", student.StudentNumber)), null);
            }
        }

        public ServiceResult Update(Student input)
        {
            _access.Require(Permission.ManageStudents);
            var student = Normalize(input);
            var errors = InputValidator.ValidateStudent(student);
            if (errors.Count > 0) return Audited(AuditAction.StudentUpdated, ServiceResult.Invalid(errors), student.StudentID);

            var before = _students.GetById(student.StudentID);
            try
            {
                return _students.Update(student) == 0
                    ? Audited(AuditAction.StudentUpdated, ServiceResult.NotFound(L.T("This student no longer exists. The list has been refreshed.")), student.StudentID)
                    : Audited(AuditAction.StudentUpdated, ServiceResult.Success(), student.StudentID, ChangedFields(before, student));
            }
            catch (DuplicateStudentNumberException)
            {
                return Audited(AuditAction.StudentUpdated, ServiceResult.Duplicate(L.F("Student number {0} belongs to another student.", student.StudentNumber)), student.StudentID);
            }
        }

        /// <summary>How many attendance records would be deleted together with the student.</summary>
        public int CountAttendanceRecords(int studentId)
        {
            _access.Require(Permission.ManageStudents);
            return _students.CountAttendanceRecords(studentId);
        }

        /// <summary>Deletes the student and all of their attendance in one transaction.</summary>
        public ServiceResult Delete(int studentId)
        {
            _access.Require(Permission.ManageStudents);
            return Audited(AuditAction.StudentDeleted, _students.Delete(studentId) == 0
                ? ServiceResult.NotFound(L.T("This student no longer exists. The list has been refreshed."))
                : ServiceResult.Success(), studentId);
        }

        /// <summary>Writes the audit entry of a change and returns the result unchanged.</summary>
        private ServiceResult Audited(AuditAction action, ServiceResult result, int? studentId, string? details = null)
        {
            _access.Audit.Record(action, AuditTrail.OutcomeOf(result), "Student", studentId > 0 ? studentId : null,
                result.Succeeded ? details : AuditTrail.ReasonOf(result));
            return result;
        }

        /// <summary>Names of the changed fields, never their values (they are personal data).</summary>
        private static string ChangedFields(Student? before, Student after)
        {
            if (before == null) return "Fields changed";
            var names = new List<string>();
            if (before.StudentNumber != after.StudentNumber) names.Add("student number");
            if (before.FullName != after.FullName) names.Add("full name");
            if (before.Department != after.Department) names.Add("department");
            if (before.ClassLevel != after.ClassLevel) names.Add("class level");
            if (before.PhoneNumber != after.PhoneNumber) names.Add("phone number");
            return names.Count == 0 ? "No fields changed" : "Changed: " + string.Join(", ", names);
        }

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
