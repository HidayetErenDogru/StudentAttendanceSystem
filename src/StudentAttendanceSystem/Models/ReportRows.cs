using System;

namespace StudentAttendanceSystem.Models
{
    /// <summary>One student in one course: statuses in the report period and absences of all time.</summary>
    public sealed record ReportStudentRow(
        int CourseID, string CourseCode, string CourseName, int StudentID, string StudentNumber, string FullName,
        int Present, int Absent, int Excused, int TotalAbsences);

    /// <summary>One course: enrolled students, and lessons and statuses in the report period.</summary>
    public sealed record ReportCourseRow(
        int CourseID, string CourseCode, string CourseName, string InstructorName,
        int EnrolledStudents, int Lessons, int Present, int Absent, int Excused);

    /// <summary>One saved attendance status.</summary>
    public sealed record ReportRecordRow(
        DateTime Date, string CourseCode, string CourseName, string StudentNumber, string FullName, string Status);
}
