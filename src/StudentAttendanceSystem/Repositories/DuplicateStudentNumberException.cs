using System;

namespace StudentAttendanceSystem.Repositories
{
    /// <summary>Thrown when a student number that already belongs to another student is saved.</summary>
    public class DuplicateStudentNumberException : Exception
    {
        public string StudentNumber { get; }

        public DuplicateStudentNumberException(string studentNumber, Exception inner)
            : base($"Student number '{studentNumber}' is already registered.", inner)
        {
            StudentNumber = studentNumber;
        }
    }
}
