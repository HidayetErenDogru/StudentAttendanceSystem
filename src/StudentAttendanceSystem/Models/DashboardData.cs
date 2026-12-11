namespace StudentAttendanceSystem.Models
{
    /// <summary>Totals over the whole database, read in one query for the dashboard.</summary>
    public sealed record DatabaseTotals(
        int Students,
        int Courses,
        int Enrollments,
        int Lessons,
        int Present,
        int Absent,
        int Excused,
        int StudentNotifications,
        int InstructorAlerts);

    /// <summary>Attendance counts of one course.</summary>
    public sealed record CourseTotals(
        int CourseID,
        string CourseCode,
        string CourseName,
        string InstructorName,
        int EnrolledStudents,
        int Lessons,
        int Present,
        int Absent,
        int Excused);

    /// <summary>Total absences of one student in one course.</summary>
    public sealed record StudentCourseAbsences(
        int StudentID,
        string StudentNumber,
        string FullName,
        int CourseID,
        string CourseName,
        int Absences);

    /// <summary>Counts of one recorded lesson (course + day).</summary>
    public sealed record LessonTotals(
        int CourseID,
        string CourseName,
        string AttendanceDate,
        int Present,
        int Absent,
        int Excused);

    /// <summary>Attendance counts of one day over all courses.</summary>
    public sealed record DayTotals(
        string AttendanceDate,
        int Present,
        int Absent,
        int Excused);
}
