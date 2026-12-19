<#
.SYNOPSIS
    One-time setup of a development machine (docs/README.md, "New PC setup"). Safe to run again.
.DESCRIPTION
    1. Points git at the versioned hooks (docs-sync pre-push hook).
    2. Restores the local .NET tools (ReportGenerator, dotnet-ef).
    3. Creates properties/docker/.env with random development passwords (kept if it exists).
    4. Stores the API's connection strings in user-secrets, so `dotnet run` on the host reaches the Compose database:
       the application role for the API and the schema owner for migrations (D-030). Also stores the Keycloak
       authority for this PC's KEYCLOAK_PORT, so tokens from the Compose Keycloak are accepted.
#>
param(
    [switch]$SkipUserSecrets
)
. (Join-Path $PSScriptRoot 'common.ps1')

Write-Host '1/4 git hooks'
Invoke-Native git @('-C', $RepoRoot, 'config', 'core.hooksPath', 'properties/git-hooks')

Write-Host '2/4 .NET local tools'
Push-Location $RepoRoot
try { Invoke-Native dotnet @('tool', 'restore') } finally { Pop-Location }

Write-Host '3/4 Docker Compose environment file'
Initialize-DevEnvFile
$reserved = Get-ReservedHostPorts
if ($reserved.Count -gt 0) {
    Write-Warning (Get-ReservedPortAdvice $reserved)
}

if ($SkipUserSecrets) {
    Write-Host '4/4 user-secrets skipped'
}
else {
    Write-Host '4/4 API user-secrets'
    $envValues = Read-DevEnvFile
    $apiProject = Join-Path $RepoRoot 'src/ObservabilityPlatform.Api'
    $template = 'Host=localhost;Port={0};Database=observability;Username={1};Password={2}'
    $application = $template -f $envValues['POSTGRES_PORT'], 'observability_app', $envValues['PLATFORM_APP_DB_PASSWORD']
    $owner = $template -f $envValues['POSTGRES_PORT'], 'observability', $envValues['PLATFORM_DB_PASSWORD']
    Invoke-Native dotnet @('user-secrets', 'set', 'ConnectionStrings:Platform', $application, '--project', $apiProject) -Secrets @($envValues['PLATFORM_APP_DB_PASSWORD'])
    Invoke-Native dotnet @('user-secrets', 'set', 'ConnectionStrings:PlatformMigrations', $owner, '--project', $apiProject) -Secrets @($envValues['PLATFORM_DB_PASSWORD'])
    $authority = 'http://localhost:{0}/realms/observability' -f $envValues['KEYCLOAK_PORT']
    Invoke-Native dotnet @('user-secrets', 'set', 'Authentication:Authority', $authority, '--project', $apiProject)
}

& docker info --format '{{.ServerVersion}}' *> $null
if ($LASTEXITCODE -ne 0) {
    Write-Warning 'Docker is not running: integration, functional and E2E tests and the Compose stack need it (IS-001).'
}

Write-Host "`nDone. Next:" -ForegroundColor Green
Write-Host '  docker compose -f properties/docker/compose.yaml up -d --build --wait'
Write-Host '  powershell -File properties/scripts/test.ps1 -Tier all'
