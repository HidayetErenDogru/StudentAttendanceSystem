using System.IO.Compression;
using System.Text;
using System.Windows.Forms;
using ClosedXML.Excel;
using PdfSharp.Pdf.IO;
using StudentAttendanceSystem.Forms;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Reports;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>Attendance reports: their numbers, who may see what, and the CSV, Excel and PDF files.</summary>
public class ReportTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 3, 2);           // a Monday

    private readonly TestDatabase _db = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly string _folder = Path.Combine(TestDatabase.TempFolder, "reports-" + Guid.NewGuid().ToString("N"));
    private readonly int _math, _art, _ada, _bob, _eve;

    public ReportTests()
    {
        TestAccess.DatabaseAdmin();
        Directory.CreateDirectory(_folder);
        _math = TestData.AddCourse("MTH101", "Mathematics");
        _art = TestData.AddCourse("ART200", "Art History");
        _ada = TestData.AddStudent("R-001", "Ada Örnek");
        _bob = TestData.AddStudent("R-002", "Bob Şahin");
        _eve = TestData.AddStudent("R-003", "=HYPERLINK(\"http://x\",\"click\")");   // a name that looks like a formula
        TestData.Enroll(_math, _ada, _bob, _eve);
        TestData.Enroll(_art, _ada);

        // Ada misses 4 Mathematics lessons (fails); one of them is before the report period.
        var records = new List<AttendanceRecord>();
        for (int i = 0; i < 5; i++)
        {
            var date = Day.AddDays(7 * i);
            records.Add(TestData.Record(_ada, _math, date, i < 4 ? AttendanceStatus.Absent : AttendanceStatus.Present));
            records.Add(TestData.Record(_bob, _math, date, i == 2 ? AttendanceStatus.Excused : AttendanceStatus.Present));
        }
        records.Add(TestData.Record(_ada, _art, Day.AddDays(1), AttendanceStatus.Present));
        new AttendanceRepository().SaveAttendance(records);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        _db.Dispose();
    }

    private static ReportService Service(Authorizer? access = null) =>
        new(new ReportRepository(), access ?? TestAccess.DatabaseAdmin(),
            new IReportWriter[] { new ExcelReportWriter(), new PdfReportWriter(), new CsvReportWriter() }, new ManualClock());

    /// <summary>Period without the first Mathematics lesson.</summary>
    private static ReportRequest Request(ReportKind kind, int? courseId = null) => new(kind, Day.AddDays(1), Day.AddDays(60), courseId);

    private string PathFor(string extension) => Path.Combine(_folder, "report" + extension);

    private static List<AuditEntry> Exports() =>
        new AuditLogRepository().ReadAll().Where(e => e.Action == AuditAction.ReportExported).ToList();

    // ---- numbers -------------------------------------------------------------------------------

    [Fact]
    public void Student_summary_counts_the_period_and_the_absence_limit_counts_every_lesson()
    {
        var table = Service().Build(Request(ReportKind.StudentSummary, _math));

        Assert.Equal(new[] { "Course", "Student number", "Full name", "Present", "Absent", "Excused", "Attendance rate",
            "Absences (all lessons)", "Absences left", "Absence status" }, table.Columns.Select(c => c.Header));
        Assert.Equal(3, table.Rows.Count);                                  // Eve is enrolled but has no records
        var ada = table.Rows.Single(r => (string)r[1]! == "R-001");
        Assert.Equal(new object?[] { "MTH101 Mathematics", "R-001", "Ada Örnek", 1, 3, 0, 0.25, 4, 0, "Failed" }, ada);
        var bob = table.Rows.Single(r => (string)r[1]! == "R-002");
        Assert.Equal(new object?[] { 3, 0, 1, 0.75, 0, 3, "OK" }, bob.Skip(3));
        var eve = table.Rows.Single(r => (string)r[1]! == "R-003");
        Assert.Null(eve[6]);                                                // no lessons: no rate
        Assert.Equal(new[] { "Period: 2026-03-03 to 2026-05-01", "Course: MTH101 Mathematics" }, table.Subtitle);
        Assert.Contains("more than 3 absences fail the course", table.Note);
    }

    [Fact]
    public void Course_summary_has_one_row_per_course_with_lessons_of_the_period_and_failed_students()
    {
        var table = Service().Build(Request(ReportKind.CourseSummary));

        Assert.Equal(2, table.Rows.Count);
        var art = table.Rows[0];
        Assert.Equal(new object?[] { "ART200", "Art History", "", 1, 1, 1, 0, 0, 1.0, 0 }, art);
        var math = table.Rows[1];
        Assert.Equal(new object?[] { "MTH101", "Mathematics", "", 3, 4, 4, 3, 1, 0.5, 1 }, math);
        Assert.Equal("Course: All courses", table.Subtitle[1]);
    }

    [Fact]
    public void Records_list_every_status_of_the_period_in_date_order()
    {
        var table = Service().Build(Request(ReportKind.AttendanceRecords));

        Assert.Equal(9, table.Rows.Count);                                  // 2 per Mathematics lesson x 4, and Art
        Assert.Equal(Day.AddDays(1), table.Rows[0][0]);
        Assert.Equal("ART200 Art History", table.Rows[0][1]);
        Assert.True(table.Rows.Select(r => (DateTime)r[0]!).SequenceEqual(table.Rows.Select(r => (DateTime)r[0]!).Order()));
        Assert.DoesNotContain(table.Rows, r => (DateTime)r[0]! < Day.AddDays(1));
    }

    [Fact]
    public void A_period_that_ends_before_it_starts_is_refused()
    {
        var wrong = new ReportRequest(ReportKind.StudentSummary, Day, Day.AddDays(-1));

        Assert.Equal(new[] { "The start date must not be after the end date." }, ReportService.Validate(wrong));
        Assert.False(Service().Export(wrong, ReportFormat.Csv, PathFor(".csv")).Succeeded);
        Assert.False(File.Exists(PathFor(".csv")));
        Assert.NotEmpty(ReportService.Validate(new ReportRequest(ReportKind.StudentSummary, Day, Day.AddYears(11))));
    }

    // ---- access ------------------------------------------------------------------------------------

    [Fact]
    public void Instructors_report_on_their_own_courses_only()
    {
        var teacher = TestAuth.AddUser("report.teacher", TestAuth.NewPassword());
        new CourseRepository().AssignToInstructor(teacher.UserID, [_art], "Report Teacher");
        var service = Service(TestAccess.For(TestAccess.Session(teacher)));

        var all = service.Build(Request(ReportKind.CourseSummary));
        Assert.Equal("Art History", (string)Assert.Single(all.Rows)[1]!);
        Assert.Equal("Course: All of your courses", all.Subtitle[1]);
        Assert.All(service.Build(Request(ReportKind.AttendanceRecords)).Rows, r => Assert.Equal("ART200 Art History", r[1]));

        Assert.Throws<AccessDeniedException>(() => service.Build(Request(ReportKind.StudentSummary, _math)));
        Assert.Throws<AccessDeniedException>(() => service.Export(Request(ReportKind.StudentSummary, _math), ReportFormat.Csv, PathFor(".csv")));
        Assert.False(File.Exists(PathFor(".csv")));
        Assert.True(RolePermissions.Has(UserRole.Instructor, Permission.ExportReports));
    }

    // ---- files ---------------------------------------------------------------------------------------

    [Fact]
    public void Csv_is_utf8_with_bom_quoted_and_safe_from_formulas()
    {
        Assert.True(Service().Export(Request(ReportKind.StudentSummary, _math), ReportFormat.Csv, PathFor(".csv")).Succeeded);

        var bytes = File.ReadAllBytes(PathFor(".csv"));
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var lines = Encoding.UTF8.GetString(bytes[3..]).Split("\r\n");
        Assert.Equal("Course,Student number,Full name,Present,Absent,Excused,Attendance rate,Absences (all lessons),Absences left,Absence status", lines[0]);
        Assert.Contains("MTH101 Mathematics,R-001,Ada Örnek,1,3,0,25.0%,4,0,Failed", lines);
        Assert.Contains("MTH101 Mathematics,R-003,\"'=HYPERLINK(\"\"http://x\"\",\"\"click\"\")\",0,0,0,,0,3,OK", lines);
        Assert.Equal("", lines[^1]);                                        // ends with a line break
        Assert.Equal(5, lines.Length);
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("two\nlines", "\"two\nlines\"")]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+90", "'+90")]
    [InlineData("-5", "'-5")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("", "")]
    public void Csv_fields(string value, string expected) => Assert.Equal(expected, CsvReportWriter.Field(value));

    [Fact]
    public void Excel_has_typed_values_text_never_formulas_and_no_windows_user_name()
    {
        Assert.True(Service().Export(Request(ReportKind.StudentSummary, _math), ReportFormat.Excel, PathFor(".xlsx")).Succeeded);

        using (var workbook = new XLWorkbook(PathFor(".xlsx")))
        {
            var sheet = workbook.Worksheet(1);
            Assert.Equal("Student attendance summary", sheet.Name);
            Assert.Equal("Student attendance summary", sheet.Cell(1, 1).GetString());
            var table = sheet.Tables.Single();
            Assert.Equal("Full name", table.HeadersRow().Cell(3).GetString());
            var ada = table.DataRange.Rows().Single(r => r.Cell(2).GetString() == "R-001");
            Assert.Equal("Ada Örnek", ada.Cell(3).GetString());
            Assert.Equal(XLDataType.Number, ada.Cell(5).DataType);
            Assert.Equal(3, ada.Cell(5).GetDouble());
            Assert.Equal(0.25, ada.Cell(7).GetDouble());
            Assert.Equal("0.0%", ada.Cell(7).Style.NumberFormat.Format);
            var eve = table.DataRange.Rows().Single(r => r.Cell(2).GetString() == "R-003");
            Assert.False(eve.Cell(3).HasFormula);
            Assert.Equal("=HYPERLINK(\"http://x\",\"click\")", eve.Cell(3).GetString());
            Assert.Equal(ExcelReportWriter.Author, workbook.Properties.Author);
        }

        using var zip = ZipFile.OpenRead(PathFor(".xlsx"));
        foreach (var part in zip.Entries)                                   // every part of the package, properties included
        {
            using var reader = new StreamReader(part.Open());
            Assert.DoesNotContain(Environment.UserName, reader.ReadToEnd(), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Pdf_has_every_page_and_names_the_application_as_author()
    {
        // Enough rows for several pages.
        int many = TestData.AddCourse("BIG", "Big Course");
        var ids = Enumerable.Range(1, 60).Select(i => TestData.AddStudent($"B-{i:000}", $"Çağla İnce {i}")).ToArray();
        TestData.Enroll(many, ids);
        new AttendanceRepository().SaveAttendance(ids.Select(id => TestData.Record(id, many, Day.AddDays(2), AttendanceStatus.Present)).ToList());

        Assert.True(Service().Export(Request(ReportKind.StudentSummary, many), ReportFormat.Pdf, PathFor(".pdf")).Succeeded);

        var bytes = File.ReadAllBytes(PathFor(".pdf"));
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
        Assert.DoesNotContain(Environment.UserName, Encoding.Latin1.GetString(bytes), StringComparison.OrdinalIgnoreCase);
        using var pdf = PdfReader.Open(PathFor(".pdf"), PdfDocumentOpenMode.Import);
        Assert.True(pdf.PageCount >= 2, $"{pdf.PageCount} page(s)");
        Assert.Equal(ExcelReportWriter.Author, pdf.Info.Author);
        Assert.Equal("Student attendance summary", pdf.Info.Title);
    }

    [Fact]
    public void An_empty_report_is_still_a_valid_file_in_every_format()
    {
        var empty = new ReportRequest(ReportKind.AttendanceRecords, new DateTime(2020, 1, 1), new DateTime(2020, 1, 31));
        foreach (var (format, extension) in new[] { (ReportFormat.Excel, ".xlsx"), (ReportFormat.Pdf, ".pdf"), (ReportFormat.Csv, ".csv") })
            Assert.True(Service().Export(empty, format, PathFor(extension)).Succeeded, extension);

        using (var workbook = new XLWorkbook(PathFor(".xlsx")))
            Assert.Equal("No data in this period.", workbook.Worksheet(1).Tables.Single().DataRange.FirstCell().GetString());
        using (var pdf = PdfReader.Open(PathFor(".pdf"), PdfDocumentOpenMode.Import))
            Assert.Equal(1, pdf.PageCount);
        Assert.Equal("Date,Course,Student number,Full name,Status\r\n", File.ReadAllText(PathFor(".csv")));
    }

    [Fact]
    public void Exports_are_audited_without_names_or_the_file_path()
    {
        Service().Export(Request(ReportKind.StudentSummary, _math), ReportFormat.Excel, PathFor(".xlsx"));

        var entry = Assert.Single(Exports());
        Assert.Equal(AuditOutcome.Success, entry.Outcome);
        Assert.Equal("Report", entry.EntityType);
        Assert.Equal(_math, entry.EntityID);
        Assert.Equal("Student attendance summary, Excel, 3 rows, 2026-03-03 to 2026-05-01, course #" + _math, entry.Details);
        Assert.DoesNotContain("Ada", entry.Details);
        Assert.DoesNotContain(_folder, entry.Details);
    }

    [Fact]
    public void A_file_that_cannot_be_written_is_reported_and_the_old_file_is_kept()
    {
        File.WriteAllText(PathFor(".csv"), "old");
        using (new FileStream(PathFor(".csv"), FileMode.Open, FileAccess.Read, FileShare.None))   // open in "another program"
        {
            var result = Service().Export(Request(ReportKind.StudentSummary), ReportFormat.Csv, PathFor(".csv"));
            Assert.False(result.Succeeded);
            Assert.Contains("open in another program", result.Message);
        }
        Assert.Equal("old", File.ReadAllText(PathFor(".csv")));
        Assert.Equal(new[] { "report.csv" }, Directory.GetFiles(_folder).Select(Path.GetFileName));   // no ".writing" left
        Assert.Equal(AuditOutcome.Failure, Assert.Single(Exports()).Outcome);

        var missing = Path.Combine(_folder, "no such folder", "r.csv");
        Assert.False(Service().Export(Request(ReportKind.StudentSummary), ReportFormat.Csv, missing).Succeeded);
    }

    [Fact]
    public void Suggested_file_names_and_formats_by_extension()
    {
        var request = new ReportRequest(ReportKind.CourseSummary, new DateTime(2026, 9, 1), new DateTime(2026, 12, 11));
        Assert.Equal("course-attendance-summary_2026-09-01_2026-12-11.xlsx", Service().SuggestedFileName(request, ReportFormat.Excel));
        Assert.Equal(ReportFormat.Pdf, ReportFormats.FromPath(@"C:\x\a.PDF"));
        Assert.Null(ReportFormats.FromPath("a.txt"));
        Assert.Equal("Student attendance summ", ExcelReportWriter.SheetName("Student attendance summ"));
        Assert.Equal(31, ExcelReportWriter.SheetName(new string('a', 40)).Length);
        Assert.Equal("ab", ExcelReportWriter.SheetName("a/b?"));
    }

    // ---- page ----------------------------------------------------------------------------------------

    [Fact]
    public void Page_shows_the_report_switches_kinds_and_exports()
    {
        Sta.Run(() =>
        {
            using var page = new ReportsPage(Service(),
                new CourseService(new CourseRepository(), TestAccess.DatabaseAdmin()), _dialogs);
            page.From.Value = Day.AddDays(1);
            page.To.Value = Day.AddDays(60);
            page.OnNavigatedTo(null);

            Assert.Equal(ReportsPage.AllCourses, page.Course.Text);
            Assert.Equal(4, page.Grid.Rows.Count);                         // 3 in Mathematics, 1 in Art
            Assert.Equal("Absence status", page.Grid.Columns[^1].HeaderText);
            Assert.StartsWith("4 rows · Period: 2026-03-03 to 2026-05-01", page.Count.Text);
            Assert.True(page.NoteLabel.Visible);

            page.Kind.SelectedIndex = (int)ReportKind.AttendanceRecords;
            Assert.Equal("Status", page.Grid.Columns[^1].HeaderText);
            Assert.Equal("C4", page.Grid.StatusColumn);
            Assert.Equal("2026-03-03", page.Grid.Rows[0].Cells[0].Value);

            page.Course.SelectedIndex = page.Course.Items.Cast<ReportCourseChoice>().ToList().FindIndex(c => c.CourseID == _math);
            Assert.Equal(8, page.Grid.Rows.Count);

            page.ChooseExportPath = (owner, name) =>
            {
                Assert.Equal("attendance-records_2026-03-03_2026-05-01.xlsx", name);
                return PathFor(".pdf");
            };
            page.Export.PerformClick();
            Assert.True(File.Exists(PathFor(".pdf")));
            Assert.Contains("Report saved as report.pdf.", page.Toast.Message);

            page.ExportTo(PathFor(".txt"));
            Assert.Equal("Not exported", _dialogs.Messages.Last().Title);
            Assert.False(File.Exists(PathFor(".txt")));

            page.From.Value = Day.AddDays(90);                              // after "To"
            Assert.False(page.Export.Enabled);
            Assert.Null(page.Current);
            Assert.Equal("The start date must not be after the end date.", page.Count.Text);
            Assert.Equal(0, page.Grid.Rows.Count);
        });
    }

    /// <summary>Notices the cursor while the file is written (audit D9: exports run on the window's thread).</summary>
    private sealed class CursorWatchingWriter : IReportWriter
    {
        public ReportFormat Format => ReportFormat.Csv;
        public string Extension => ".csv";
        public Cursor? Seen { get; private set; }

        public void Write(ReportTable table, Stream output)
        {
            Seen = Cursor.Current;
            output.WriteByte((byte)'x');
        }
    }

    [Fact]
    public void Exporting_shows_the_wait_cursor_until_the_file_is_written()
    {
        Sta.Run(() =>
        {
            var writer = new CursorWatchingWriter();
            var service = new ReportService(new ReportRepository(), TestAccess.DatabaseAdmin(), new IReportWriter[] { writer }, new ManualClock());
            using var page = new ReportsPage(service, new CourseService(new CourseRepository(), TestAccess.DatabaseAdmin()), _dialogs);
            page.OnNavigatedTo(null);
            Cursor.Current = Cursors.Default;

            page.ExportTo(PathFor(".csv"));

            Assert.True(File.Exists(PathFor(".csv")));
            Assert.Equal(Cursors.WaitCursor, writer.Seen);
            Assert.Equal(Cursors.Default, Cursor.Current);
        });
    }
}
