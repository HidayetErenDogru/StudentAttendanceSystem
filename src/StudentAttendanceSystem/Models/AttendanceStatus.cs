namespace StudentAttendanceSystem.Models
{
    /// <summary>Attendance status values as stored in the database.</summary>
    public static class AttendanceStatus
    {
        public const string Present = "Present";
        public const string Absent = "Absent";
        public const string Excused = "Excused";

        public static readonly string[] All = { Present, Absent, Excused };
    }
}
