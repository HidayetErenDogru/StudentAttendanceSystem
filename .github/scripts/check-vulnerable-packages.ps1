<#
.SYNOPSIS
    Fails when a NuGet package of the solution, used directly or through another package, has a
    known vulnerability.

.DESCRIPTION
    Runs `dotnet list package --vulnerable --include-transitive --format json` on the restored
    solution and lists each vulnerable package with its severity and advisory. Problems that the
    command reports (for example a vulnerability source that could not be reached) fail the check
    too, so that "no vulnerabilities" is never the result of a check that did not run.

    Works in Windows PowerShell 5.1 and PowerShell 7. Exit code 0: nothing found; 1: vulnerable
    packages or problems.

.PARAMETER Solution
    The solution to check. Restore it first.

.PARAMETER ReportPath
    Reads a saved JSON report instead of running dotnet (used to test this script).

.EXAMPLE
    dotnet restore StudentAttendanceSystem.sln
    powershell -NoProfile -File .github/scripts/check-vulnerable-packages.ps1
#>
param(
    [string]$Solution = 'StudentAttendanceSystem.sln',
    [string]$ReportPath
)

$ErrorActionPreference = 'Stop'

if ($ReportPath) {
    $text = Get-Content -Raw -LiteralPath $ReportPath
}
else {
    $text = (& dotnet list $Solution package --vulnerable --include-transitive --format json) -join "`n"
    if ($LASTEXITCODE -ne 0) {
        Write-Host $text
        Write-Host "dotnet list package failed with exit code $LASTEXITCODE."
        exit 1
    }
}

$report = $text | ConvertFrom-Json

# Projects without vulnerable packages have no 'frameworks'; @($null) is skipped by the checks below.
$found = @()
foreach ($project in @($report.projects)) {
    if (-not $project) { continue }
    foreach ($framework in @($project.frameworks)) {
        if (-not $framework) { continue }
        foreach ($package in (@($framework.topLevelPackages) + @($framework.transitivePackages))) {
            if (-not $package) { continue }
            foreach ($vulnerability in @($package.vulnerabilities)) {
                if (-not $vulnerability) { continue }
                $found += [pscustomobject]@{
                    Package  = $package.id
                    Version  = $package.resolvedVersion
                    Severity = $vulnerability.severity
                    Advisory = $vulnerability.advisoryurl
                    Project  = [IO.Path]::GetFileNameWithoutExtension($project.path)
                }
            }
        }
    }
}

$problems = @(@($report.problems) | Where-Object { $_ })
foreach ($problem in $problems) {
    Write-Host "$($problem.level): $($problem.text)"
}

$summary = $env:GITHUB_STEP_SUMMARY
if ($found.Count -gt 0) {
    $rows = $found | Sort-Object Package, Version, Advisory, Project -Unique
    Write-Host "Vulnerable packages:"
    $rows | Format-Table -AutoSize | Out-String -Width 240 | Write-Host
    if ($summary) {
        $lines = @('### Vulnerable packages', '', '| Package | Version | Severity | Advisory | Project |', '|---|---|---|---|---|')
        $lines += $rows | ForEach-Object { "| $($_.Package) | $($_.Version) | $($_.Severity) | $($_.Advisory) | $($_.Project) |" }
        $lines | Out-File -Append -Encoding utf8 -FilePath $summary
    }
    exit 1
}

if ($problems.Count -gt 0) {
    Write-Host "The vulnerability check reported problems, so its result can not be trusted."
    exit 1
}

Write-Host "No known vulnerabilities in the packages of $(@($report.projects).Count) project(s)."
exit 0
