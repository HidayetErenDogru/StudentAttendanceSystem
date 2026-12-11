using System;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    /// <summary>Data access for user accounts. SQL only; the sign-in rules are in <c>AuthService</c>.</summary>
    public interface IUserRepository
    {
        /// <summary>Number of user accounts (0 means the first administrator still has to be created).</summary>
        int Count();

        /// <summary>The account with this user name (case-insensitive), or null.</summary>
        UserAccount? FindByUserName(string userName);

        UserAccount? GetById(int userId);

        /// <summary>
        /// Adds the account only if no account exists yet, in one statement, so two windows
        /// started at the same time can not both create a first administrator.
        /// </summary>
        /// <returns>True if the account was added.</returns>
        bool TryAddFirstUser(UserAccount user);

        /// <exception cref="DuplicateUserNameException">The user name is already in use.</exception>
        void Add(UserAccount user);

        void RecordFailedLogin(int userId, int failedLoginCount, DateTime? lockoutUntil);

        void RecordSuccessfulLogin(int userId, DateTime at);

        /// <summary>Stores a new password hash (also resets failed attempts and the lockout).</summary>
        void SetPassword(int userId, string passwordHash, bool mustChangePassword);

        void SetRecoveryCodeHash(int userId, string? recoveryCodeHash);
    }

    /// <summary>Thrown when a user name is already taken.</summary>
    public sealed class DuplicateUserNameException : Exception
    {
        public DuplicateUserNameException(string userName, Exception inner)
            : base($"User name '{userName}' is already in use.", inner)
        {
            UserName = userName;
        }

        public string UserName { get; }
    }
}
