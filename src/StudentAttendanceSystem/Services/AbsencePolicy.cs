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
                return "Devamsızlık sınırını aştığınız için dersten kalmış sayıldınız.";

            int remaining = RemainingAbsences(absenceCount);
            if (remaining == 0)
                return "UYARI! Bir sonraki devamsızlık durumunda dersten kalmış sayılacaksınız.";

            return $"{remaining} devamsızlık hakkınız kaldı.";
        }
    }
}
