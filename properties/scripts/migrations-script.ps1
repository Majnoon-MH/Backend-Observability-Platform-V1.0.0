<#
.SYNOPSIS
    Writes the idempotent SQL script of every EF Core migration (D-023), the way production applies the schema.
.DESCRIPTION
    Production does not migrate on startup: an operator applies this script as the schema owner, after creating the
    roles (docs/OPERATIONS.md). Each migration in it runs only if it isn't applied yet, so the same script can run
    against an empty database or any older version. It needs no database connection to generate.
    Default output: artifacts/migrations/observability-schema.sql (git-ignored).
.EXAMPLE
    powershell -File properties/scripts/migrations-script.ps1
    psql "host=... dbname=observability user=observability" -v ON_ERROR_STOP=1 -f artifacts/migrations/observability-schema.sql
#>
param(
    [string]$Output
)
. (Join-Path $PSScriptRoot 'common.ps1')

if (-not $Output) {
    $Output = Join-Path $RepoRoot 'artifacts/migrations/observability-schema.sql'
}
$directory = Split-Path -Parent $Output
if (-not (Test-Path $directory)) {
    New-Item -ItemType Directory -Force $directory | Out-Null
}

$project = Join-Path $RepoRoot 'src/ObservabilityPlatform.Infrastructure'
Push-Location $RepoRoot
try {
    Invoke-Native dotnet @('tool', 'run', 'dotnet-ef', 'migrations', 'script', '--idempotent',
        '--project', $project, '--startup-project', $project, '--output', $Output)
}
finally {
    Pop-Location
}

Write-Host "Idempotent migration script: $Output" -ForegroundColor Green
