<#
.SYNOPSIS
    Runs one test tier, or all of them (docs/TESTING.md section 5).
.DESCRIPTION
    integration, functional and e2e need Docker running. smoke needs SMOKE_BASE_URL (or use smoke.ps1);
    without it the smoke tests report as skipped.
.EXAMPLE
    powershell -File properties/scripts/test.ps1 -Tier unit
    powershell -File properties/scripts/test.ps1 -Tier all -Configuration Release
#>
param(
    [Parameter(Mandatory = $true)][ValidateSet('unit', 'integration', 'functional', 'e2e', 'smoke', 'all')][string]$Tier,
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [switch]$NoBuild
)
. (Join-Path $PSScriptRoot 'common.ps1')

if ($Tier -eq 'all') { $tiers = @($TestProjects.Keys) } else { $tiers = @($Tier) }

if (@($tiers | Where-Object { $DockerTiers -contains $_ }).Count -gt 0) {
    Assert-DockerRunning
}

if (-not $NoBuild) {
    Invoke-Native dotnet @('build', $Solution, '--configuration', $Configuration, '-nologo')
}

$failed = @()
foreach ($name in $tiers) {
    Write-Host "`n=== $name tests ===" -ForegroundColor Cyan
    $arguments = @('test', '--project', (Join-Path $RepoRoot $TestProjects[$name]), '--configuration', $Configuration, '--no-build')
    if ($name -eq 'smoke' -and [string]::IsNullOrWhiteSpace($env:SMOKE_BASE_URL)) {
        # No target: every smoke test reports as skipped, which the test platform may signal as exit code 8.
        $arguments += @('--ignore-exit-code', '8')
    }
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) { $failed += $name }
}

if ($failed.Count -gt 0) {
    throw "Failed tiers: $($failed -join ', ')"
}
Write-Host "`nAll requested tiers passed: $($tiers -join ', ')" -ForegroundColor Green
