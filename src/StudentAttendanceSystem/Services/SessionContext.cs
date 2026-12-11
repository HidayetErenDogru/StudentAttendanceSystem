using System;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Services
{
    /// <summary>
    /// Who is signed in right now. Created once by the composition root and shared by the
    /// services; only <see cref="AuthService"/> starts or ends a session.
    /// </summary>
    public sealed class SessionContext
    {
        public UserSession? User { get; private set; }

        public bool IsSignedIn => User != null;

        /// <summary>
        /// True while the session is locked after inactivity: the user is still signed in, but the
        /// services refuse everything until the password is entered again (<see cref="AuthService.UnlockSession"/>).
        /// </summary>
        public bool IsLocked { get; private set; }

        public event EventHandler? Changed;

        /// <summary>The signed-in user; throws when nobody is signed in.</summary>
        public UserSession RequireUser() =>
            User ?? throw new InvalidOperationException("No user is signed in.");

        internal void Start(UserSession user)
        {
            User = user ?? throw new ArgumentNullException(nameof(user));
            IsLocked = false;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        internal void Lock() => IsLocked = User != null;

        internal void Unlock() => IsLocked = false;

        internal void End()
        {
            if (User == null) return;
            User = null;
            IsLocked = false;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
