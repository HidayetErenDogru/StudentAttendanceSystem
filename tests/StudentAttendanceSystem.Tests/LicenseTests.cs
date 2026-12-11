using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using StudentAttendanceSystem.Reports;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// The application is licensed under the MIT License. Every library it ships must have a license
/// that allows that and be named in THIRD-PARTY-NOTICES.txt, and both files go into the release package.
/// </summary>
public class LicenseTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "StudentAttendanceSystem.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string Text(params string[] path) => File.ReadAllText(Path.Combine([Root, .. path]));

    private static string OneLine(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private const string MitTerms = """
        Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
        associated documentation files (the "Software"), to deal in the Software without restriction,
        including without limitation the rights to use, copy, modify, merge, publish, distribute,
        sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
        furnished to do so, subject to the following conditions: The above copyright notice and this
        permission notice shall be included in all copies or substantial portions of the Software.
        THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
        NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
        NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES
        OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
        CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
        """;

    [Fact]
    public void The_project_is_under_the_unchanged_MIT_license_with_its_copyright_line()
    {
        string[] lines = Text("LICENSE").Replace("\r\n", "\n").Split('\n');
        Assert.Equal("MIT License", lines[0]);
        Assert.Equal("", lines[1]);
        Assert.Matches(@"^Copyright \(c\) 2026 \S.*\S$", lines[2]);
        Assert.Equal(OneLine(MitTerms), OneLine(string.Join("\n", lines.Skip(3))));
    }

    /// <summary>Licenses that let the application be distributed under the MIT License.</summary>
    private static readonly HashSet<string> CompatibleLicenses = ["MIT", "Apache-2.0"];

    /// <summary>The NuGet packages of the application (not of the tests), from its restore result.</summary>
    private static List<(string Id, string Version, string? License)> ShippedPackages()
    {
        using var assets = JsonDocument.Parse(Text("src", "StudentAttendanceSystem", "obj", "project.assets.json"));
        string packages = assets.RootElement.GetProperty("packageFolders").EnumerateObject().First().Name;
        var list = new List<(string, string, string?)>();
        foreach (var library in assets.RootElement.GetProperty("libraries").EnumerateObject())
        {
            if (library.Value.GetProperty("type").GetString() != "package") continue;
            string[] idVersion = library.Name.Split('/');
            string folder = Path.Combine(packages, library.Value.GetProperty("path").GetString()!);
            string nuspec = Directory.GetFiles(folder, "*.nuspec").Single();
            var license = XDocument.Load(nuspec).Descendants().FirstOrDefault(e => e.Name.LocalName == "license");
            list.Add((idVersion[0], idVersion[1], license?.Attribute("type")?.Value == "expression" ? license.Value : null));
        }
        return list;
    }

    [Fact]
    public void Every_shipped_library_has_a_license_compatible_with_MIT_and_is_named_in_the_notices()
    {
        var packages = ShippedPackages();
        Assert.Contains(packages, p => p.Id == "PDFsharp" && p.Version == "6.2.4");      // 6.5 and later are AGPL
        string notices = Text("THIRD-PARTY-NOTICES.txt");

        var problems = new List<string>();
        foreach (var (id, version, license) in packages)
        {
            if (license == null || !CompatibleLicenses.Contains(license))
                problems.Add($"{id} {version}: license '{license ?? "not an SPDX expression"}' must be checked by hand");
            if (!Regex.IsMatch(notices, $@"^{Regex.Escape(id)}(\s|\(|$)", RegexOptions.Multiline))
                problems.Add($"{id}: missing from THIRD-PARTY-NOTICES.txt");
            if (!notices.Contains(" " + version + " ", StringComparison.Ordinal))
                problems.Add($"{id}: version {version} missing from THIRD-PARTY-NOTICES.txt");
        }
        Assert.Empty(problems);
        Assert.Contains("Apache License 2.0", notices);      // the text that Apache-2.0 asks to pass on
        Assert.Contains("MIT License", notices);
    }

    [Fact]
    public void The_Segoe_WP_fonts_of_PDFsharp_are_not_shipped_or_needed()
    {
        // The application's own dependency file, from the build of the same configuration as the tests.
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string deps = Path.Combine(Root, "src", "StudentAttendanceSystem", "bin", configuration, "net10.0-windows", "StudentAttendanceSystem.deps.json");
        Assert.True(File.Exists(deps), deps);
        Assert.DoesNotContain("PdfSharp.WPFonts", File.ReadAllText(deps));

        var table = new ReportTable(ReportKind.CourseSummary, "Course summary", ["Period: 2026-03-02 to 2026-03-06"], new DateTime(2026, 3, 6, 12, 0, 0),
            [new ReportColumn("Course", ReportColumnKind.Text), new ReportColumn("Students", ReportColumnKind.Number)],
            [new object?[] { "Mathematics", 12 }]);
        using var pdf = new MemoryStream();
        new PdfReportWriter().Write(table, pdf);

        Assert.True(pdf.Length > 0);
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == "PdfSharp.WPFonts");
    }

    [Fact]
    public void The_release_package_and_the_readme_carry_the_license()
    {
        string copy = File.ReadAllLines(Path.Combine(Root, ".github", "workflows", "release.yml"))
            .Single(l => l.TrimStart().StartsWith("Copy-Item ", StringComparison.Ordinal));
        Assert.Contains("LICENSE", copy);
        Assert.Contains("THIRD-PARTY-NOTICES.txt", copy);
        Assert.Contains("publish/StudentAttendanceSystem/", copy);

        string readme = Text("README.md");
        string section = readme[readme.IndexOf("\n## License", StringComparison.Ordinal)..];
        Assert.Contains("[MIT License](LICENSE)", section);
        Assert.DoesNotContain("No license has been chosen", readme);
    }
}
