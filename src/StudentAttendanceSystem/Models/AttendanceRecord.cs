using System;

namespace StudentAttendanceSystem.Models
{
    public class AttendanceRecord
    {
        public int AttendanceID { get; set; }
        public int StudentID { get; set; }
        public int CourseID { get; set; }
        public DateTime AttendanceDate { get; set; }

        /// <summary>One of <see cref="AttendanceStatus"/>; must be set when a record is created.</summary>
        public required string Status { get; set; }

        /// <summary>Optional note; stored as NULL when not set.</summary>
        public string? Notes { get; set; }
    }
}
