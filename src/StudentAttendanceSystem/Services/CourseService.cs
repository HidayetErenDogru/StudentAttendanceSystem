using System;
using System.Collections.Generic;
using System.Linq;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Services
{
    /// <summary>Use cases of the course management screen: validation and rules live here, not in the form.</summary>
    public class CourseService
    {
        private readonly ICourseRepository _courses;
        private readonly Authorizer _access;

        public CourseService(ICourseRepository courses, Authorizer access)
        {
            _courses = courses ?? throw new ArgumentNullException(nameof(courses));
            _access = access ?? throw new ArgumentNullException(nameof(access));
        }

        /// <summary>Administrators see every course; instructors only the courses assigned to them.</summary>
        public List<Course> GetAll()
        {
            var user = _access.Require(Permission.ViewCourses);
            var all = _courses.GetAll();
            return _access.CourseScope(user) is int instructor
                ? all.Where(c => c.InstructorUserID == instructor).ToList()
                : all;
        }

        public ServiceResult Add(Course input)
        {
            _access.Require(Permission.ManageCourses);
            var course = Normalize(input);
            var errors = InputValidator.ValidateCourse(course);
            if (errors.Count > 0) return Audited(AuditAction.CourseCreated, ServiceResult.Invalid(errors), null);

            _courses.Add(course);
            return Audited(AuditAction.CourseCreated, ServiceResult.Success(), course.CourseID);
        }

        public ServiceResult Update(Course input)
        {
            _access.Require(Permission.ManageCourses);
            var course = Normalize(input);
            var errors = InputValidator.ValidateCourse(course);
            if (errors.Count > 0) return Audited(AuditAction.CourseUpdated, ServiceResult.Invalid(errors), course.CourseID);

            var before = _courses.GetById(course.CourseID);
            return _courses.Update(course) == 0
                ? Audited(AuditAction.CourseUpdated, ServiceResult.NotFound(L.T("This course no longer exists. The list has been refreshed.")), course.CourseID)
                : Audited(AuditAction.CourseUpdated, ServiceResult.Success(), course.CourseID, ChangedFields(before, course));
        }

        /// <summary>How many attendance records would be deleted together with the course.</summary>
        public int CountAttendanceRecords(int courseId)
        {
            _access.Require(Permission.ManageCourses);
            return _courses.CountAttendanceRecords(courseId);
        }

        /// <summary>Deletes the course and all of its attendance in one transaction.</summary>
        public ServiceResult Delete(int courseId)
        {
            _access.Require(Permission.ManageCourses);
            return Audited(AuditAction.CourseDeleted, _courses.Delete(courseId) == 0
                ? ServiceResult.NotFound(L.T("This course no longer exists. The list has been refreshed."))
                : ServiceResult.Success(), courseId);
        }

        /// <summary>Writes the audit entry of a change and returns the result unchanged.</summary>
        private ServiceResult Audited(AuditAction action, ServiceResult result, int? courseId, string? details = null)
        {
            _access.Audit.Record(action, AuditTrail.OutcomeOf(result), "Course", courseId > 0 ? courseId : null,
                result.Succeeded ? details : AuditTrail.ReasonOf(result));
            return result;
        }

        /// <summary>Names of the changed fields.</summary>
        private static string ChangedFields(Course? before, Course after)
        {
            if (before == null) return "Fields changed";
            var names = new List<string>();
            if (before.CourseCode != after.CourseCode) names.Add("course code");
            if (before.CourseName != after.CourseName) names.Add("course name");
            if (before.InstructorName != after.InstructorName) names.Add("instructor name");
            return names.Count == 0 ? "No fields changed" : "Changed: " + string.Join(", ", names);
        }

        /// <summary>
        /// Course name is trimmed; empty optional fields become NULL. The assigned instructor
        /// account is not taken from the input: it is only changed through user management.
        /// </summary>
        private static Course Normalize(Course c) => new()
        {
            CourseID = c.CourseID,
            CourseCode = InputValidator.TextOrNull(c.CourseCode),
            CourseName = (c.CourseName ?? "").Trim(),
            InstructorName = InputValidator.TextOrNull(c.InstructorName)
        };
    }
}
