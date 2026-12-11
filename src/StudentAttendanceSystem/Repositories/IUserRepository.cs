using System;
using System.Collections.Generic;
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

        /// <summary>Every account, ordered by display name.</summary>
        List<UserAccount> GetAll();

        int CountActiveAdministrators();

        /// <returns>Number of rows updated (0 if the account no longer exists).</returns>
        /// <exception cref="LastAdministratorException">The change would leave no active administrator.</exception>
        int Update(int userId, string displayName, UserRole role, bool isActive);

        /// <summary>Deletes the account; its courses become unassigned.</summary>
        /// <returns>Number of rows deleted (0 if the account no longer exists).</returns>
        /// <exception cref="LastAdministratorException">The account is the last active administrator.</exception>
        int Delete(int userId);
    }

    /// <summary>
    /// Thrown when the database refuses a change that would leave no active administrator
    /// (the last line of defence behind the check in <c>UserService</c>).
    /// </summary>
    public sealed class LastAdministratorException : Exception
    {
        public LastAdministratorException(Exception inner)
            : base("At least one active administrator account is required.", inner)
        {
        }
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
