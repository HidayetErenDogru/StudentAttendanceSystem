namespace StudentAttendanceSystem.Models
{
    public class Course
    {
        public int CourseID { get; set; }
        public string? CourseCode { get; set; }
        public string CourseName { get; set; } = "";      // required
        public string? InstructorName { get; set; }

        /// <summary>Instructor account the course is assigned to (null: only administrators see it).</summary>
        public int? InstructorUserID { get; set; }
    }
}
