using System.Collections.Generic;
using System.Linq;

namespace StudentAttendanceSystem.Services
{
    public enum ResultStatus
    {
        Success,
        /// <summary>Input broke a validation rule; nothing was saved.</summary>
        ValidationFailed,
        /// <summary>A unique value (e.g. student number) is already used; nothing was saved.</summary>
        Duplicate,
        /// <summary>The record no longer exists (deleted elsewhere); nothing was changed.</summary>
        NotFound
    }

    /// <summary>
    /// Outcome of a service operation that the user can fix or should be told about.
    /// Unexpected technical errors (e.g. a locked database file) are still thrown as exceptions.
    /// </summary>
    public sealed class ServiceResult
    {
        private ServiceResult(ResultStatus status, IEnumerable<string> errors)
        {
            Status = status;
            Errors = errors.ToList();
        }

        public ResultStatus Status { get; }
        public IReadOnlyList<string> Errors { get; }
        public bool Succeeded => Status == ResultStatus.Success;

        /// <summary>All error messages, one per line.</summary>
        public string Message => string.Join("\n", Errors);

        public static ServiceResult Success() => new(ResultStatus.Success, []);
        public static ServiceResult Invalid(IEnumerable<string> errors) => new(ResultStatus.ValidationFailed, errors);
        public static ServiceResult Duplicate(string message) => new(ResultStatus.Duplicate, [message]);
        public static ServiceResult NotFound(string message) => new(ResultStatus.NotFound, [message]);
    }
}
