using System;
using System.IO;
using System.Linq;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using StudentAttendanceSystem.Services;
using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Reports
{
    /// <summary>
    /// A landscape A4 PDF: title, period, a table whose header repeats on every page, the note,
    /// and "Page n of m" in the footer. Uses Arial from Windows (embedded as a subset, with every
    /// letter the names need).
    /// </summary>
    public sealed class PdfReportWriter : IReportWriter
    {
        public const string FontName = "Arial";

        private static readonly object FontSetup = new();
        private static bool _fontsReady;

        public ReportFormat Format => ReportFormat.Pdf;
        public string Extension => ".pdf";

        private static void UseWindowsFonts()
        {
            lock (FontSetup)
            {
                if (_fontsReady) return;
                if (GlobalFontSettings.FontResolver == null)
                    GlobalFontSettings.UseWindowsFontsUnderWindows = true;
                _fontsReady = true;
            }
        }

        public void Write(ReportTable table, Stream output)
        {
            UseWindowsFonts();
            var document = new Document();
            document.Info.Title = table.Title;
            document.Info.Author = ExcelReportWriter.Author;
            document.Styles[StyleNames.Normal]!.Font.Name = FontName;
            document.Styles[StyleNames.Normal]!.Font.Size = 9;

            var section = document.AddSection();
            var setup = section.PageSetup;
            setup.PageFormat = PageFormat.A4;
            setup.Orientation = MigraDoc.DocumentObjectModel.Orientation.Landscape;
            setup.TopMargin = setup.BottomMargin = Unit.FromCentimeter(1.5);
            setup.LeftMargin = setup.RightMargin = Unit.FromCentimeter(1.5);

            var title = section.AddParagraph(table.Title);
            title.Format.Font.Size = 16;
            title.Format.Font.Bold = true;
            title.Format.SpaceAfter = Unit.FromPoint(4);
            foreach (var line in table.Subtitle.Append(table.GeneratedText))
                section.AddParagraph(line).Format.Font.Color = Colors.DimGray;
            section.AddParagraph().Format.SpaceAfter = Unit.FromPoint(6);

            // Landscape A4 is 29.7 cm wide; the columns share what is left after the margins.
            double available = 29.7 - 3.0;
            float total = table.Columns.Sum(c => c.Width);
            var grid = section.AddTable();
            grid.Borders.Width = 0.5;
            grid.Borders.Color = Colors.LightGray;
            grid.TopPadding = grid.BottomPadding = Unit.FromPoint(2);
            foreach (var column in table.Columns)
            {
                var col = grid.AddColumn(Unit.FromCentimeter(available * column.Width / total));
                col.Format.Alignment = column.Kind is ReportColumnKind.Number or ReportColumnKind.Percent
                    ? ParagraphAlignment.Right : ParagraphAlignment.Left;
            }

            var head = grid.AddRow();
            head.HeadingFormat = true;
            head.Format.Font.Bold = true;
            head.Shading.Color = MigraDoc.DocumentObjectModel.Color.FromRgb(238, 240, 255);
            for (int c = 0; c < table.Columns.Count; c++)
            {
                var header = head.Cells[c].AddParagraph(table.Columns[c].Header);
                header.Format.Font.Size = HeaderSize(table.Columns[c].Header, grid.Columns[c].Width.Point);
            }

            foreach (var values in table.Rows)
            {
                var row = grid.AddRow();
                for (int c = 0; c < table.Columns.Count; c++)
                    row.Cells[c].AddParagraph(ReportFormats.Display(values[c], table.Columns[c].Kind));
            }
            if (table.Rows.Count == 0)
            {
                var row = grid.AddRow();
                row.Cells[0].MergeRight = table.Columns.Count - 1;
                row.Cells[0].AddParagraph(L.T("No data in this period."));
            }

            if (table.Note != null)
            {
                var note = section.AddParagraph(table.Note);
                note.Format.SpaceBefore = Unit.FromPoint(8);
                note.Format.Font.Color = Colors.DimGray;
            }

            var footer = section.Footers.Primary.AddParagraph();
            footer.Format.Alignment = ParagraphAlignment.Right;
            footer.Format.Font.Size = 8;
            // "Page {0} of {1}" in the language of the interface, with the page fields in place of {0} and {1}.
            string[] parts = L.T("Page {0} of {1}").Split(["{0}", "{1}"], StringSplitOptions.None);
            footer.AddText(parts[0]);
            footer.AddPageField();
            footer.AddText(parts.Length > 1 ? parts[1] : " / ");
            footer.AddNumPagesField();
            if (parts.Length > 2) footer.AddText(parts[2]);

            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.RenderDocument();
            renderer.PdfDocument.Info.Creator = ExcelReportWriter.Author;
            renderer.PdfDocument.Save(output, closeStream: false);
        }

        /// <summary>
        /// The font size of a column header: 9 pt, or smaller when its longest word is wider than the column
        /// (a word is never broken, and Dutch and Turkish have long compound words such as "Afwezigheidsstatus").
        /// </summary>
        public static double HeaderSize(string header, double columnPoints)
        {
            UseWindowsFonts();     // before any font is measured: the setting can not change once it was read
            const double size = 9;
            using var measure = XGraphics.CreateMeasureContext(new XSize(1000, 1000), XGraphicsUnit.Point, XPageDirection.Downwards);
            var font = new XFont(FontName, size, XFontStyleEx.Bold);
            double widest = header.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => measure.MeasureString(w, font).Width).DefaultIfEmpty(0).Max();
            double room = columnPoints - 2 * Unit.FromCentimeter(0.12).Point - 1;
            return widest <= room ? size : Math.Max(6, Math.Floor(size * room / widest * 10) / 10);
        }
    }
}
