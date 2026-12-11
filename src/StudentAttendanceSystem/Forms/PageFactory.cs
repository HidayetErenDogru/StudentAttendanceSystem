using System;
using System.Collections.Generic;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>
    /// Creates the application's pages with their services, so the main window does not
    /// need to know how services and repositories are built. Only the pages the signed-in
    /// user may use are created; the services check every call again.
    /// </summary>
    public sealed class PageFactory
    {
        private readonly Authorizer _access;
        private readonly StudentService _students;
        private readonly CourseService _courses;
        private readonly EnrollmentService _enrollments;
        private readonly AttendanceService _attendance;
        private readonly DashboardService _dashboard;
        private readonly UserService _users;
        private readonly AuditLogService _auditLog;
        private readonly DatabaseSecurityService _security;
        private readonly BackupService _backups;
        private readonly NotificationService _notifications;
        private readonly ReportService _reports;
        private readonly IUserDialogs _dialogs;

        public PageFactory(Authorizer access, StudentService students, CourseService courses, EnrollmentService enrollments,
            AttendanceService attendance, DashboardService dashboard, UserService users, AuditLogService auditLog, DatabaseSecurityService security, BackupService backups, NotificationService notifications, ReportService reports, IUserDialogs dialogs)
        {
            _access = access ?? throw new ArgumentNullException(nameof(access));
            _students = students ?? throw new ArgumentNullException(nameof(students));
            _courses = courses ?? throw new ArgumentNullException(nameof(courses));
            _enrollments = enrollments ?? throw new ArgumentNullException(nameof(enrollments));
            _attendance = attendance ?? throw new ArgumentNullException(nameof(attendance));
            _dashboard = dashboard ?? throw new ArgumentNullException(nameof(dashboard));
            _users = users ?? throw new ArgumentNullException(nameof(users));
            _auditLog = auditLog ?? throw new ArgumentNullException(nameof(auditLog));
            _security = security ?? throw new ArgumentNullException(nameof(security));
            _backups = backups ?? throw new ArgumentNullException(nameof(backups));
            _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
            _reports = reports ?? throw new ArgumentNullException(nameof(reports));
            _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        }

        public IUserDialogs Dialogs => _dialogs;

        public DatabaseSecurityService Security => _security;

        public NotificationService Notifications => _notifications;

        public DashboardPage CreateDashboard() => new(_dashboard, _dialogs);
        public StudentsPage CreateStudents() => new(_students, _dialogs, readOnly: !_access.Can(Permission.ManageStudents));
        public CoursesPage CreateCourses() => new(_courses, _dialogs,
            readOnly: !_access.Can(Permission.ManageCourses), canManageEnrollments: _access.Can(Permission.ManageEnrollments));
        public EnrollmentsPage CreateEnrollments() => new(_enrollments, _courses, _dialogs);
        public AttendancePage CreateAttendance() => new(_courses, _attendance, _dialogs);
        public HistoryPage CreateHistory() => new(_courses, _attendance, _dialogs);
        public UsersPage CreateUsers() => new(_users, _access.CurrentUser().UserID, _dialogs);
        public AuditLogPage CreateAuditLog() => new(_auditLog, _dialogs);
        public BackupPage CreateBackup() => new(_backups, _security, _dialogs);
        public NotificationsPage CreateNotifications() => new(_notifications, _dialogs);
        public ReportsPage CreateReports() => new(_reports, _courses, _dialogs);

        /// <summary>The pages the signed-in user may open, in menu order.</summary>
        public IReadOnlyList<Page> CreateAll()
        {
            var pages = new List<Page>();
            if (_access.Can(Permission.ViewDashboard)) pages.Add(CreateDashboard());
            if (_access.Can(Permission.ViewStudents)) pages.Add(CreateStudents());
            if (_access.Can(Permission.ViewCourses)) pages.Add(CreateCourses());
            if (_access.Can(Permission.ManageEnrollments)) pages.Add(CreateEnrollments());
            if (_access.Can(Permission.TakeAttendance)) pages.Add(CreateAttendance());
            if (_access.Can(Permission.ViewHistory)) pages.Add(CreateHistory());
            if (_access.Can(Permission.ExportReports)) pages.Add(CreateReports());
            if (_access.Can(Permission.ManageUsers)) pages.Add(CreateUsers());
            if (_access.Can(Permission.ManageNotifications)) pages.Add(CreateNotifications());
            if (_access.Can(Permission.ViewAuditLog)) pages.Add(CreateAuditLog());
            if (_access.Can(Permission.ManageBackups)) pages.Add(CreateBackup());
            return pages;
        }
    }
}
