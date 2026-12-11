using System;
using System.Collections.Generic;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Services
{
    /// <summary>Things a user can be allowed to do. Each role has a fixed set (see <see cref="RolePermissions"/>).</summary>
    public enum Permission
    {
        /// <summary>See the dashboard statistics (instructors: only of their own courses).</summary>
        ViewDashboard,
        /// <summary>See students (instructors: only students of their own courses).</summary>
        ViewStudents,
        /// <summary>Add, edit and delete students.</summary>
        ManageStudents,
        /// <summary>See courses (instructors: only their own courses).</summary>
        ViewCourses,
        /// <summary>Add, edit and delete courses.</summary>
        ManageCourses,
        /// <summary>Choose which students take a course.</summary>
        ManageEnrollments,
        /// <summary>Take and save attendance (instructors: only for their own courses).</summary>
        TakeAttendance,
        /// <summary>See the attendance history (instructors: only of their own courses).</summary>
        ViewHistory,
        /// <summary>Create, edit, deactivate and delete user accounts, and assign courses to instructors.</summary>
        ManageUsers,
        /// <summary>Access every course, not only the courses assigned to the user.</summary>
        AccessAllCourses,
        /// <summary>Read the audit log and check its integrity.</summary>
        ViewAuditLog,
        /// <summary>See the database recovery key and confirm that it is stored safely.</summary>
        ManageDatabaseSecurity,
        /// <summary>Back up the database and restore a backup.</summary>
        ManageBackups,
        /// <summary>See the notification outbox, send due messages, retry and cancel messages.</summary>
        ManageNotifications,
        /// <summary>Create and export reports (instructors: of their own courses).</summary>
        ExportReports
    }

    /// <summary>The fixed role-to-permission map. Administrators can do everything.</summary>
    public static class RolePermissions
    {
        private static readonly IReadOnlyDictionary<UserRole, HashSet<Permission>> Map = new Dictionary<UserRole, HashSet<Permission>>
        {
            [UserRole.Admin] = new HashSet<Permission>((Permission[])Enum.GetValues(typeof(Permission))),
            [UserRole.Instructor] = new HashSet<Permission>
            {
                Permission.ViewDashboard,
                Permission.ViewStudents,
                Permission.ViewCourses,
                Permission.TakeAttendance,
                Permission.ViewHistory,
                Permission.ExportReports
            }
        };

        /// <summary>True if the role has the permission. Unknown roles have none.</summary>
        public static bool Has(UserRole role, Permission permission) =>
            Map.TryGetValue(role, out var permissions) && permissions.Contains(permission);
    }

    /// <summary>Thrown when the signed-in user is not allowed to do something. Nothing was read or changed.</summary>
    public sealed class AccessDeniedException : UnauthorizedAccessException
    {
        public static string DefaultMessage => L.T("You do not have permission to do this.");

        public AccessDeniedException(string? message = null) : base(message ?? DefaultMessage)
        {
        }
    }

    /// <summary>
    /// The access checks of the service layer. Every check reads the signed-in account from the
    /// database again, so a role or activity change takes effect at once and a session object
    /// whose role was altered in memory grants nothing beyond the account's real role.
    /// Every refusal is written to the audit log before the exception is thrown.
    /// </summary>
    public sealed class Authorizer
    {
        private readonly IUserRepository _users;
        private readonly ICourseRepository _courses;
        private readonly SessionContext _session;

        public Authorizer(IUserRepository users, ICourseRepository courses, SessionContext session, AuditTrail audit)
        {
            Audit = audit ?? throw new ArgumentNullException(nameof(audit));
            _users = users ?? throw new ArgumentNullException(nameof(users));
            _courses = courses ?? throw new ArgumentNullException(nameof(courses));
            _session = session ?? throw new ArgumentNullException(nameof(session));
        }

        /// <summary>The audit trail the services write to.</summary>
        public AuditTrail Audit { get; }

        /// <summary>The signed-in user as stored in the database right now.</summary>
        /// <exception cref="AccessDeniedException">Nobody is signed in, or the account was deleted or deactivated.</exception>
        public UserSession CurrentUser() => Check(null, null, record: true);

        /// <summary>The current user, if they have the permission.</summary>
        /// <exception cref="AccessDeniedException">They do not.</exception>
        public UserSession Require(Permission permission) => Check(permission, null, record: true);

        /// <summary>
        /// The current user, if they have the permission for this course: administrators for every
        /// course, instructors only for the courses assigned to them.
        /// </summary>
        /// <exception cref="AccessDeniedException">They do not, or the course does not exist.</exception>
        public UserSession RequireCourse(Permission permission, int courseId) => Check(permission, courseId, record: true);

        /// <summary>The checks of the three methods above; a refusal is recorded unless asked not to.</summary>
        private UserSession Check(Permission? permission, int? courseId, bool record)
        {
            var session = _session.User;
            if (session == null)
                throw Deny(record, null, "Not signed in", permission, courseId, L.T("Sign in to continue."));
            if (_session.IsLocked)
                throw Deny(record, session, "Session locked", permission, courseId, L.T("The session is locked. Enter your password to continue."));

            var account = _users.GetById(session.UserID);
            if (account == null || !account.IsActive
                || !string.Equals(account.UserName, session.UserName, StringComparison.OrdinalIgnoreCase))
                throw Deny(record, session, account == null ? "Account no longer exists" : !account.IsActive ? "Account inactive" : "Session does not match the account",
                    permission, courseId, L.T("Your account is no longer active. Sign in again or contact an administrator."));

            // A temporary password (new account or reset by an administrator) opens nothing until it
            // is replaced: the sign-in window asks for a new one, and this holds without the window too.
            if (account.MustChangePassword)
                throw Deny(record, session, "Password change required", permission, courseId,
                    L.T("Your password must be changed first. Sign in again to choose a new password."));

            var user = new UserSession(account.UserID, account.UserName, account.DisplayName, account.Role);
            if (permission is Permission p && !RolePermissions.Has(user.Role, p))
                throw Deny(record, user, "Missing permission", permission, courseId, null);

            if (courseId is int id && !RolePermissions.Has(user.Role, Permission.AccessAllCourses))
            {
                var course = _courses.GetById(id);
                if (course == null || course.InstructorUserID != user.UserID)
                    throw Deny(record, user, course == null ? "Course does not exist" : "Course not assigned to the user",
                        permission, courseId, L.T("This course is not assigned to you."));
            }
            return user;
        }

        private AccessDeniedException Deny(bool record, UserSession? user, string reason, Permission? permission, int? courseId, string? message)
        {
            if (record)
            {
                string details = permission == null ? reason : $"{reason}: {permission}";
                Audit.RecordFor(user?.UserID, user?.UserName, AuditAction.AccessDenied, AuditOutcome.Denied,
                    courseId == null ? null : "Course", courseId, details);
            }
            return new AccessDeniedException(message);
        }

        /// <summary>
        /// The instructor whose courses limit what the user sees, or null when the user may see
        /// every course (administrators).
        /// </summary>
        public int? CourseScope(UserSession user) =>
            RolePermissions.Has(user.Role, Permission.AccessAllCourses) ? null : user.UserID;

        /// <summary>
        /// For the user interface: true if the current user has the permission. Never throws for
        /// access reasons and records nothing (asking is not an attempt).
        /// </summary>
        public bool Can(Permission permission)
        {
            try
            {
                Check(permission, null, record: false);
                return true;
            }
            catch (AccessDeniedException)
            {
                return false;
            }
        }
    }
}
