using System;
using System.IO;
using ClosedXML.Excel;
using StudentAttendanceSystem.Services;
using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Reports
{
    /// <summary>
    /// An .xlsx workbook with one sheet: title, period, an Excel table with filters (numbers,
    /// percentages and dates as real values), and the note. Text is stored as text, never as a
    /// formula. The file's author is the application, not the Windows user.
    /// </summary>
    public sealed class ExcelReportWriter : IReportWriter
    {
        public const string Author = "Student Attendance Management System";

        public ReportFormat Format => ReportFormat.Excel;
        public string Extension => ".xlsx";

        public void Write(ReportTable table, Stream output)
        {
            using var workbook = new XLWorkbook();
            workbook.Properties.Author = Author;
            workbook.Properties.LastModifiedBy = Author;
            workbook.Properties.Title = table.Title;
            workbook.Properties.Created = table.GeneratedAt;
            workbook.Properties.Modified = table.GeneratedAt;

            var sheet = workbook.Worksheets.Add(SheetName(table.Title));
            sheet.Cell(1, 1).SetValue(table.Title);
            sheet.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
            int row = 2;
            foreach (var line in table.Subtitle)
                sheet.Cell(row++, 1).SetValue(line);
            sheet.Cell(row++, 1).SetValue(table.GeneratedText);
            row++;

            int header = row;
            for (int c = 0; c < table.Columns.Count; c++)
                sheet.Cell(header, c + 1).SetValue(table.Columns[c].Header);
            for (int r = 0; r < table.Rows.Count; r++)
                for (int c = 0; c < table.Columns.Count; c++)
                    Set(sheet.Cell(header + 1 + r, c + 1), table.Rows[r][c], table.Columns[c].Kind);

            var range = sheet.Range(header, 1, header + Math.Max(1, table.Rows.Count), table.Columns.Count);
            var excelTable = range.CreateTable("Report");
            excelTable.Theme = XLTableTheme.TableStyleLight9;
            excelTable.ShowAutoFilter = true;
            if (table.Rows.Count == 0)
                sheet.Cell(header + 1, 1).SetValue(L.T("No data in this period."));

            if (table.Note != null)
                sheet.Cell(header + Math.Max(1, table.Rows.Count) + 2, 1).SetValue(table.Note);

            sheet.SheetView.FreezeRows(header);
            sheet.Columns(1, table.Columns.Count).AdjustToContents(header, header + table.Rows.Count, 8, 60);
            sheet.PageSetup.PageOrientation = XLPageOrientation.Landscape;
            sheet.PageSetup.FitToPages(1, 0);
            sheet.PageSetup.SetRowsToRepeatAtTop(header, header);

            workbook.SaveAs(output);
        }

        private static void Set(IXLCell cell, object? value, ReportColumnKind kind)
        {
            switch (value)
            {
                case null:
                    break;
                case DateTime date:
                    cell.SetValue(date);
                    cell.Style.DateFormat.Format = "yyyy-mm-dd";
                    break;
                case double ratio when kind == ReportColumnKind.Percent:
                    cell.SetValue(ratio);
                    cell.Style.NumberFormat.Format = "0.0%";
                    break;
                case int number:
                    cell.SetValue(number);
                    break;
                case double number:
                    cell.SetValue(number);
                    break;
                default:
                    cell.SetValue(ReportFormats.Text(value, kind));    // text, never a formula
                    break;
            }
        }

        /// <summary>A valid sheet name: at most 31 characters, none of : \ / ? * [ ].</summary>
        public static string SheetName(string title)
        {
            var name = new string(Array.FindAll(title.ToCharArray(), ch => ":\\/?*[]".IndexOf(ch) < 0));
            return name.Length > 31 ? name[..31] : name;
        }
    }
}
