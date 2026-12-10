namespace StudentAttendanceSystem.Models
{
    /// <summary>One row of the attendance history screen.</summary>
    public class AttendanceHistoryItem
    {
        public int AttendanceID { get; set; }
        public string StudentNumber { get; set; } = "";
        public string FullName { get; set; } = "";
        public string CourseName { get; set; } = "";
        public string AttendanceDate { get; set; } = "";
        public string Status { get; set; } = "";
    }
}
