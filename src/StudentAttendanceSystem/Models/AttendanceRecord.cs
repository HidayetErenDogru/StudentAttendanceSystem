using System;

namespace StudentAttendanceSystem.Models
{
    public class AttendanceRecord
    {
        public int AttendanceID { get; set; }
        public int StudentID { get; set; }
        public int CourseID { get; set; }
        public DateTime AttendanceDate { get; set; }
        public string Status { get; set; }
        public string Notes { get; set; }

        public string StudentName { get; set; }
        public string CourseName { get; set; }
    }
}
