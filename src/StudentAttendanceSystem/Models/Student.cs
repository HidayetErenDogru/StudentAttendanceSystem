namespace StudentAttendanceSystem.Models
{
    public class Student
    {
        public int StudentID { get; set; }
        public string StudentNumber { get; set; } = "";   // required
        public string FullName { get; set; } = "";        // required
        public string? Department { get; set; }
        public string? ClassLevel { get; set; }
        public string? PhoneNumber { get; set; }          // optional
    }
}
