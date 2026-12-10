using System;
using System.Collections.Generic;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>
    /// Creates the application's pages with their services, so the main window does not
    /// need to know how services and repositories are built.
    /// </summary>
    public sealed class PageFactory
    {
        private readonly StudentService _students;
        private readonly CourseService _courses;
        private readonly EnrollmentService _enrollments;
        private readonly AttendanceService _attendance;
        private readonly DashboardService _dashboard;
        private readonly IUserDialogs _dialogs;

        public PageFactory(StudentService students, CourseService courses, EnrollmentService enrollments,
            AttendanceService attendance, DashboardService dashboard, IUserDialogs dialogs)
        {
            _students = students ?? throw new ArgumentNullException(nameof(students));
            _courses = courses ?? throw new ArgumentNullException(nameof(courses));
            _enrollments = enrollments ?? throw new ArgumentNullException(nameof(enrollments));
            _attendance = attendance ?? throw new ArgumentNullException(nameof(attendance));
            _dashboard = dashboard ?? throw new ArgumentNullException(nameof(dashboard));
            _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        }

        public IUserDialogs Dialogs => _dialogs;

        public DashboardPage CreateDashboard() => new(_dashboard, _dialogs);
        public StudentsPage CreateStudents() => new(_students, _dialogs);
        public CoursesPage CreateCourses() => new(_courses, _dialogs);
        public EnrollmentsPage CreateEnrollments() => new(_enrollments, _courses, _dialogs);
        public AttendancePage CreateAttendance() => new(_courses, _attendance, _dialogs);
        public HistoryPage CreateHistory() => new(_courses, _attendance, _dialogs);

        /// <summary>Every page, in menu order.</summary>
        public IReadOnlyList<Page> CreateAll() => new Page[]
        {
            CreateDashboard(), CreateStudents(), CreateCourses(), CreateEnrollments(), CreateAttendance(), CreateHistory()
        };
    }
}
