using System.Drawing;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using StudentAttendanceSystem.Forms;
using StudentAttendanceSystem.Localization;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// English, Turkish and Dutch: the translation catalogs match the texts in the source, every page
/// is built and fits in each language, and switching the language keeps the user signed in.
/// Every test puts the language back to English.
/// </summary>
public class LocalizationTests : IDisposable
{
    private static readonly AppLanguage[] Translated = [AppLanguage.Turkish, AppLanguage.Dutch];

    private readonly TestDatabase _db = new(seedDemoData: true);
    private readonly string _prefs = Path.Combine(TestDatabase.TempFolder, $"prefs-{Guid.NewGuid():N}.json");

    public LocalizationTests()
    {
        L.Use(AppLanguage.English);
        L.ClearMissing();
    }

    public void Dispose()
    {
        L.Use(AppLanguage.English);
        L.ClearMissing();
        Theme.Set(ThemeMode.Light);
        if (File.Exists(_prefs)) File.Delete(_prefs);
        _db.Dispose();
    }

    // ---- the catalogs ----------------------------------------------------------------------------

    private static string ProjectFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "StudentAttendanceSystem.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "src", "StudentAttendanceSystem");
    }

    private const string Literal = "\"((?:[^\"\\\\]|\\\\.)*)\"";

    /// <summary>A C# string literal's text: \" and \\ and \n unescaped.</summary>
    private static string Unescape(string literal) => Regex.Unescape(literal);

    private static readonly Regex WithContext = new(@"\bL\.T\(\s*" + Literal + @"\s*,\s*" + Literal + @"\s*\)");

    /// <summary>Every English text the source asks to translate with L.T, L.F or L.Plural.</summary>
    private static HashSet<string> SourceKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var patterns = new[]
        {
            new Regex(@"\bL\.(?:T|F)\(\s*" + Literal),
            new Regex(@"\bL\.Plural\([^;]*?" + Literal + @"\s*,\s*" + Literal),
            new Regex(@"\bL\.(?:F|T)\([^;""]*?\?\s*" + Literal + @"\s*:\s*" + Literal),
        };
        foreach (var file in Directory.GetFiles(ProjectFolder(), "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)))
        {
            string code = File.ReadAllText(file);
            foreach (var pattern in patterns)
                foreach (Match m in pattern.Matches(code))
                    for (int g = 1; g < m.Groups.Count; g++)
                        if (m.Groups[g].Success) keys.Add(Unescape(m.Groups[g].Value));
            // L.T("Failed", "course result") is looked up as "[course result] Failed".
            foreach (Match m in WithContext.Matches(code))
                keys.Add("[" + Unescape(m.Groups[2].Value) + "] " + Unescape(m.Groups[1].Value));
        }
        return keys;
    }

    /// <summary>Texts translated through a variable: enum names, stored values and constants.</summary>
    private static HashSet<string> DynamicKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal)
        {
            MainForm.AppTitle, AuditLogPage.AllUsers, AuditLogPage.AllActions, AuditLogPage.AllOutcomes, AuditLogPage.NoUser,
            EnrollmentsPage.ShowAll, EnrollmentsPage.ShowEnrolled, EnrollmentsPage.ShowNotEnrolled,
            HistoryPage.AllStatuses, NotificationsPage.AllStatuses, ReportsPage.AllCourses,
            UsersPage.RoleInstructor, UsersPage.RoleAdministrator,
            "Inactive", "Locked", "Password change due", "Active",
            "Student attendance summary", "Course attendance summary", "Attendance records",
        };
        foreach (var action in Enum.GetValues<AuditAction>()) keys.Add(AuditLogPage.ActionText(action));
        foreach (var outcome in Enum.GetValues<AuditOutcome>()) keys.Add(outcome.ToString());
        foreach (var status in Enum.GetValues<OutboxStatus>()) keys.Add(status.ToString());
        keys.UnionWith(StatusColors.Known);
        keys.UnionWith(AttendanceStatus.All);
        return keys;
    }

    private static Dictionary<string, string> CatalogFile(string code)
    {
        string json = File.ReadAllText(Path.Combine(ProjectFolder(), "Localization", code + ".json"));
        return JsonSerializer.Deserialize<Dictionary<string, string>>(json)!;
    }

    [Theory]
    [InlineData("tr")]
    [InlineData("nl")]
    public void Every_text_in_the_source_has_a_translation_and_the_catalog_has_no_unused_texts(string code)
    {
        var catalog = CatalogFile(code);
        var used = SourceKeys();
        used.UnionWith(DynamicKeys());

        var missing = used.Where(k => !catalog.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0, $"{code}.json has no translation for:\n" + string.Join("\n", missing));

        var unused = catalog.Keys.Where(k => !used.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.True(unused.Count == 0, $"{code}.json has texts the source no longer uses:\n" + string.Join("\n", unused));

        Assert.True(used.Count > 500, $"only {used.Count} texts found: the source scan is broken");
    }

    [Theory]
    [InlineData("tr")]
    [InlineData("nl")]
    public void Translations_are_not_empty_and_keep_every_placeholder(string code)
    {
        var placeholder = new Regex(@"\{\d+(?::[^}]*)?\}");
        foreach (var (english, text) in CatalogFile(code))
        {
            Assert.False(string.IsNullOrWhiteSpace(text), $"{code}: \"{english}\" is empty");
            var expected = placeholder.Matches(english).Select(m => m.Value).Order(StringComparer.Ordinal);
            var actual = placeholder.Matches(text).Select(m => m.Value).Order(StringComparer.Ordinal);
            Assert.True(expected.SequenceEqual(actual), $"{code}: \"{text}\" does not keep the placeholders of \"{english}\"");
            Assert.Equal(english.StartsWith(' '), text.StartsWith(' '));
            Assert.Equal(english.Contains('|'), text.Contains('|'));       // file dialog filters
            _ = string.Format(CultureInfo.InvariantCulture, text, new object[10].Select((_, i) => (object)i).ToArray());
        }
    }

    [Fact]
    public void Page_numbers_of_the_pdf_footer_come_in_order_in_every_language()
    {
        foreach (var language in Translated)
        {
            L.Use(language);
            string footer = L.T("Page {0} of {1}");
            Assert.True(footer.IndexOf("{0}", StringComparison.Ordinal) < footer.IndexOf("{1}", StringComparison.Ordinal), footer);
        }
    }

    [Fact]
    public void The_embedded_catalogs_are_loaded_and_unknown_texts_fall_back_to_English()
    {
        L.Use(AppLanguage.Turkish);
        Assert.Equal("Kaydet", L.T("Save"));
        Assert.Equal("Ders: SPM401", L.F("Course: {0}", "SPM401"));
        L.Use(AppLanguage.Dutch);
        Assert.Equal("Opslaan", L.T("Save"));
        Assert.Equal("3 studenten", L.Plural(3, "{0} student", "{0} students"));
        Assert.Equal("1 student", L.Plural(1, "{0} student", "{0} students"));

        L.ClearMissing();
        Assert.Equal("Not a known text", L.T("Not a known text"));
        Assert.Contains("Not a known text", L.Missing);

        L.Use(AppLanguage.English);
        Assert.Equal("Save", L.T("Save"));
        Assert.Same(CultureInfo.InvariantCulture, L.Culture);
    }

    [Fact]
    public void Numbers_dates_and_percentages_follow_the_language()
    {
        var day = new DateTime(2026, 1, 1);
        Assert.Equal("Thu, 01 Jan 2026", L.Date(day));
        Assert.Equal("83.3%", L.Percent(0.8333));

        L.Use(AppLanguage.Turkish);
        Assert.Equal("Per, 01 Oca 2026", L.Date(day));
        Assert.Equal("%83,3", L.Percent(0.8333));
        Assert.Equal("Bu derste 2 devamsızlık hakkınız kaldı.", AbsencePolicy.BuildStudentMessage(AbsencePolicy.MaxAllowedAbsences - 2));

        L.Use(AppLanguage.Dutch);
        Assert.Equal("do, 01 jan 2026", L.Date(day));
        Assert.Equal("83,3%", L.Percent(0.8333));
        Assert.Equal("1.234 items", L.Plural(1234, "{0:N0} entry", "{0:N0} entries"));

        // Report cells: on screen and in the PDF in the language's format, in CSV files always the same.
        Assert.Equal("83,3%", ReportFormats.Display(0.8333, ReportColumnKind.Percent));
        Assert.Equal("83.3%", ReportFormats.Text(0.8333, ReportColumnKind.Percent));
        Assert.Equal("2026-01-01", ReportFormats.Display(day, ReportColumnKind.Date));
        L.Use(AppLanguage.Turkish);
        Assert.Equal("%83,3", ReportFormats.Display(0.8333, ReportColumnKind.Percent));
        Assert.Equal("83.3%", ReportFormats.Text(0.8333, ReportColumnKind.Percent));
    }

    [Fact]
    public void The_language_is_read_from_the_system_and_saved_as_a_preference()
    {
        Assert.Equal(AppLanguage.Turkish, L.FromCulture("tr-TR"));
        Assert.Equal(AppLanguage.Dutch, L.FromCulture("nl-BE"));
        Assert.Equal(AppLanguage.English, L.FromCulture("de-DE"));
        Assert.Equal(AppLanguage.English, L.FromCulture(null));

        var preferences = new PreferencesService(new JsonPreferencesRepository(_prefs));
        Assert.Equal(AppLanguage.Dutch, preferences.GetLanguage(AppLanguage.Dutch));      // nothing saved yet
        Assert.True(preferences.TrySaveLanguage(AppLanguage.Turkish));
        Assert.Equal(AppLanguage.Turkish, new PreferencesService(new JsonPreferencesRepository(_prefs)).GetLanguage(AppLanguage.English));
    }

    /// <summary>
    /// Regression (audit D2): the window for an unexpected error, and the logo's name for screen
    /// readers, were written in English without L.T, so they stayed English in Turkish and Dutch,
    /// and the catalog checks above only see texts that are passed to L.T. This scan finds texts
    /// in the interface code that look like a sentence and are not passed to L.T, L.F or L.Plural.
    /// </summary>
    [Fact]
    public void Interface_code_shows_no_sentence_that_bypasses_the_catalogs()
    {
        string folder = ProjectFolder();
        var files = Directory.GetFiles(Path.Combine(folder, "Forms"), "*.cs").Append(Path.Combine(folder, "Program.cs"));
        var literal = new Regex("(?<![$@])" + Literal);
        var sentence = new Regex(@"^[A-Z][a-z']*[ ,.:][^""]*[a-z]");
        var translated = new Regex(@"\bL\.(T|F|Plural)\(\s*$|\bL\.Plural\([^;]*,\s*$");
        var notShown = new Regex(@"new \w*Exception\(\s*$|\bthrow\b|\bconst string\b");

        var found = new List<string>();
        foreach (string file in files)
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (Regex.IsMatch(lines[i], @"^\s*(//|\*|\[)")) continue;
                foreach (Match m in literal.Matches(lines[i]))
                {
                    string text = m.Groups[1].Value;
                    if (!sentence.IsMatch(text) || text.StartsWith("Segoe ", StringComparison.Ordinal)) continue;   // font names
                    string before = lines[i][..m.Index];
                    if (before.Trim().Length == 0 && i > 0) before = lines[i - 1];     // the literal starts a new line
                    if (translated.IsMatch(before) || notShown.IsMatch(before)) continue;
                    found.Add($"{Path.GetFileName(file)}:{i + 1}: \"{text}\"");
                }
            }
        }

        Assert.Empty(found);
    }

    [Fact]
    public void The_window_for_an_unexpected_error_is_translated_and_keeps_the_details()
    {
        var error = new InvalidOperationException("Technical detail");
        Assert.Equal(("Unexpected error", "Something went wrong and your last action may not have been completed.\n\nDetails: Technical detail"),
            Program.UnexpectedErrorText(error));

        L.Use(AppLanguage.Turkish);
        var (title, message) = Program.UnexpectedErrorText(error);
        Assert.Equal("Beklenmeyen hata", title);
        Assert.Equal("Bir sorun oluştu; son işleminiz tamamlanmamış olabilir.\n\nAyrıntılar: Technical detail", message);
        Assert.Equal("Öğrenci Yoklama Yönetim Sistemi logosu", new LogoBox().AccessibleName);
    }

    // ---- stored values stay English ----------------------------------------------------------------

    [Fact]
    public void Statuses_are_stored_in_English_and_only_shown_translated()
    {
        L.Use(AppLanguage.Turkish);

        Assert.Equal("Yok", StatusColors.Display(AttendanceStatus.Absent));
        Assert.Equal(AttendanceStatus.Absent, StatusColors.Key("Yok"));
        Assert.Equal(AttendanceStatus.Absent, StatusColors.Key(AttendanceStatus.Absent));
        Assert.Equal(StatusColors.For(AttendanceStatus.Absent), StatusColors.For("Yok"));
        Assert.Equal("Something else", StatusColors.Display("Something else"));

        // Saving attendance in Turkish stores the English status values.
        Sta.Run(() =>
        {
            using var form = OpenMain();
            form.Navigate(PageKey.Attendance);
            var page = form.Page<AttendancePage>();
            var sheet = page.Sheet!;
            var first = sheet.Entries[0];
            page.SetStatus(new[] { first }, AttendanceStatus.Absent);
            page.SaveButton.PerformClick();
            Assert.False(page.IsDirty);
            var stored = new AttendanceRepository().GetStatusesByCourseAndDate(sheet.Course.CourseID, sheet.Date);
            Assert.Equal(AttendanceStatus.Absent, stored[first.StudentID]);
            Assert.All(stored.Values, s => Assert.Contains(s, AttendanceStatus.All));
        });
    }

    // ---- every page in each language ------------------------------------------------------------

    private MainForm OpenMain()
    {
        var form = Program.CreateMainForm(new FakeDialogs(), new JsonPreferencesRepository(_prefs), TestAuth.SignedInAdmin());
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-30000, -30000);
        form.ShowInTaskbar = false;
        form.Show();
        Application.DoEvents();
        return form;
    }

    [Theory]
    [InlineData(AppLanguage.Turkish)]
    [InlineData(AppLanguage.Dutch)]
    public void Every_page_fits_at_the_minimum_window_size_and_has_no_untranslated_text(AppLanguage language)
    {
        Sta.Run(() =>
        {
            L.Use(language);
            L.ClearMissing();
            using var form = OpenMain();
            form.Size = form.MinimumSize;
            UiLayout.AssertEveryPageFits(form);

            foreach (var (key, button) in form.NavButtons)
                Assert.True(button.TextFits, $"{language}: the menu item \"{button.Text}\" ({key}) is shortened");
            Assert.True(form.ThemeButton.TextFits, $"{language}: \"{form.ThemeButton.Text}\" is shortened");
            Assert.True(form.LanguageButton.TextFits, $"{language}: \"{form.LanguageButton.Text}\" is shortened");

            Assert.Equal(L.T("Dashboard") + " - " + L.T(MainForm.AppTitle), form.Text.Replace(form.CurrentPage!.Title, L.T("Dashboard")));
            Assert.Empty(L.Missing);
        });
    }

    [Theory]
    [InlineData(AppLanguage.English)]
    [InlineData(AppLanguage.Turkish)]
    [InlineData(AppLanguage.Dutch)]
    public void Save_summary_fits_its_window_and_shows_the_messages(AppLanguage language)
    {
        // In Dutch the footer text widened the window's layout: the Close button was cut off and the
        // table had no room for a single message.
        Sta.Run(() =>
        {
            L.Use(language);
            var day = new DateTime(2026, 11, 30);
            var notices = new List<StudentAbsenceNotice>
            {
                new("20250101", AbsencePolicy.BuildStudentMessage(2), "Student One", 2),
                new("20250104", AbsencePolicy.BuildStudentMessage(1), "Student Two", 1),
                new("20250107", AbsencePolicy.BuildStudentMessage(3), "Student Three", 3)
            };
            var result = new AttendanceSaveResult(10, new InstructorAlert("Cyber Security", day, 3), notices) { Undelivered = 1 };
            using var dialog = new SaveSummaryDialog(new SaveSummary("Cyber Security", day, 6, 3, 1, result))
            {
                StartPosition = FormStartPosition.Manual, Location = new Point(-30000, -30000), ShowInTaskbar = false
            };
            dialog.Show();
            Application.DoEvents();
            Assert.True(dialog.Grid.DisplayedRowCount(includePartialRow: false) >= 2, $"{language}: fewer than two messages are visible");

            // 760 pixels at 150 % is the room of a 507 pixel window at 100 %: what the dialog had when its
            // size was not scaled. Whatever the width, nothing may stick out of the window.
            dialog.MinimumSize = Size.Empty;
            foreach (int width in new[] { dialog.Width, 507 })
            {
                dialog.Size = new Size(width, dialog.Height);
                Application.DoEvents();
                var root = (TableLayoutPanel)dialog.Controls[0];
                foreach (Control c in root.Controls)
                    Assert.True(c.Right <= root.ClientSize.Width + 1, $"{language}, {width}px: {c.GetType().Name} is {c.Right - root.ClientSize.Width}px wider than the window");
                var close = Sta.All<AppButton>(dialog).Single();
                var inside = dialog.RectangleToScreen(dialog.ClientRectangle);
                Assert.True(inside.Contains(close.RectangleToScreen(close.ClientRectangle)), $"{language}, {width}px: the Close button is cut off");
            }
        });
    }

    [Fact]
    public void Texts_translated_through_a_variable_all_have_a_translation()
    {
        foreach (var language in Translated)
        {
            L.Use(language);
            L.ClearMissing();
            foreach (var key in DynamicKeys()) L.T(key);
            foreach (var kind in Enum.GetValues<ReportKind>()) ReportService.Title(kind);
            Assert.Empty(L.Missing);
        }
    }

    [Theory]
    [InlineData(AppLanguage.Turkish, "Can,Çağla,Deniz,Hakan,Irmak,İrem,Kaan,Ozan,Ömer,Selin,Şule,Zeynep")]
    [InlineData(AppLanguage.English, "Çağla,Can,Deniz,Hakan,İrem,Irmak,Kaan,Ömer,Ozan,Selin,Şule,Zeynep")]
    [InlineData(AppLanguage.Dutch, "Çağla,Can,Deniz,Hakan,İrem,Irmak,Kaan,Ömer,Ozan,Selin,Şule,Zeynep")]
    public void Names_are_sorted_by_the_alphabet_of_the_interface_language(AppLanguage language, string expected)
    {
        // SQLite compared names byte by byte, so "İrem" came after "Kaan" and "Şule" after "Zeynep".
        // Turkish has its own alphabet (Ç after C, I before İ, Ö after O); English and Dutch sort
        // the letters with their base letter.
        var names = expected.Split(',');
        int course = TestData.AddCourse("SRT101", "Sorting");
        var ids = names.Reverse().Select((name, i) => TestData.AddStudent($"S9{i:00}", name)).ToArray();
        TestData.Enroll(course, ids);
        TestData.AddCourse("SRT102", "Özel Konular");
        TestData.AddCourse("SRT103", "Zihin");

        L.Use(language);
        Assert.Equal(names, new StudentRepository().GetAll().Where(s => s.StudentNumber.StartsWith("S9")).Select(s => s.FullName));
        Assert.Equal(names, new EnrollmentRepository().GetStudentsByCourse(course).Select(s => s.FullName));
        var courses = new CourseRepository().GetAll().Select(c => c.CourseName).Where(n => n is "Özel Konular" or "Zihin" or "Operating Systems").ToList();
        Assert.Equal(["Operating Systems", "Özel Konular", "Zihin"], courses);     // Ö with O, not after Z
    }

    [Fact]
    public void Turkish_capitals_keep_the_dotted_i()
    {
        L.Use(AppLanguage.Turkish);
        Sta.Run(() =>
        {
            using var form = OpenMain();
            var dashboard = form.Page<DashboardPage>();
            Assert.Contains(Sta.All<StatCard>(dashboard), c => c.Caption == "ÖĞRENCİLER");
        });
    }

    [Fact]
    public void A_failed_course_and_a_failed_message_are_translated_differently()
    {
        L.Use(AppLanguage.Dutch);
        Assert.Equal("Gezakt", ReportService.AbsenceStatus(AbsencePolicy.MaxAllowedAbsences + 1));
        Assert.Equal("Mislukt", StatusColors.Display(nameof(OutboxStatus.Failed)));
        L.Use(AppLanguage.Turkish);
        Assert.Equal("Kaldı", ReportService.AbsenceStatus(AbsencePolicy.MaxAllowedAbsences + 1));
        L.Use(AppLanguage.English);
        Assert.Equal("Failed", ReportService.AbsenceStatus(AbsencePolicy.MaxAllowedAbsences + 1));
        Assert.Equal("Failed", L.T("Failed", "course result"));
    }

    // ---- reports ------------------------------------------------------------------------------

    [Fact]
    public void Reports_are_written_in_the_language_of_the_interface()
    {
        L.Use(AppLanguage.Dutch);
        var reports = new ReportService(new ReportRepository(), TestAccess.DatabaseAdmin(),
            new IReportWriter[] { new StudentAttendanceSystem.Reports.ExcelReportWriter(), new StudentAttendanceSystem.Reports.PdfReportWriter(), new StudentAttendanceSystem.Reports.CsvReportWriter() }, new ManualClock());
        var request = new ReportRequest(ReportKind.AttendanceRecords, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));
        var table = reports.Build(request);

        Assert.Equal("Aanwezigheidsregistraties", table.Title);
        Assert.Equal("Datum", table.Columns[0].Header);
        Assert.Contains(table.Subtitle, s => s.StartsWith("Periode: 2026-01-01 tot 2026-12-31", StringComparison.Ordinal));
        Assert.StartsWith("aanwezigheidsregistraties_", reports.SuggestedFileName(request, ReportFormat.Csv));

        foreach (var format in reports.Formats)
        {
            string path = Path.Combine(TestDatabase.TempFolder, $"report-{Guid.NewGuid():N}" + (format == ReportFormat.Excel ? ".xlsx" : format == ReportFormat.Pdf ? ".pdf" : ".csv"));
            try
            {
                Assert.True(reports.Export(request, format, path).Succeeded);
                Assert.True(new FileInfo(path).Length > 0);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
        Assert.Empty(L.Missing);
    }

    [Fact]
    public void Pdf_column_headers_get_smaller_only_when_a_long_word_does_not_fit()
    {
        double narrow = 0.8 / 14.0 * 26.7 * 28.3465;      // a 0.8 share of the student summary, in points
        Assert.Equal(9, StudentAttendanceSystem.Reports.PdfReportWriter.HeaderSize("Absent", narrow));
        double size = StudentAttendanceSystem.Reports.PdfReportWriter.HeaderSize("Afwezigheidsstatus", narrow);
        Assert.InRange(size, 6, 8.9);
        Assert.True(StudentAttendanceSystem.Reports.PdfReportWriter.HeaderSize("Geoorloofd", narrow) < 9);
    }

    // ---- switching the language -----------------------------------------------------------------

    private static (AuthService Auth, string Password) Admin()
    {
        var auth = TestAuth.CreateService();
        string password = TestAuth.NewPassword();
        auth.CreateFirstAdministrator("head.admin", "Head Administrator", password, password);
        return (auth, password);
    }

    private AppShell Shell(AuthService auth, FakeDialogs dialogs) =>
        new(auth, () => Program.CreateMainForm(dialogs, new JsonPreferencesRepository(_prefs), auth), f =>
            {
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(-30000, -30000);
                f.ShowInTaskbar = false;
            },
            new PreferencesService(new JsonPreferencesRepository(_prefs)));

    [Fact]
    public void Choosing_a_language_on_the_sign_in_window_opens_it_again_in_that_language()
    {
        Sta.Run(() =>
        {
            var (auth, _) = Admin();
            using var shell = Shell(auth, new FakeDialogs());
            var login = Assert.IsType<LoginForm>(shell.Current);
            Assert.Equal("Sign in", login.SignInButton.Text);
            login.UserName.Value = "head.admin";

            Assert.True(login.Language.SelectValue(AppLanguage.Turkish));

            var again = Assert.IsType<LoginForm>(shell.Current);
            Assert.NotSame(login, again);
            Assert.Equal("Giriş yap", again.SignInButton.Text);
            Assert.Equal("head.admin", again.UserName.Value);
            Assert.Equal(AppLanguage.Turkish, again.Language.Selected);
            Assert.Equal(AppLanguage.Turkish, new PreferencesService(new JsonPreferencesRepository(_prefs)).GetLanguage(AppLanguage.English));
            again.Close();
        });
    }

    [Fact]
    public void Changing_the_language_rebuilds_the_main_window_on_the_same_page_and_keeps_the_user_signed_in()
    {
        Sta.Run(() =>
        {
            var (auth, password) = Admin();
            using var shell = Shell(auth, new FakeDialogs());
            var login = (LoginForm)shell.Current!;
            login.UserName.Value = "head.admin";
            login.Password.Value = password;
            login.SignInButton.PerformClick();
            var main = Assert.IsType<MainForm>(shell.Current);
            Application.DoEvents();
            main.Navigate(PageKey.Reports);
            var bounds = main.Bounds;

            main.ChangeLanguage(AppLanguage.Dutch);

            var rebuilt = Assert.IsType<MainForm>(shell.Current);
            Assert.NotSame(main, rebuilt);
            Assert.True(main.IsDisposed);
            Assert.True(auth.Session.IsSignedIn);
            Assert.False(rebuilt.AskToStoreRecoveryKey);
            Assert.IsType<ReportsPage>(rebuilt.CurrentPage);
            Assert.Equal(bounds, rebuilt.Bounds);
            Assert.Equal("Rapporten - Systeem voor aanwezigheidsbeheer van studenten", rebuilt.Text);
            Assert.Equal("Nederlands", rebuilt.LanguageButton.Text);
            Assert.Equal("Afmelden", rebuilt.SignOutButton.AccessibleName ?? rebuilt.SignOutButton.Text);
            Assert.Equal(AppLanguage.Dutch, new PreferencesService(new JsonPreferencesRepository(_prefs)).GetLanguage(AppLanguage.English));

            // Signing out afterwards still returns to the sign-in window, now in Dutch.
            rebuilt.SignOut();
            var back = Assert.IsType<LoginForm>(shell.Current);
            Assert.Equal("Aanmelden", back.SignInButton.Text);
            back.Close();
        });
    }

    [Fact]
    public void The_language_is_not_changed_while_a_page_keeps_unsaved_work()
    {
        Sta.Run(() =>
        {
            var (auth, password) = Admin();
            var dialogs = new FakeDialogs { Answer = false };      // "stay on the page"
            using var shell = Shell(auth, dialogs);
            var login = (LoginForm)shell.Current!;
            login.UserName.Value = "head.admin";
            login.Password.Value = password;
            login.SignInButton.PerformClick();
            var main = (MainForm)shell.Current!;
            Application.DoEvents();

            main.Navigate(PageKey.Attendance);
            var page = main.Page<AttendancePage>();
            page.SetStatus(page.Sheet!.Entries.Take(1), AttendanceStatus.Absent);

            main.ChangeLanguage(AppLanguage.Turkish);

            Assert.Same(main, shell.Current);
            Assert.Null(main.RequestedLanguage);
            Assert.Equal(AppLanguage.English, L.Language);
            Assert.True(auth.Session.IsSignedIn);
            Assert.Equal(AppLanguage.English, new PreferencesService(new JsonPreferencesRepository(_prefs)).GetLanguage(AppLanguage.English));

            dialogs.Answer = true;
            main.Close();
        });
    }
}
