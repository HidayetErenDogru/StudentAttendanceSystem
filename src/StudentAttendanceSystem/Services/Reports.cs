using System;
using System.Collections.Generic;
using System.IO;

namespace StudentAttendanceSystem.Services
{
    public enum ReportKind
    {
        /// <summary>Each student of each course: statuses in the period and the absence limit.</summary>
        StudentSummary,
        /// <summary>Each course: students, lessons, statuses and failed students.</summary>
        CourseSummary,
        /// <summary>Every saved status in the period.</summary>
        AttendanceRecords
    }

    public enum ReportFormat { Excel, Pdf, Csv }

    /// <summary>How a column's values are written: text, whole number, ratio (0..1) shown as a percentage, or date.</summary>
    public enum ReportColumnKind { Text, Number, Percent, Date }

    public sealed record ReportColumn(string Header, ReportColumnKind Kind, float Width = 1f);

    /// <summary>What to report: kind, inclusive period and an optional course (null: every course the user may see).</summary>
    public sealed record ReportRequest(ReportKind Kind, DateTime From, DateTime To, int? CourseId = null);

    /// <summary>
    /// A finished report, independent of the file format. Cell values are <see cref="string"/>,
    /// <see cref="int"/>, <see cref="double"/> (ratio for percentages), <see cref="DateTime"/> or null.
    /// </summary>
    public sealed record ReportTable(
        ReportKind Kind,
        string Title,
        IReadOnlyList<string> Subtitle,
        DateTime GeneratedAt,
        IReadOnlyList<ReportColumn> Columns,
        IReadOnlyList<IReadOnlyList<object?>> Rows,
        string? Note = null)
    {
        /// <summary>"Generated 2026-12-11 15:23" (local time).</summary>
        public string GeneratedText => $"Generated {GeneratedAt.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)}";
    }

    /// <summary>Writes a report in one file format. Implementations must not leave out rows or columns.</summary>
    public interface IReportWriter
    {
        ReportFormat Format { get; }

        /// <summary>File extension with the dot, e.g. ".xlsx".</summary>
        string Extension { get; }

        void Write(ReportTable table, Stream output);
    }

    public static class ReportFormats
    {
        public static string Name(ReportFormat format) => format switch
        {
            ReportFormat.Excel => "Excel",
            ReportFormat.Pdf => "PDF",
            _ => "CSV"
        };

        /// <summary>The format of a file name by its extension, or null if it is not a report format.</summary>
        public static ReportFormat? FromPath(string path) => Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".xlsx" => ReportFormat.Excel,
            ".pdf" => ReportFormat.Pdf,
            ".csv" => ReportFormat.Csv,
            _ => null
        };

        /// <summary>Cell text as shown on screen and in CSV and PDF files (culture independent).</summary>
        public static string Text(object? value, ReportColumnKind kind) => value switch
        {
            null => "",
            DateTime d => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            double ratio when kind == ReportColumnKind.Percent => (ratio * 100).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%",
            IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            _ => value.ToString() ?? ""
        };
    }
}
