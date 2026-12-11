using System.IO;
using System.Linq;
using System.Text;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Reports
{
    /// <summary>
    /// RFC 4180 CSV: a header row and the data, comma separated, CRLF line ends, UTF-8 with a byte
    /// order mark (so Excel shows non-English letters correctly). Text that a spreadsheet would run
    /// as a formula (starting with =, +, -, @, tab or carriage return) gets a leading apostrophe.
    /// </summary>
    public sealed class CsvReportWriter : IReportWriter
    {
        public ReportFormat Format => ReportFormat.Csv;
        public string Extension => ".csv";

        public void Write(ReportTable table, Stream output)
        {
            using var writer = new StreamWriter(output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true) { NewLine = "\r\n" };
            writer.WriteLine(string.Join(",", table.Columns.Select(c => Field(c.Header))));
            foreach (var row in table.Rows)
                writer.WriteLine(string.Join(",", table.Columns.Select((c, i) =>
                    Field(ReportFormats.Text(row[i], c.Kind), guard: c.Kind == ReportColumnKind.Text))));
        }

        /// <summary>One field, quoted when it holds a comma, quote or line break.</summary>
        public static string Field(string value, bool guard = true)
        {
            if (guard && value.Length > 0 && "=+-@\t\r".Contains(value[0]))
                value = "'" + value;
            return value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
        }
    }
}
