using System;
using System.Collections.Generic;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;

namespace StudentAttendanceSystem.Services
{
    /// <summary>Use cases of the course management screen: validation and rules live here, not in the form.</summary>
    public class CourseService
    {
        private readonly ICourseRepository _courses;

        public CourseService(ICourseRepository courses)
        {
            _courses = courses ?? throw new ArgumentNullException(nameof(courses));
        }

        public List<Course> GetAll() => _courses.GetAll();

        public ServiceResult Add(Course input)
        {
            var course = Normalize(input);
            var errors = InputValidator.ValidateCourse(course);
            if (errors.Count > 0) return ServiceResult.Invalid(errors);

            _courses.Add(course);
            return ServiceResult.Success();
        }

        public ServiceResult Update(Course input)
        {
            var course = Normalize(input);
            var errors = InputValidator.ValidateCourse(course);
            if (errors.Count > 0) return ServiceResult.Invalid(errors);

            return _courses.Update(course) == 0
                ? ServiceResult.NotFound("This course no longer exists. The list has been refreshed.")
                : ServiceResult.Success();
        }

        /// <summary>How many attendance records would be deleted together with the course.</summary>
        public int CountAttendanceRecords(int courseId) => _courses.CountAttendanceRecords(courseId);

        /// <summary>Deletes the course and all of its attendance in one transaction.</summary>
        public ServiceResult Delete(int courseId) =>
            _courses.Delete(courseId) == 0
                ? ServiceResult.NotFound("This course no longer exists. The list has been refreshed.")
                : ServiceResult.Success();

        /// <summary>Course name is trimmed; empty optional fields become NULL.</summary>
        private static Course Normalize(Course c) => new()
        {
            CourseID = c.CourseID,
            CourseCode = InputValidator.TextOrNull(c.CourseCode),
            CourseName = (c.CourseName ?? "").Trim(),
            InstructorName = InputValidator.TextOrNull(c.InstructorName)
        };
    }
}
