<#
.SYNOPSIS
    Fails when a release tag does not match the version of the application project.

.DESCRIPTION
    The release workflow publishes with -p:Version taken from the tag. This check makes sure the
    tag has the form vMAJOR.MINOR.PATCH and that it matches <Version> in the project file, so a
    release never carries a version the source does not have.

    Works in Windows PowerShell 5.1 and PowerShell 7. Exit code 0: they match; 1: they do not.

.PARAMETER Tag
    The pushed tag, for example v1.0.0.

.PARAMETER Project
    The project file whose <Version> must match.
#>
param(
    [Parameter(Mandatory = $true)][string]$Tag,
    [string]$Project = 'src/StudentAttendanceSystem/StudentAttendanceSystem.csproj'
)

$ErrorActionPreference = 'Stop'

if ($Tag -notmatch '^v(\d+\.\d+\.\d+)$') {
    Write-Host "The tag '$Tag' is not of the form vMAJOR.MINOR.PATCH (for example v1.0.0)."
    exit 1
}
$version = $Matches[1]

[xml]$xml = Get-Content -Raw -LiteralPath $Project
$projectVersions = @($xml.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })
if ($projectVersions.Count -ne 1) {
    Write-Host "Expected one <Version> in $Project, found $($projectVersions.Count)."
    exit 1
}

if ($projectVersions[0] -ne $version) {
    Write-Host "The tag '$Tag' does not match <Version>$($projectVersions[0])</Version> in $Project."
    exit 1
}

Write-Host "Tag $Tag matches the project version $version."
exit 0
