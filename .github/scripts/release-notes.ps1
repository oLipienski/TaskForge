# Writes the release notes for one version: its section of CHANGELOG.md, then what the two downloads are.
# Exits with 2 when the changelog has no section for the version.
param([Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$OutFile, [switch]$AllowMissing)

$section = New-Object System.Collections.Generic.List[string]
$inside = $false
foreach ($line in Get-Content (Join-Path $PSScriptRoot '..\..\CHANGELOG.md') -Encoding utf8) {
    if ($line -match '^## ') {
        if ($inside) { break }
        $inside = $line -match ('^## \[?' + [regex]::Escape($Version) + '\]?(\s|$)')
        continue
    }
    if ($inside) { $section.Add($line) }
}
$changes = ($section -join "`n").Trim()
if (-not $changes) {
    if (-not $AllowMissing) { Write-Host "CHANGELOG.md has no section for $Version"; exit 2 }
    $changes = "No changelog entry for this version."
}

$notes = @"
## What's changed

$changes

## Downloads

**DevOpsTaskForge-$Version.exe**: runs on any 64-bit Windows 10/11 PC, nothing else to install.

**DevOpsTaskForge-$Version-needs-dotnet11.exe**: much smaller, needs the .NET 11 Desktop Runtime.

The app is not code-signed, so Windows SmartScreen may ask for confirmation on first run.
"@
Set-Content -Path $OutFile -Value $notes -Encoding utf8
