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

        public event EventHandler? Changed;

        /// <summary>The signed-in user; throws when nobody is signed in.</summary>
        public UserSession RequireUser() =>
            User ?? throw new InvalidOperationException("No user is signed in.");

        internal void Start(UserSession user)
        {
            User = user ?? throw new ArgumentNullException(nameof(user));
            Changed?.Invoke(this, EventArgs.Empty);
        }

        internal void End()
        {
            if (User == null) return;
            User = null;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
