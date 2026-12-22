<#
.SYNOPSIS
    Mutation testing with Stryker.NET (docs/TESTING.md section 3.2): changes the code in small ways and checks that a
    unit test notices. Fails below a score of 80%.
.DESCRIPTION
    Covers the Domain and Application projects, which hold the rules, with the unit tests. No Docker needed. Each
    project takes about 5 to 8 minutes on the main dev PC. Reports: artifacts/mutation/<project>/reports.
    Stryker rewrites build output while it runs, so don't build or test in the same working copy meanwhile.
.EXAMPLE
    powershell -File properties/scripts/mutation.ps1
    powershell -File properties/scripts/mutation.ps1 -Project Domain -Mutate 'Incidents/**/*.cs'
#>
param(
    [ValidateSet('Domain', 'Application', 'all')][string]$Project = 'all',
    [string[]]$Mutate = @(),
    [ValidateRange(1, 64)][int]$Concurrency = 2,
    [ValidateRange(0, 100)][int]$BreakAt = 80
)
. (Join-Path $PSScriptRoot 'common.ps1')

if ($Project -eq 'all') { $projects = @('Domain', 'Application') } else { $projects = @($Project) }

$failed = @()
Push-Location (Join-Path $RepoRoot $TestProjects['unit'])
try {
    Invoke-Native dotnet @('tool', 'restore')
    foreach ($name in $projects) {
        Write-Host "`n=== Mutation testing: $name ===" -ForegroundColor Cyan
        $arguments = @('tool', 'run', 'dotnet-stryker', '--',
            '--project', "ObservabilityPlatform.$name.csproj",
            '--test-runner', 'mtp',
            '--concurrency', "$Concurrency",
            '--threshold-high', '90', '--threshold-low', "$BreakAt", '--break-at', "$BreakAt",
            '--reporter', 'json', '--reporter', 'html',
            '--skip-version-check',
            '--output', (Join-Path $RepoRoot "artifacts/mutation/$name"))
        foreach ($pattern in $Mutate) { $arguments += @('--mutate', $pattern) }
        & dotnet @arguments
        if ($LASTEXITCODE -ne 0) { $failed += $name }
    }
}
finally {
    Pop-Location
}

if ($failed.Count -gt 0) {
    throw "Mutation score below $BreakAt%, or Stryker failed: $($failed -join ', ')"
}
Write-Host "`nMutation score at least $BreakAt%: $($projects -join ', ')" -ForegroundColor Green
