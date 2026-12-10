namespace StudentAttendanceSystem.Models
{
    /// <summary>
    /// Result of saving one attendance record: what was stored before (null if nothing)
    /// and what is stored now.
    /// </summary>
    public sealed record AttendanceChange(int StudentID, int CourseID, string? PreviousStatus, string NewStatus)
    {
        /// <summary>True when this save turned the record into an absence (it was not one before).</summary>
        public bool IsNewAbsence =>
            NewStatus == AttendanceStatus.Absent && PreviousStatus != AttendanceStatus.Absent;
    }
}
