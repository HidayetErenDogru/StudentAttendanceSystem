using System.Drawing;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>Colours used to highlight attendance statuses in grids (presentation only).</summary>
    public static class StatusColors
    {
        public static readonly Color AbsentBack = Color.FromArgb(253, 226, 225);
        public static readonly Color AbsentFore = Color.FromArgb(153, 27, 27);
        public static readonly Color ExcusedBack = Color.FromArgb(254, 243, 199);
        public static readonly Color ExcusedFore = Color.FromArgb(120, 53, 15);

        /// <summary>
        /// Returns the light-theme colours for a status, or <c>null</c> to keep the grid's default
        /// colours (Present and unknown values).
        /// </summary>
        public static (Color Back, Color Fore)? For(string? status) => status switch
        {
            AttendanceStatus.Absent => (AbsentBack, AbsentFore),
            AttendanceStatus.Excused => (ExcusedBack, ExcusedFore),
            _ => null
        };

        /// <summary>Badge colours of a status in the given theme; unknown values get neutral colours.</summary>
        public static (Color Back, Color Fore) Badge(string? status, Palette p) => status switch
        {
            AttendanceStatus.Present => (p.PresentBack, p.PresentFore),
            AttendanceStatus.Absent => (p.AbsentBack, p.AbsentFore),
            AttendanceStatus.Excused => (p.ExcusedBack, p.ExcusedFore),
            nameof(AuditOutcome.Success) => (p.PresentBack, p.PresentFore),
            nameof(AuditOutcome.Failure) => (p.ExcusedBack, p.ExcusedFore),
            nameof(AuditOutcome.Denied) => (p.AbsentBack, p.AbsentFore),
            nameof(OutboxStatus.Sent) => (p.PresentBack, p.PresentFore),
            nameof(OutboxStatus.Pending) or nameof(OutboxStatus.Sending) => (p.ExcusedBack, p.ExcusedFore),
            nameof(OutboxStatus.Failed) => (p.AbsentBack, p.AbsentFore),
            _ => (p.SurfaceAlt, p.TextMuted)
        };
    }
}
