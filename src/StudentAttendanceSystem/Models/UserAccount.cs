using System;

namespace StudentAttendanceSystem.Models
{
    /// <summary>What a signed-in user may do. Stored as text in <c>Users.Role</c>.</summary>
    public enum UserRole
    {
        Admin,
        Instructor
    }

    /// <summary>
    /// A user who can sign in. Only a salted hash of the password is stored, never the password.
    /// Times are UTC.
    /// </summary>
    public sealed class UserAccount
    {
        public int UserID { get; set; }
        public string UserName { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public UserRole Role { get; set; }

        /// <summary>Encoded PBKDF2 hash (see <c>PasswordHasher</c>).</summary>
        public string PasswordHash { get; set; } = "";

        public bool IsActive { get; set; } = true;

        /// <summary>True after an administrator set a temporary password.</summary>
        public bool MustChangePassword { get; set; }

        /// <summary>Wrong passwords since the last successful sign-in or lockout.</summary>
        public int FailedLoginCount { get; set; }

        /// <summary>Sign-in is refused until this time after too many wrong passwords.</summary>
        public DateTime? LockoutUntil { get; set; }

        /// <summary>Hash of the one-time recovery code (administrators), or null.</summary>
        public string? RecoveryCodeHash { get; set; }

        public DateTime CreatedAt { get; set; }
        public DateTime? LastLoginAt { get; set; }
    }

    /// <summary>The signed-in user, as the rest of the application sees it (no password data).</summary>
    public sealed record UserSession(int UserID, string UserName, string DisplayName, UserRole Role)
    {
        public bool IsAdmin => Role == UserRole.Admin;
    }
}
