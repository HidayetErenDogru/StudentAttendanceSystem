using System;
using System.Collections.Generic;
using System.Linq;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;

namespace StudentAttendanceSystem.Services
{
    /// <summary>One student in the enrollment list of a course.</summary>
    public sealed record EnrollmentOption(Student Student, bool Enrolled)
    {
        /// <summary>Text shown in the list, e.g. "20250101 - Ali Yılmaz".</summary>
        public override string ToString() => $"{Student.StudentNumber} - {Student.FullName}";
    }

    /// <summary>Use cases of the enrollment window: which students take a course. Administrators only.</summary>
    public class EnrollmentService
    {
        private readonly IEnrollmentRepository _enrollments;
        private readonly IStudentRepository _students;
        private readonly Authorizer _access;

        public EnrollmentService(IEnrollmentRepository enrollments, IStudentRepository students, Authorizer access)
        {
            _enrollments = enrollments ?? throw new ArgumentNullException(nameof(enrollments));
            _students = students ?? throw new ArgumentNullException(nameof(students));
            _access = access ?? throw new ArgumentNullException(nameof(access));
        }

        /// <summary>Every student, ordered by name, marked as enrolled or not in the course.</summary>
        public List<EnrollmentOption> GetOptions(int courseId)
        {
            _access.RequireCourse(Permission.ManageEnrollments, courseId);
            var enrolled = _enrollments.GetEnrolledStudentIds(courseId);
            return _students.GetAll().Select(s => new EnrollmentOption(s, enrolled.Contains(s.StudentID))).ToList();
        }

        /// <summary>
        /// Saves the course's students. Removing a student from a course hides them from new
        /// attendance sheets of that course; attendance already recorded stays in the history.
        /// </summary>
        public void Save(int courseId, IEnumerable<int> studentIds)
        {
            _access.RequireCourse(Permission.ManageEnrollments, courseId);
            var ids = studentIds.ToHashSet();
            var before = _enrollments.GetEnrolledStudentIds(courseId);
            _enrollments.SetEnrollments(courseId, ids);

            var added = ids.Except(before).ToList();
            var removed = before.Except(ids).ToList();
            if (added.Count + removed.Count > 0)
                _access.Audit.Record(AuditAction.EnrollmentsChanged, AuditOutcome.Success, "Course", courseId,
                    $"Added students: {AuditTrail.Ids(added)}; removed students: {AuditTrail.Ids(removed)}");
        }
    }
}
