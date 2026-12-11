using System;
using System.Globalization;

namespace StudentAttendanceSystem.Data
{
    /// <summary>
    /// Single place that converts dates to the text format stored in the database.
    /// Uses the invariant culture so the stored value is always Gregorian "yyyy-MM-dd",
    /// whatever the Windows regional settings are (e.g. Thai Buddhist calendar).
    /// </summary>
    public static class DbDate
    {
        public const string Format = "yyyy-MM-dd";

        public static string ToDb(DateTime date) =>
            date.ToString(Format, CultureInfo.InvariantCulture);

        public static DateTime FromDb(string text) =>
            DateTime.ParseExact(text, Format, CultureInfo.InvariantCulture);
    }
}
