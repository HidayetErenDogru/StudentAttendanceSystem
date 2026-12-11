using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// Regression (audit D10): the GitHub Actions were referenced by movable tags, the release tag was
/// pasted into the code of its scripts, the SDK version was not stated, and nothing checked that a
/// release tag matches the version of the project.
/// </summary>
public class WorkflowTests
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

    private static string[] Lines(string workflow) =>
        File.ReadAllLines(Path.Combine(Root, ".github", "workflows", workflow));

    [Theory]
    [InlineData("ci.yml")]
    [InlineData("release.yml")]
    public void Every_action_is_pinned_to_a_full_commit_hash_with_its_version(string workflow)
    {
        var uses = Lines(workflow).Where(l => Regex.IsMatch(l, @"^\s*(- )?uses:")).ToList();
        Assert.NotEmpty(uses);
        Assert.All(uses, line => Assert.Matches(new Regex(@"uses: [\w.-]+/[\w.-]+@[0-9a-f]{40} # v\d+\.\d+\.\d+$"), line));
    }

    [Theory]
    [InlineData("ci.yml")]
    [InlineData("release.yml")]
    public void No_expression_is_pasted_into_the_code_of_a_script(string workflow)
    {
        // Values such as the tag reach scripts through environment variables; ${{ }} inside a run
        // block would become part of the script's code.
        string[] lines = Lines(workflow);
        var pasted = new List<string>();
        for (int i = 0; i < lines.Length; i++)
        {
            var run = Regex.Match(lines[i], @"^(\s*)(- )?run:(.*)$");
            if (!run.Success) continue;
            if (run.Groups[3].Value.Contains("${{")) pasted.Add($"{i + 1}: {lines[i].Trim()}");
            int indent = run.Groups[1].Length + run.Groups[2].Length;
            for (int j = i + 1; j < lines.Length && (lines[j].Trim().Length == 0 || lines[j].Length - lines[j].TrimStart().Length > indent); j++)
                if (lines[j].Contains("${{")) pasted.Add($"{j + 1}: {lines[j].Trim()}");
        }
        Assert.Empty(pasted);
    }

    [Fact]
    public void The_release_checks_the_tag_against_the_project_version_before_building()
    {
        string yaml = string.Join("\n", Lines("release.yml"));
        int check = yaml.IndexOf("run: ./.github/scripts/check-release-version.ps1 -Tag $env:TAG", StringComparison.Ordinal);
        int build = yaml.IndexOf("dotnet build", StringComparison.Ordinal);
        Assert.True(check >= 0 && check < build, "the version check runs before the build");
        Assert.Contains("TAG: ${{ github.ref_name }}", yaml);
    }

    [Fact]
    public void The_sdk_has_a_stated_minimum_that_matches_the_target_framework()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "global.json")));
        var sdk = json.RootElement.GetProperty("sdk");
        Assert.Equal("10.0.100", sdk.GetProperty("version").GetString());
        Assert.False(sdk.GetProperty("allowPrerelease").GetBoolean());
        Assert.Contains("<TargetFramework>net10.0-windows</TargetFramework>",
            File.ReadAllText(Path.Combine(Root, "src", "StudentAttendanceSystem", "StudentAttendanceSystem.csproj")));
    }

    [Theory]
    [InlineData("v1.0.0", 0)]
    [InlineData("v1.0.1", 1)]       // the project says 1.0.0
    [InlineData("1.0.0", 1)]        // no v
    [InlineData("v1.0.0'; exit 0; '", 1)]
    public async Task The_version_check_accepts_only_the_tag_of_the_project_version(string tag, int exitCode)
    {
        string version = Regex.Match(File.ReadAllText(Path.Combine(Root, "src", "StudentAttendanceSystem", "StudentAttendanceSystem.csproj")),
            "<Version>(.*)</Version>").Groups[1].Value;
        Assert.Equal("1.0.0", version);     // the cases above assume it

        // Windows PowerShell 5.1, as on every Windows computer; the workflow uses PowerShell 7.
        // The execution policy applies to this process only.
        var start = new ProcessStartInfo("powershell.exe")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Root,
        };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                                    "-File", Path.Combine(Root, ".github", "scripts", "check-release-version.ps1"), "-Tag", tag })
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        await process.StandardOutput.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);

        Assert.Equal("", (await stderr).Trim());
        Assert.Equal(exitCode, process.ExitCode);
    }
}
