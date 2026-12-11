using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Services
{
    /// <summary>Outcome of a sign-in attempt. The error never tells which part was wrong.</summary>
    public sealed record SignInResult(bool Succeeded, string? Error, UserSession? Session, bool MustChangePassword)
    {
        public static SignInResult Failed(string error) => new(false, error, null, false);
    }

    /// <summary>Outcome of unlocking a locked session. When <see cref="SessionEnded"/> is true the user was signed out.</summary>
    public sealed record UnlockResult(bool Succeeded, bool SessionEnded, string? Error)
    {
        public static UnlockResult Success { get; } = new(true, false, null);
        public static UnlockResult Failed(string error) => new(false, false, error);
        public static UnlockResult Ended(string error) => new(false, true, error);
    }

    /// <summary>Outcome of creating the first administrator or of a recovery: the new one-time recovery code.</summary>
    public sealed record RecoveryCodeResult(ServiceResult Result, string? RecoveryCode)
    {
        public bool Succeeded => Result.Succeeded;
    }

    /// <summary>
    /// Sign-in, first-run setup, password change and recovery. Rules:
    /// <list type="bullet">
    /// <item>passwords are stored as salted PBKDF2 hashes only (<see cref="PasswordHasher"/>);</item>
    /// <item>after <see cref="MaxFailedAttempts"/> wrong passwords the account is locked for <see cref="LockoutDuration"/>;</item>
    /// <item>a failed sign-in gives the same message (and takes the same time) whether or not the user exists;</item>
    /// <item>there is no default account: the first administrator is created on the first start.</item>
    /// </list>
    /// </summary>
    public sealed class AuthService
    {
        public const int MaxFailedAttempts = 5;
        public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

        public static string InvalidCredentials => L.T("The user name or password is incorrect.");
        public static string InvalidRecovery => L.T("The user name or recovery code is incorrect.");

        private static readonly Regex UserNamePattern = new("^[A-Za-z0-9._-]{3,32}$", RegexOptions.CultureInvariant);

        private readonly IUserRepository _users;
        private readonly PasswordHasher _hasher;
        private readonly SessionContext _session;
        private readonly AuditTrail _audit;
        private readonly TimeProvider _clock;

        public AuthService(IUserRepository users, PasswordHasher hasher, SessionContext session, AuditTrail audit, TimeProvider? clock = null)
        {
            _audit = audit ?? throw new ArgumentNullException(nameof(audit));
            _users = users ?? throw new ArgumentNullException(nameof(users));
            _hasher = hasher ?? throw new ArgumentNullException(nameof(hasher));
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _clock = clock ?? TimeProvider.System;
        }

        public SessionContext Session => _session;

        /// <summary>The password hasher, shared with user management so both use the same settings.</summary>
        internal PasswordHasher Hasher => _hasher;

        /// <summary>The audit trail, shared with the other services.</summary>
        internal AuditTrail Audit => _audit;

        /// <summary>An audit entry about the account (sign-in, password).</summary>
        private void Log(UserAccount? user, AuditAction action, AuditOutcome outcome, string? details) =>
            _audit.RecordFor(user?.UserID, user?.UserName, action, outcome, user == null ? null : "User", user?.UserID, details);

        private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

        /// <summary>True until the first administrator has been created.</summary>
        public bool IsSetupRequired() => _users.Count() == 0;

        // ---- first start ----------------------------------------------------------------------

        /// <summary>
        /// Creates the first administrator. Only possible while no account exists. Returns the
        /// recovery code, which must be shown to the user once and is never stored in plain text.
        /// </summary>
        public RecoveryCodeResult CreateFirstAdministrator(string? userName, string? displayName, string? password, string? confirmPassword)
        {
            if (!IsSetupRequired())
            {
                Log(null, AuditAction.FirstAdministratorCreated, AuditOutcome.Failure, "Refused: already set up");
                return new(ServiceResult.Invalid([L.T("The application has already been set up. Please sign in.")]), null);
            }

            string name = (userName ?? "").Trim();
            string display = (displayName ?? "").Trim();
            var errors = ValidateUserName(name);
            if (display.Length == 0) errors.Add(L.T("Full name is required."));
            else if (display.Length > 100) errors.Add(L.T("Full name must be at most 100 characters."));
            errors.AddRange(ValidateNewPassword(password, confirmPassword, name));
            if (errors.Count > 0) return new(ServiceResult.Invalid(errors), null);

            string code = RecoveryCode.Generate();
            var admin = new UserAccount
            {
                UserName = name,
                DisplayName = display,
                Role = UserRole.Admin,
                PasswordHash = _hasher.Hash(password!),
                RecoveryCodeHash = _hasher.Hash(RecoveryCode.Normalize(code)),
                CreatedAt = UtcNow,
            };

            if (!_users.TryAddFirstUser(admin))
            {
                Log(null, AuditAction.FirstAdministratorCreated, AuditOutcome.Failure, "Refused: already set up");
                return new(ServiceResult.Invalid([L.T("The application has already been set up. Please sign in.")]), null);
            }
            Log(admin, AuditAction.FirstAdministratorCreated, AuditOutcome.Success, "Role: Admin");
            return new(ServiceResult.Success(), code);
        }

        // ---- sign-in --------------------------------------------------------------------------

        public SignInResult SignIn(string? userName, string? password)
        {
            string name = (userName ?? "").Trim();
            if (name.Length == 0 || string.IsNullOrEmpty(password))
                return SignInResult.Failed(L.T("Enter your user name and password."));

            var user = UserNamePattern.IsMatch(name) ? _users.FindByUserName(name) : null;
            if (user == null)
            {
                _hasher.VerifyDummy(password);
                // The typed name is not stored: it could be a mistyped password.
                Log(null, AuditAction.SignIn, AuditOutcome.Failure, "Unknown user name");
                return SignInResult.Failed(InvalidCredentials);
            }

            if (LockedMessage(user) is string locked)
            {
                _hasher.VerifyDummy(password);      // as long as a real check, so a locked account is not told apart by its speed
                Log(user, AuditAction.SignIn, AuditOutcome.Failure, "Account locked");
                return SignInResult.Failed(locked);
            }

            var check = _hasher.Verify(password, user.PasswordHash);
            if (check == PasswordVerification.Failed)
            {
                Log(user, AuditAction.SignIn, AuditOutcome.Failure, "Wrong password");
                return SignInResult.Failed(RecordFailure(user) ?? InvalidCredentials);
            }

            // Deactivated accounts get the same message as a wrong password.
            if (!user.IsActive)
            {
                Log(user, AuditAction.SignIn, AuditOutcome.Failure, "Account inactive");
                return SignInResult.Failed(InvalidCredentials);
            }

            if (check == PasswordVerification.SuccessRehashNeeded)
                _users.SetPassword(user.UserID, _hasher.Hash(password), user.MustChangePassword);

            _users.RecordSuccessfulLogin(user.UserID, UtcNow);
            var session = new UserSession(user.UserID, user.UserName, user.DisplayName, user.Role);
            _session.Start(session);
            Log(user, AuditAction.SignIn, AuditOutcome.Success, user.MustChangePassword ? "Password change required" : null);
            return new SignInResult(true, null, session, user.MustChangePassword);
        }

        public void SignOut()
        {
            if (_session.User is { } user)
                _audit.RecordFor(user.UserID, user.UserName, AuditAction.SignOut, AuditOutcome.Success, "User", user.UserID, null);
            _session.End();
        }

        // ---- locking after inactivity -----------------------------------------------------------

        /// <summary>
        /// Locks the session after <paramref name="idle"/> without activity: the user stays signed in,
        /// but every service refuses until <see cref="UnlockSession"/> succeeds.
        /// </summary>
        public void LockSession(TimeSpan idle)
        {
            if (_session.User is not { } user || _session.IsLocked) return;
            _session.Lock();
            _audit.RecordFor(user.UserID, user.UserName, AuditAction.SessionLocked, AuditOutcome.Success, "User", user.UserID,
                string.Create(System.Globalization.CultureInfo.InvariantCulture, $"No activity for {Math.Round(idle.TotalMinutes):0} minutes"));
        }

        /// <summary>
        /// Unlocks a locked session with the signed-in user's password. Wrong passwords count like
        /// failed sign-ins: the attempt that locks the account signs the user out, and so does an
        /// account that was locked, deactivated or deleted in the meantime.
        /// </summary>
        public UnlockResult UnlockSession(string? password)
        {
            var current = _session.RequireUser();
            var user = _users.GetById(current.UserID);
            if (user == null || !user.IsActive || !string.Equals(user.UserName, current.UserName, StringComparison.OrdinalIgnoreCase))
            {
                _audit.RecordFor(current.UserID, current.UserName, AuditAction.SessionUnlocked, AuditOutcome.Failure, "User", current.UserID,
                    user == null ? "Account no longer exists" : "Account inactive");
                SignOut();
                return UnlockResult.Ended(L.T("Your account is no longer active. Sign in again or contact an administrator."));
            }

            if (LockedMessage(user) is string locked)
            {
                Log(user, AuditAction.SessionUnlocked, AuditOutcome.Failure, "Account locked");
                SignOut();
                return UnlockResult.Ended(locked);
            }

            if (string.IsNullOrEmpty(password))
                return UnlockResult.Failed(L.T("Enter your password."));

            if (_hasher.Verify(password, user.PasswordHash) == PasswordVerification.Failed)
            {
                Log(user, AuditAction.SessionUnlocked, AuditOutcome.Failure, "Wrong password");
                if (RecordFailure(user) is string lockedNow)
                {
                    SignOut();
                    return UnlockResult.Ended(lockedNow);
                }
                return UnlockResult.Failed(L.T("The password is incorrect."));
            }

            if (user.FailedLoginCount > 0) _users.RecordFailedLogin(user.UserID, 0, null);
            _session.Unlock();
            Log(user, AuditAction.SessionUnlocked, AuditOutcome.Success, null);
            return UnlockResult.Success;
        }

        // ---- password change and recovery ----------------------------------------------------

        /// <summary>Changes the signed-in user's password. The current password is required.</summary>
        public ServiceResult ChangePassword(string? currentPassword, string? newPassword, string? confirmPassword)
        {
            var current = _session.RequireUser();
            var user = _users.GetById(current.UserID);
            if (user == null || !user.IsActive)
            {
                _audit.Record(AuditAction.PasswordChanged, AuditOutcome.Failure, "User", current.UserID, "Account no longer active");
                return ServiceResult.NotFound(L.T("This account no longer exists."));
            }

            if (_hasher.Verify(currentPassword ?? "", user.PasswordHash) == PasswordVerification.Failed)
            {
                Log(user, AuditAction.PasswordChanged, AuditOutcome.Failure, "Current password incorrect");
                return ServiceResult.Invalid([L.T("The current password is incorrect.")]);
            }

            var errors = ValidateNewPassword(newPassword, confirmPassword, user.UserName);
            if (errors.Count == 0 && newPassword == currentPassword)
                errors.Add(L.T("The new password must be different from the current password."));
            if (errors.Count > 0)
            {
                Log(user, AuditAction.PasswordChanged, AuditOutcome.Failure, "New password rejected by the password policy");
                return ServiceResult.Invalid(errors);
            }

            _users.SetPassword(user.UserID, _hasher.Hash(newPassword!), mustChangePassword: false);
            Log(user, AuditAction.PasswordChanged, AuditOutcome.Success, user.MustChangePassword ? "Temporary password replaced" : null);
            return ServiceResult.Success();
        }

        /// <summary>
        /// Sets a new password with the administrator's recovery code. The used code is replaced by
        /// a new one (returned). Wrong codes count as failed sign-ins and lead to the same lockout.
        /// </summary>
        public RecoveryCodeResult ResetPasswordWithRecoveryCode(string? userName, string? recoveryCode, string? newPassword, string? confirmPassword)
        {
            string name = (userName ?? "").Trim();
            string code = RecoveryCode.Normalize(recoveryCode);
            if (name.Length == 0 || code.Length == 0)
                return new(ServiceResult.Invalid([L.T("Enter your user name and recovery code.")]), null);

            var user = UserNamePattern.IsMatch(name) ? _users.FindByUserName(name) : null;
            if (user == null || user.RecoveryCodeHash == null)
            {
                _hasher.VerifyDummy(code);
                Log(null, AuditAction.PasswordRecovered, AuditOutcome.Failure, "Unknown user name or no recovery code");
                return new(ServiceResult.Invalid([InvalidRecovery]), null);
            }

            if (LockedMessage(user) is string locked)
            {
                _hasher.VerifyDummy(code);
                Log(user, AuditAction.PasswordRecovered, AuditOutcome.Failure, "Account locked");
                return new(ServiceResult.Invalid([locked]), null);
            }

            if (_hasher.Verify(code, user.RecoveryCodeHash) == PasswordVerification.Failed || !user.IsActive)
            {
                Log(user, AuditAction.PasswordRecovered, AuditOutcome.Failure, user.IsActive ? "Wrong recovery code" : "Account inactive");
                return new(ServiceResult.Invalid([RecordFailure(user) ?? InvalidRecovery]), null);
            }

            // The code is right: now the new password must follow the rules. Nothing is counted
            // as a failure from here on, so the user can simply try another password.
            var errors = ValidateNewPassword(newPassword, confirmPassword, user.UserName);
            if (errors.Count > 0)
            {
                Log(user, AuditAction.PasswordRecovered, AuditOutcome.Failure, "New password rejected by the password policy");
                return new(ServiceResult.Invalid(errors), null);
            }

            string next = RecoveryCode.Generate();
            _users.SetPassword(user.UserID, _hasher.Hash(newPassword!), mustChangePassword: false);
            _users.SetRecoveryCodeHash(user.UserID, _hasher.Hash(RecoveryCode.Normalize(next)));
            Log(user, AuditAction.PasswordRecovered, AuditOutcome.Success, "Password reset with the recovery code; new recovery code issued");
            return new(ServiceResult.Success(), next);
        }

        // ---- rules ------------------------------------------------------------------------------

        public static List<string> ValidateUserName(string? userName)
        {
            var errors = new List<string>();
            string name = (userName ?? "").Trim();
            if (name.Length == 0) errors.Add(L.T("User name is required."));
            else if (!UserNamePattern.IsMatch(name))
                errors.Add(L.T("User name must be 3-32 characters: letters, digits, dot, dash or underscore."));
            return errors;
        }

        private static List<string> ValidateNewPassword(string? password, string? confirmPassword, string userName)
        {
            var errors = PasswordPolicy.Validate(password, userName);
            if (password != confirmPassword) errors.Add(L.T("The passwords do not match."));
            return errors;
        }

        /// <summary>The lockout message, or null when the account is not locked.</summary>
        private string? LockedMessage(UserAccount user)
        {
            if (user.LockoutUntil is not DateTime until || until <= UtcNow) return null;
            int minutes = Math.Max(1, (int)Math.Ceiling((until - UtcNow).TotalMinutes));
            return L.Plural(minutes, "Too many failed attempts. Try again in {0} minute.", "Too many failed attempts. Try again in {0} minutes.");
        }

        /// <summary>Counts a wrong password or code. Returns the lockout message if this attempt locked the account.</summary>
        private string? RecordFailure(UserAccount user)
        {
            // An expired lockout starts a new series of attempts.
            int previous = user.LockoutUntil is DateTime until && until <= UtcNow ? 0 : user.FailedLoginCount;
            int failed = previous + 1;
            if (failed >= MaxFailedAttempts)
            {
                user.LockoutUntil = UtcNow + LockoutDuration;
                _users.RecordFailedLogin(user.UserID, 0, user.LockoutUntil);
                Log(user, AuditAction.AccountLocked, AuditOutcome.Failure,
                    $"Locked for {LockoutDuration.TotalMinutes:0} minutes after {MaxFailedAttempts} failed attempts");
                return LockedMessage(user);
            }
            _users.RecordFailedLogin(user.UserID, failed, null);
            return null;
        }
    }
}
