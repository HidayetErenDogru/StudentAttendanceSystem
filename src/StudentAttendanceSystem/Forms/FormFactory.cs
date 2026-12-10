using System;
using System.Windows.Forms;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>
    /// Creates the application's windows with their services, so the main window does not
    /// need to know how services and repositories are built.
    /// </summary>
    public sealed class FormFactory
    {
        private readonly StudentService _students;
        private readonly CourseService _courses;
        private readonly EnrollmentService _enrollments;
        private readonly AttendanceService _attendance;

        public FormFactory(StudentService students, CourseService courses, EnrollmentService enrollments, AttendanceService attendance)
        {
            _students = students ?? throw new ArgumentNullException(nameof(students));
            _courses = courses ?? throw new ArgumentNullException(nameof(courses));
            _enrollments = enrollments ?? throw new ArgumentNullException(nameof(enrollments));
            _attendance = attendance ?? throw new ArgumentNullException(nameof(attendance));
        }

        public Form CreateStudentForm() => new StudentForm(_students);
        public Form CreateCourseForm() => new CourseForm(_courses, _enrollments);
        public Form CreateAttendanceForm() => new AttendanceForm(_courses, _attendance);
        public Form CreateHistoryForm() => new AttendanceHistoryForm(_courses, _attendance);
    }
}
