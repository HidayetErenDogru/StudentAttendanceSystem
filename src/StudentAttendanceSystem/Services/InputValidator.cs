using System.Collections.Generic;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Services
{
    /// <summary>Validation rules shared by "Add" and "Update" in the management screens.</summary>
    public static class InputValidator
    {
        /// <summary>Student number and full name are required; everything else (phone included) is optional.</summary>
        public static List<string> ValidateStudent(Student s)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(s.StudentNumber)) errors.Add(L.T("Student Number is required."));
            if (string.IsNullOrWhiteSpace(s.FullName)) errors.Add(L.T("Full Name is required."));
            return errors;
        }

        /// <summary>Course name is required; code and instructor are optional.</summary>
        public static List<string> ValidateCourse(Course c)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(c.CourseName)) errors.Add(L.T("Course Name is required."));
            return errors;
        }

        /// <summary>Trims the text and turns an empty optional field into NULL for the database.</summary>
        public static string? TextOrNull(string? text)
        {
            string trimmed = (text ?? "").Trim();
            return trimmed.Length == 0 ? null : trimmed;
        }
    }
}
