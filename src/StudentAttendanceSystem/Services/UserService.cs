using System;
using System.Collections.Generic;
using System.Linq;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Services
{
    /// <summary>One account in the user list. Password and recovery hashes are never handed out.</summary>
    public sealed record UserSummary(
        int UserID, string UserName, string DisplayName, UserRole Role, bool IsActive,
        bool MustChangePassword, bool IsLockedOut, DateTime? LastLoginAt, int AssignedCourses)
    {
        public string RoleText => Role == UserRole.Admin ? "Administrator" : "Instructor";

        public string StatusText => !IsActive ? "Inactive" : IsLockedOut ? "Locked" : MustChangePassword ? "Password change due" : "Active";
    }

    /// <summary>Result of creating an account or resetting a password: the one-time temporary password.</summary>
    public sealed record TemporaryPasswordResult(ServiceResult Result, string? TemporaryPassword, int? UserID = null);

    /// <summary>A course in the assignment list of an instructor.</summary>
    public sealed record CourseAssignment(Course Course, bool Assigned, string? OtherInstructor)
    {
        public override string ToString()
        {
            string name = string.IsNullOrEmpty(Course.CourseCode) ? Course.CourseName : $"{Course.CourseCode} - {Course.CourseName}";
            return OtherInstructor == null ? name : L.F("{0} (now: {1})", name, OtherInstructor);
        }
    }

    /// <summary>
    /// User management for administrators: accounts, roles, temporary passwords and the
    /// courses of each instructor. At least one active administrator always remains.
    /// </summary>
    public class UserService
    {
        public static string LastAdministratorMessage => L.T(
            "At least one active administrator is required. Make another account an active administrator first.");

        /// <summary>The refusals that protect the signed-in user's own account (English keys; compared translated).</summary>
        private static readonly string[] OwnAccountMessages =
        [
            "You can not change your own role or deactivate your own account. Ask another administrator.",
            "Use \"Change password\" to change your own password.",
            "You can not delete your own account."
        ];

        private readonly IUserRepository _users;
        private readonly ICourseRepository _courses;
        private readonly PasswordHasher _hasher;
        private readonly Authorizer _access;
        private readonly TimeProvider _clock;

        public UserService(IUserRepository users, ICourseRepository courses, PasswordHasher hasher, Authorizer access, TimeProvider? clock = null)
        {
            _users = users ?? throw new ArgumentNullException(nameof(users));
            _courses = courses ?? throw new ArgumentNullException(nameof(courses));
            _hasher = hasher ?? throw new ArgumentNullException(nameof(hasher));
            _access = access ?? throw new ArgumentNullException(nameof(access));
            _clock = clock ?? TimeProvider.System;
        }

        private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

        public List<UserSummary> GetAll()
        {
            _access.Require(Permission.ManageUsers);
            var courseCounts = _courses.GetAll()
                .Where(c => c.InstructorUserID != null)
                .GroupBy(c => c.InstructorUserID!.Value)
                .ToDictionary(g => g.Key, g => g.Count());
            var now = UtcNow;
            return _users.GetAll().Select(u => new UserSummary(
                u.UserID, u.UserName, u.DisplayName, u.Role, u.IsActive, u.MustChangePassword,
                u.LockoutUntil != null && u.LockoutUntil > now, u.LastLoginAt,
                courseCounts.TryGetValue(u.UserID, out int n) ? n : 0)).ToList();
        }

        // ---- public operations: each one is written to the audit log -------------------------

        /// <summary>
        /// Creates an account with a random temporary password, which has to be changed at the
        /// first sign-in. The password is returned once and only its hash is stored.
        /// </summary>
        public TemporaryPasswordResult Create(string? userName, string? displayName, UserRole role)
        {
            var result = CreateCore(userName, displayName, role);
            Audit(AuditAction.UserCreated, result.Result, result.UserID, $"Role: {role}");
            return result;
        }

        /// <summary>Changes the name, role or activity of an account.</summary>
        public ServiceResult Update(int userId, string? displayName, UserRole role, bool isActive)
        {
            var before = _users.GetById(userId);
            var result = UpdateCore(userId, displayName, role, isActive);
            if (!result.Succeeded || before == null)
            {
                Audit(AuditAction.UserUpdated, result, userId, $"Attempted role: {role}, active: {(isActive ? "yes" : "no")}");
                return result;
            }

            bool any = false;
            if (before.DisplayName != (displayName ?? "").Trim())
            {
                Audit(AuditAction.UserUpdated, result, userId, "Changed: display name");
                any = true;
            }
            if (before.Role != role)
            {
                Audit(AuditAction.UserRoleChanged, result, userId, $"Role: {before.Role} to {role}");
                any = true;
            }
            if (before.IsActive != isActive)
            {
                Audit(isActive ? AuditAction.UserActivated : AuditAction.UserDeactivated, result, userId, null);
                any = true;
            }
            if (!any) Audit(AuditAction.UserUpdated, result, userId, "No fields changed");
            return result;
        }

        /// <summary>
        /// Gives the account a new random temporary password, which has to be changed at the next
        /// sign-in. Also lifts a lockout. Administrators change their own password themselves.
        /// </summary>
        public TemporaryPasswordResult ResetPassword(int userId)
        {
            var result = ResetPasswordCore(userId);
            Audit(AuditAction.UserPasswordReset, result.Result, userId, "Temporary password issued, change required");
            return result;
        }

        /// <summary>Deletes an account. Its courses stay, without an assigned instructor.</summary>
        public ServiceResult Delete(int userId)
        {
            var before = _users.GetById(userId);
            var result = DeleteCore(userId);
            Audit(AuditAction.UserDeleted, result, userId, before == null ? null : $"Role: {before.Role}");
            return result;
        }

        /// <summary>
        /// Makes <paramref name="courseIds"/> exactly the courses of the instructor. A course has
        /// one instructor, so a course taken from another instructor is no longer theirs.
        /// </summary>
        public ServiceResult AssignCourses(int userId, IEnumerable<int> courseIds)
        {
            ArgumentNullException.ThrowIfNull(courseIds);
            var ids = courseIds.Distinct().ToList();
            var result = AssignCoursesCore(userId, ids);
            Audit(AuditAction.CoursesAssigned, result, userId, $"Courses: {AuditTrail.Ids(ids)}");
            return result;
        }

        /// <summary>
        /// The audit entry of an operation. Failures name the rule that refused it; the details
        /// of a success are given by the caller. Passwords never appear.
        /// </summary>
        private void Audit(AuditAction action, ServiceResult result, int? userId, string? details)
        {
            string? reason = result.Succeeded ? null
                : result.Errors.Contains(LastAdministratorMessage) ? "Refused: last active administrator"
                : result.Errors.Any(e => OwnAccountMessages.Any(m => e == L.T(m))) ? "Refused: own account"
                : AuditTrail.ReasonOf(result);
            _access.Audit.Record(action, AuditTrail.OutcomeOf(result), "User", userId > 0 ? userId : null,
                reason == null ? details : details == null ? reason : $"{reason}. {details}");
        }

        // ---- the operations themselves --------------------------------------------------------

        /// <summary>
        /// Creates an account with a random temporary password, which has to be changed at the
        /// first sign-in. The password is returned once and only its hash is stored.
        /// </summary>
        private TemporaryPasswordResult CreateCore(string? userName, string? displayName, UserRole role)
        {
            _access.Require(Permission.ManageUsers);
            string name = (userName ?? "").Trim();
            string display = (displayName ?? "").Trim();
            var errors = AuthService.ValidateUserName(name);
            errors.AddRange(ValidateDisplayName(display));
            if (!Enum.IsDefined(role)) errors.Add(L.T("Choose a valid role."));
            if (errors.Count > 0) return new(ServiceResult.Invalid(errors), null);

            string temporary = NewTemporaryPassword(name);
            var account = new UserAccount
            {
                UserName = name,
                DisplayName = display,
                Role = role,
                PasswordHash = _hasher.Hash(temporary),
                IsActive = true,
                MustChangePassword = true,
                CreatedAt = UtcNow
            };
            try
            {
                _users.Add(account);
            }
            catch (DuplicateUserNameException)
            {
                return new(ServiceResult.Duplicate(L.F("The user name {0} is already in use.", name)), null);
            }
            return new(ServiceResult.Success(), temporary, account.UserID);
        }

        /// <summary>Changes the name, role or activity of an account.</summary>
        private ServiceResult UpdateCore(int userId, string? displayName, UserRole role, bool isActive)
        {
            var current = _access.Require(Permission.ManageUsers);
            string display = (displayName ?? "").Trim();
            var errors = ValidateDisplayName(display);
            if (!Enum.IsDefined(role)) errors.Add(L.T("Choose a valid role."));
            if (errors.Count > 0) return ServiceResult.Invalid(errors);

            var target = _users.GetById(userId);
            if (target == null) return NotFound();

            bool losesAdmin = target.Role == UserRole.Admin && target.IsActive && (role != UserRole.Admin || !isActive);
            if (userId == current.UserID && (role != target.Role || !isActive))
                return ServiceResult.Invalid([L.T("You can not change your own role or deactivate your own account. Ask another administrator.")]);
            if (losesAdmin && _users.CountActiveAdministrators() <= 1)
                return ServiceResult.Invalid([LastAdministratorMessage]);

            try
            {
                if (_users.Update(userId, display, role, isActive) == 0) return NotFound();
            }
            catch (LastAdministratorException)
            {
                return ServiceResult.Invalid([LastAdministratorMessage]);
            }

            // The courses of an instructor show the account's current name.
            if (display != target.DisplayName)
            {
                var own = _courses.GetAll().Where(c => c.InstructorUserID == userId).Select(c => c.CourseID).ToList();
                if (own.Count > 0) _courses.AssignToInstructor(userId, own, display);
            }
            return ServiceResult.Success();
        }

        /// <summary>
        /// Gives the account a new random temporary password, which has to be changed at the next
        /// sign-in. Also lifts a lockout. Administrators change their own password themselves.
        /// </summary>
        private TemporaryPasswordResult ResetPasswordCore(int userId)
        {
            var current = _access.Require(Permission.ManageUsers);
            if (userId == current.UserID)
                return new(ServiceResult.Invalid([L.T("Use \"Change password\" to change your own password.")]), null);
            var target = _users.GetById(userId);
            if (target == null) return new(NotFound(), null);

            string temporary = NewTemporaryPassword(target.UserName);
            _users.SetPassword(userId, _hasher.Hash(temporary), mustChangePassword: true);
            return new(ServiceResult.Success(), temporary, userId);
        }

        /// <summary>Deletes an account. Its courses stay, without an assigned instructor.</summary>
        private ServiceResult DeleteCore(int userId)
        {
            var current = _access.Require(Permission.ManageUsers);
            if (userId == current.UserID)
                return ServiceResult.Invalid([L.T("You can not delete your own account.")]);
            var target = _users.GetById(userId);
            if (target == null) return NotFound();
            if (target.Role == UserRole.Admin && target.IsActive && _users.CountActiveAdministrators() <= 1)
                return ServiceResult.Invalid([LastAdministratorMessage]);

            try
            {
                return _users.Delete(userId) == 0 ? NotFound() : ServiceResult.Success();
            }
            catch (LastAdministratorException)
            {
                return ServiceResult.Invalid([LastAdministratorMessage]);
            }
        }

        /// <summary>Every course, marked as assigned to the instructor or not.</summary>
        public List<CourseAssignment> GetCourseAssignments(int userId)
        {
            _access.Require(Permission.ManageUsers);
            var names = _users.GetAll().ToDictionary(u => u.UserID, u => u.DisplayName);
            return _courses.GetAll().Select(c => new CourseAssignment(c, c.InstructorUserID == userId,
                c.InstructorUserID is int other && other != userId && names.TryGetValue(other, out var n) ? n : null)).ToList();
        }

        /// <summary>
        /// Makes <paramref name="courseIds"/> exactly the courses of the instructor. A course has
        /// one instructor, so a course taken from another instructor is no longer theirs.
        /// </summary>
        private ServiceResult AssignCoursesCore(int userId, IReadOnlyCollection<int> courseIds)
        {
            _access.Require(Permission.ManageUsers);
            ArgumentNullException.ThrowIfNull(courseIds);
            var target = _users.GetById(userId);
            if (target == null) return NotFound();
            if (target.Role != UserRole.Instructor)
                return ServiceResult.Invalid([L.T("Courses can only be assigned to instructors. Administrators see every course.")]);

            var existing = _courses.GetAll().Select(c => c.CourseID).ToHashSet();
            var ids = courseIds.ToList();
            if (ids.Any(id => !existing.Contains(id)))
                return ServiceResult.NotFound(L.T("A course in the list no longer exists. The list has been refreshed."));

            _courses.AssignToInstructor(userId, ids, target.DisplayName);
            return ServiceResult.Success();
        }

        /// <summary>A random password that meets the password policy (about 99 bits).</summary>
        private static string NewTemporaryPassword(string userName)
        {
            while (true)
            {
                string candidate = RecoveryCode.Generate();
                if (PasswordPolicy.Validate(candidate, userName).Count == 0) return candidate;
            }
        }

        private static List<string> ValidateDisplayName(string display)
        {
            var errors = new List<string>();
            if (display.Length == 0) errors.Add(L.T("Full name is required."));
            else if (display.Length > 100) errors.Add(L.T("Full name must be at most 100 characters."));
            return errors;
        }

        private static ServiceResult NotFound() =>
            ServiceResult.NotFound(L.T("This account no longer exists. The list has been refreshed."));
    }
}
