<#
.SYNOPSIS
    Smoke-tests a running environment (docs/TESTING.md section 2.1).
.DESCRIPTION
    With -Up, first starts the local Docker Compose stack (creating properties/docker/.env if needed).
    Waits until /health/ready answers 200, then runs the smoke tests against -BaseUrl.
.EXAMPLE
    powershell -File properties/scripts/smoke.ps1 -Up
    powershell -File properties/scripts/smoke.ps1 -BaseUrl https://observability.example.com
#>
param(
    [string]$BaseUrl = 'http://localhost:8080',
    [switch]$Up,
    [int]$ReadyTimeoutSeconds = 240,
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug'
)
. (Join-Path $PSScriptRoot 'common.ps1')

if ($Up) {
    Assert-DockerRunning
    Initialize-DevEnvFile
    $reserved = Get-ReservedHostPorts
    if ($reserved.Count -gt 0) {
        throw (Get-ReservedPortAdvice $reserved)
    }
    Invoke-Native docker @('compose', '-f', $ComposeFile, 'up', '-d', '--build', '--wait')
}

$readyUrl = $BaseUrl.TrimEnd('/') + '/health/ready'
$deadline = (Get-Date).AddSeconds($ReadyTimeoutSeconds)
$ready = $false
Write-Host "Waiting for $readyUrl ..."
while ((Get-Date) -lt $deadline) {
    try {
        $response = Invoke-WebRequest -Uri $readyUrl -UseBasicParsing -TimeoutSec 5
        if ($response.StatusCode -eq 200) {
            $ready = $true
            break
        }
    }
    catch {
        Write-Verbose "Not ready yet: $($_.Exception.Message)"
    }
    Start-Sleep -Seconds 3
}
if (-not $ready) {
    throw "$readyUrl did not return 200 within $ReadyTimeoutSeconds seconds."
}

$env:SMOKE_BASE_URL = $BaseUrl
Invoke-Native dotnet @('test', '--project', (Join-Path $RepoRoot $TestProjects['smoke']), '--configuration', $Configuration)
