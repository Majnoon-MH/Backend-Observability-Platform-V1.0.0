<#
.SYNOPSIS
    Runs the unit, integration and functional tiers with coverage, merges the results and enforces the gates.
.DESCRIPTION
    coverlet.MTP instruments the src/ assemblies (EF migrations and generated code excluded), ReportGenerator
    merges the three Cobertura files into artifacts/coverage/report (HTML, Summary.json, SummaryGithub.md), and the
    gate compares the merged numbers with properties/testing/coverage-thresholds.json (docs/TESTING.md section 3).
    Exits non-zero when a test fails or a gate is missed. Needs Docker running.
.EXAMPLE
    powershell -File properties/scripts/coverage.ps1
    powershell -File properties/scripts/coverage.ps1 -GateOnly -ThresholdsFile path/to/stricter.json
#>
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [string]$ThresholdsFile,
    [switch]$NoBuild,
    # Skip the test runs and only re-evaluate the existing merged report.
    [switch]$GateOnly
)
. (Join-Path $PSScriptRoot 'common.ps1')

if (-not $ThresholdsFile) { $ThresholdsFile = Join-Path $RepoRoot 'properties/testing/coverage-thresholds.json' }
$coverageRoot = Join-Path $RepoRoot 'artifacts/coverage'
$reportDir = Join-Path $coverageRoot 'report'
$summaryFile = Join-Path $reportDir 'Summary.json'

$coverletOptions = @(
    '--coverlet',
    '--coverlet-output-format', 'cobertura',
    '--coverlet-include', '[ObservabilityPlatform.Domain]*',
    '--coverlet-include', '[ObservabilityPlatform.Contracts]*',
    '--coverlet-include', '[ObservabilityPlatform.Application]*',
    '--coverlet-include', '[ObservabilityPlatform.Infrastructure]*',
    '--coverlet-include', '[ObservabilityPlatform.Api]*',
    # Generated code only (docs/TESTING.md section 3): EF migrations and source-generator output.
    '--coverlet-exclude-by-file', '**/Migrations/*.cs',
    '--coverlet-exclude-by-file', '**/*.g.cs',
    '--coverlet-exclude-assemblies-without-sources', 'MissingAll'
)

function Get-Percent {
    param([double]$Covered, [double]$Total)
    if ($Total -le 0) { return $null }
    return [Math]::Round(100.0 * $Covered / $Total, 2)
}

function Get-Total {
    # Sums one numeric property; an empty set gives 0 (Measure-Object returns nothing for empty input in 5.1).
    param([object[]]$Items, [string]$Property)
    $total = 0.0
    foreach ($item in $Items) {
        $value = $item.$Property
        if ($null -ne $value) { $total += [double]$value }
    }
    return $total
}

function Test-Gate {
    # Returns $true when the measured percentage meets the minimum (no coverable items counts as met).
    param($Measured, [double]$Minimum)
    return ($null -eq $Measured) -or ($Measured -ge $Minimum)
}

function Format-Percent {
    param($Value)
    if ($null -eq $Value) { return 'n/a' }
    # Invariant culture: the same output on every PC and in CI (the -f operator would use the local decimal separator).
    return ([double]$Value).ToString('F2', [System.Globalization.CultureInfo]::InvariantCulture) + '%'
}

if (-not $GateOnly) {
    Assert-DockerRunning
    if (-not $NoBuild) {
        Invoke-Native dotnet @('build', $Solution, '--configuration', $Configuration, '-nologo')
    }
    if (Test-Path $coverageRoot) { Remove-Item $coverageRoot -Recurse -Force }

    foreach ($tier in @('unit', 'integration', 'functional')) {
        Write-Host "`n=== $tier tests (with coverage) ===" -ForegroundColor Cyan
        $arguments = @('test', '--project', (Join-Path $RepoRoot $TestProjects[$tier]), '--configuration', $Configuration,
            '--no-build', '--results-directory', (Join-Path $coverageRoot "raw/$tier")) + $coverletOptions
        Invoke-Native dotnet $arguments
    }

    Push-Location $RepoRoot
    try {
        Invoke-Native dotnet @('tool', 'restore')
        Invoke-Native dotnet @('tool', 'run', 'reportgenerator',
            "-reports:$coverageRoot/raw/**/*.cobertura*.xml",
            "-targetdir:$reportDir",
            '-reporttypes:Html;JsonSummary;Cobertura;MarkdownSummaryGithub;TextSummary',
            '-verbosity:Warning')
    }
    finally {
        Pop-Location
    }
}

if (-not (Test-Path $summaryFile)) { throw "No merged report at $summaryFile. Run without -GateOnly first." }
$summary = Get-Content $summaryFile -Raw | ConvertFrom-Json
$thresholds = Get-Content $ThresholdsFile -Raw | ConvertFrom-Json
$classes = @($summary.coverage.assemblies | ForEach-Object { $_.classesinassembly })

$results = New-Object System.Collections.Generic.List[object]
$overallLine = Get-Percent $summary.summary.coveredlines $summary.summary.coverablelines
$overallBranch = Get-Percent $summary.summary.coveredbranches $summary.summary.totalbranches
$results.Add([pscustomobject]@{
        Scope  = 'Whole product (all src/ assemblies)'
        Line   = $overallLine; LineMin = [double]$thresholds.overall.line
        Branch = $overallBranch; BranchMin = [double]$thresholds.overall.branch
    })

foreach ($module in $thresholds.critical.modules) {
    $matched = @($classes | Where-Object {
            $name = $_.name
            @($module.classes | Where-Object { $name -like $_ }).Count -gt 0
        })
    $coveredLines = Get-Total $matched 'coveredlines'
    $coverableLines = Get-Total $matched 'coverablelines'
    $coveredBranches = Get-Total $matched 'coveredbranches'
    $totalBranches = Get-Total $matched 'totalbranches'
    $results.Add([pscustomobject]@{
            Scope  = "Critical: $($module.name)"
            Line   = (Get-Percent $coveredLines $coverableLines); LineMin = [double]$thresholds.critical.line
            Branch = (Get-Percent $coveredBranches $totalBranches); BranchMin = [double]$thresholds.critical.branch
        })
}

$failures = 0
Write-Host "`nCoverage gates (merged unit + integration + functional):" -ForegroundColor Cyan
foreach ($result in $results) {
    $lineOk = Test-Gate $result.Line $result.LineMin
    $branchOk = Test-Gate $result.Branch $result.BranchMin
    if (-not ($lineOk -and $branchOk)) { $failures++ }
    $status = if ($lineOk -and $branchOk) { 'PASS' } else { 'FAIL' }
    $color = if ($status -eq 'PASS') { 'Green' } else { 'Red' }
    Write-Host ("  [{0}] {1}: line {2} (min {3}%), branch {4} (min {5}%)" -f $status, $result.Scope,
        (Format-Percent $result.Line), $result.LineMin, (Format-Percent $result.Branch), $result.BranchMin) -ForegroundColor $color
}
Write-Host "Report: $(Join-Path $reportDir 'index.html')"

if ($failures -gt 0) {
    Write-Host "$failures coverage gate(s) missed." -ForegroundColor Red
    exit 1
}
Write-Host 'All coverage gates met.' -ForegroundColor Green
