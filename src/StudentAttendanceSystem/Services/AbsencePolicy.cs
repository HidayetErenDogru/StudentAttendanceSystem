namespace StudentAttendanceSystem.Services
{
    /// <summary>
    /// Absence rule of the course: a student may be absent <see cref="MaxAllowedAbsences"/> times;
    /// one more absence means the student fails the course.
    /// </summary>
    public static class AbsencePolicy
    {
        public const int MaxAllowedAbsences = 3;

        public static int RemainingAbsences(int absenceCount) => MaxAllowedAbsences - absenceCount;

        public static bool IsFailed(int absenceCount) => absenceCount > MaxAllowedAbsences;

        /// <summary>Text of the (simulated) SMS sent to a student after an absence.</summary>
        public static string BuildStudentMessage(int absenceCount)
        {
            if (IsFailed(absenceCount))
                return "You have exceeded the absence limit and have failed the course.";

            int remaining = RemainingAbsences(absenceCount);
            if (remaining == 0)
                return "WARNING: You have no absences left. One more absence means you fail the course.";

            return remaining == 1
                ? "You have 1 absence left in this course."
                : $"You have {remaining} absences left in this course.";
        }
    }
}
