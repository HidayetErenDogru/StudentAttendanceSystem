using System;
using System.Collections.Generic;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;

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
        AccessAllCourses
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
                Permission.ViewHistory
            }
        };

        /// <summary>True if the role has the permission. Unknown roles have none.</summary>
        public static bool Has(UserRole role, Permission permission) =>
            Map.TryGetValue(role, out var permissions) && permissions.Contains(permission);
    }

    /// <summary>Thrown when the signed-in user is not allowed to do something. Nothing was read or changed.</summary>
    public sealed class AccessDeniedException : UnauthorizedAccessException
    {
        public const string DefaultMessage = "You do not have permission to do this.";

        public AccessDeniedException(string? message = null) : base(message ?? DefaultMessage)
        {
        }
    }

    /// <summary>
    /// The access checks of the service layer. Every check reads the signed-in account from the
    /// database again, so a role or activity change takes effect at once and a session object
    /// whose role was altered in memory grants nothing beyond the account's real role.
    /// </summary>
    public sealed class Authorizer
    {
        private readonly IUserRepository _users;
        private readonly ICourseRepository _courses;
        private readonly SessionContext _session;

        public Authorizer(IUserRepository users, ICourseRepository courses, SessionContext session)
        {
            _users = users ?? throw new ArgumentNullException(nameof(users));
            _courses = courses ?? throw new ArgumentNullException(nameof(courses));
            _session = session ?? throw new ArgumentNullException(nameof(session));
        }

        /// <summary>The signed-in user as stored in the database right now.</summary>
        /// <exception cref="AccessDeniedException">Nobody is signed in, or the account was deleted or deactivated.</exception>
        public UserSession CurrentUser()
        {
            var session = _session.User ?? throw new AccessDeniedException("Sign in to continue.");
            var account = _users.GetById(session.UserID);
            if (account == null || !account.IsActive
                || !string.Equals(account.UserName, session.UserName, StringComparison.OrdinalIgnoreCase))
                throw new AccessDeniedException("Your account is no longer active. Sign in again or contact an administrator.");
            return new UserSession(account.UserID, account.UserName, account.DisplayName, account.Role);
        }

        /// <summary>The current user, if they have the permission.</summary>
        /// <exception cref="AccessDeniedException">They do not.</exception>
        public UserSession Require(Permission permission)
        {
            var user = CurrentUser();
            if (!RolePermissions.Has(user.Role, permission)) throw new AccessDeniedException();
            return user;
        }

        /// <summary>
        /// The current user, if they have the permission for this course: administrators for every
        /// course, instructors only for the courses assigned to them.
        /// </summary>
        /// <exception cref="AccessDeniedException">They do not, or the course does not exist.</exception>
        public UserSession RequireCourse(Permission permission, int courseId)
        {
            var user = Require(permission);
            if (RolePermissions.Has(user.Role, Permission.AccessAllCourses)) return user;
            var course = _courses.GetById(courseId);
            if (course == null || course.InstructorUserID != user.UserID)
                throw new AccessDeniedException("This course is not assigned to you.");
            return user;
        }

        /// <summary>
        /// The instructor whose courses limit what the user sees, or null when the user may see
        /// every course (administrators).
        /// </summary>
        public int? CourseScope(UserSession user) =>
            RolePermissions.Has(user.Role, Permission.AccessAllCourses) ? null : user.UserID;

        /// <summary>For the user interface: true if the current user has the permission (never throws for access reasons).</summary>
        public bool Can(Permission permission)
        {
            try
            {
                Require(permission);
                return true;
            }
            catch (AccessDeniedException)
            {
                return false;
            }
        }
    }
}
