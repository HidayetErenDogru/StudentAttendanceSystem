namespace StudentAttendanceSystem.Models
{
    public class Course
    {
        public int CourseID { get; set; }
        public string? CourseCode { get; set; }
        public string CourseName { get; set; } = "";      // required
        public string? InstructorName { get; set; }
    }
}
