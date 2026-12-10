using System.Drawing;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>Row colors used to highlight attendance statuses in grids (presentation only).</summary>
    public static class StatusColors
    {
        public static readonly Color AbsentBack = Color.FromArgb(253, 226, 225);
        public static readonly Color AbsentFore = Color.FromArgb(153, 27, 27);
        public static readonly Color ExcusedBack = Color.FromArgb(254, 243, 199);
        public static readonly Color ExcusedFore = Color.FromArgb(120, 53, 15);

        /// <summary>
        /// Returns the colors for a status, or <c>null</c> to keep the grid's default colors
        /// (Present and unknown values).
        /// </summary>
        public static (Color Back, Color Fore)? For(string? status) => status switch
        {
            AttendanceStatus.Absent => (AbsentBack, AbsentFore),
            AttendanceStatus.Excused => (ExcusedBack, ExcusedFore),
            _ => null
        };
    }
}
