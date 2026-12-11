using System.Diagnostics;
using System.Text.RegularExpressions;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// Regression (audit O6): the workflows built and released without looking at known
/// vulnerabilities of the NuGet packages, and nothing proposed updates. Both workflows now check
/// the packages before building, and Dependabot proposes updates, never the AGPL PDFsharp 6.5+.
/// </summary>
public class DependencySecurityTests : IDisposable
{
    private static readonly string Root = FindRoot();
    private static readonly string Script = Path.Combine(Root, ".github", "scripts", "check-vulnerable-packages.ps1");
    private readonly string _folder = Path.Combine(TestDatabase.TempFolder, $"reports-{Guid.NewGuid():N}");

    public DependencySecurityTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "StudentAttendanceSystem.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string Read(params string[] path) => File.ReadAllText(Path.Combine([Root, .. path])).Replace("\r\n", "\n");

    [Theory]
    [InlineData("ci.yml")]
    [InlineData("release.yml")]
    public void Each_workflow_checks_the_packages_after_restoring_and_before_building(string workflow)
    {
        string yaml = Read(".github", "workflows", workflow);

        int restore = yaml.IndexOf("run: dotnet restore StudentAttendanceSystem.sln", StringComparison.Ordinal);
        int check = yaml.IndexOf("run: ./.github/scripts/check-vulnerable-packages.ps1", StringComparison.Ordinal);
        int build = yaml.IndexOf("dotnet build StudentAttendanceSystem.sln", StringComparison.Ordinal);

        Assert.True(restore >= 0, "restore step");
        Assert.True(check > restore, "the check runs after the restore");
        Assert.True(build > check, "the build runs after the check");
        Assert.Contains("--no-restore", yaml[build..yaml.IndexOf('\n', build)]);
        Assert.True(File.Exists(Script));
    }

    [Fact]
    public void Dependabot_never_proposes_the_agpl_versions_of_pdfsharp_and_the_project_stays_pinned()
    {
        string config = Read(".github", "dependabot.yml");
        Assert.Matches(new Regex(@"package-ecosystem: nuget\n"), config);
        Assert.Matches(new Regex(@"package-ecosystem: github-actions\n"), config);
        Assert.Matches(new Regex(@"- dependency-name: PDFsharp-MigraDoc\n\s+versions: \["">= 6\.5\.0""\]"), config);

        string project = Read("src", "StudentAttendanceSystem", "StudentAttendanceSystem.csproj");
        Assert.Contains(@"<PackageReference Include=""PDFsharp-MigraDoc"" Version=""[6.2.4]"" />", project);
    }

    private const string CleanReport = """
        { "version": 1, "parameters": "--vulnerable --include-transitive",
          "projects": [ { "path": "C:/x/src/App/App.csproj" }, { "path": "C:/x/tests/App.Tests/App.Tests.csproj" } ] }
        """;

    private const string VulnerableReport = """
        { "version": 1, "parameters": "--vulnerable --include-transitive",
          "projects": [
            { "path": "C:/x/src/App/App.csproj",
              "frameworks": [ { "framework": "net10.0-windows7.0",
                "transitivePackages": [ { "id": "Example.Package", "resolvedVersion": "1.0.0",
                  "vulnerabilities": [ { "severity": "Low", "advisoryurl": "https://github.com/advisories/GHSA-0000-0000-0000" } ] } ] } ] },
            { "path": "C:/x/tests/App.Tests/App.Tests.csproj" } ] }
        """;

    private const string ProblemReport = """
        { "version": 1, "parameters": "--vulnerable --include-transitive",
          "projects": [ { "path": "C:/x/src/App/App.csproj" } ],
          "problems": [ { "level": "error", "text": "Unable to load the vulnerability data." } ] }
        """;

    [Theory]
    [InlineData(CleanReport, 0, "No known vulnerabilities in the packages of 2 project(s).")]
    [InlineData(VulnerableReport, 1, "Example.Package")]       // a transitive package, low severity
    [InlineData(ProblemReport, 1, "result can not be trusted")]
    public async Task The_check_fails_on_any_vulnerable_package_and_on_a_check_that_did_not_run(string report, int exitCode, string output)
    {
        string path = Path.Combine(_folder, "report.json");
        File.WriteAllText(path, report);

        // Windows PowerShell 5.1, as on every Windows computer; the workflows use PowerShell 7.
        // The execution policy applies to this process only.
        var start = new ProcessStartInfo("powershell.exe")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", Script, "-ReportPath", path })
            start.ArgumentList.Add(arg);
        start.Environment.Remove("GITHUB_STEP_SUMMARY");

        using var process = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        string stdout = await process.StandardOutput.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);

        Assert.Equal("", (await stderr).Trim());
        Assert.Contains(output, stdout);
        Assert.Equal(exitCode, process.ExitCode);
    }
}
