using System;
using System.IO;
using System.Linq;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using StudentAttendanceSystem.Services;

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
                head.Cells[c].AddParagraph(table.Columns[c].Header);

            foreach (var values in table.Rows)
            {
                var row = grid.AddRow();
                for (int c = 0; c < table.Columns.Count; c++)
                    row.Cells[c].AddParagraph(ReportFormats.Text(values[c], table.Columns[c].Kind));
            }
            if (table.Rows.Count == 0)
            {
                var row = grid.AddRow();
                row.Cells[0].MergeRight = table.Columns.Count - 1;
                row.Cells[0].AddParagraph("No data in this period.");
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
            footer.AddText("Page ");
            footer.AddPageField();
            footer.AddText(" of ");
            footer.AddNumPagesField();

            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.RenderDocument();
            renderer.PdfDocument.Info.Creator = ExcelReportWriter.Author;
            renderer.PdfDocument.Save(output, closeStream: false);
        }
    }
}
