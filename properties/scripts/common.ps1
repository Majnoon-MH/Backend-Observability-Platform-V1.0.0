# Shared helpers, dot-sourced by the other scripts. Must stay compatible with Windows PowerShell 5.1 and pwsh 7.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$Solution = Join-Path $RepoRoot 'ObservabilityPlatform.slnx'
$DockerDir = Join-Path $RepoRoot 'properties/docker'
$ComposeFile = Join-Path $DockerDir 'compose.yaml'
$DevEnvFile = Join-Path $DockerDir '.env'

# Test tier -> test project (docs/TESTING.md section 2).
$TestProjects = [ordered]@{
    unit        = 'tests/ObservabilityPlatform.UnitTests'
    integration = 'tests/ObservabilityPlatform.IntegrationTests'
    functional  = 'tests/ObservabilityPlatform.FunctionalTests'
    e2e         = 'tests/ObservabilityPlatform.E2ETests'
    smoke       = 'tests/ObservabilityPlatform.SmokeTests'
}

# Tiers that start containers with Testcontainers.
$DockerTiers = @('integration', 'functional', 'e2e')

function Invoke-Native {
    # Runs a native command and throws when it fails (native exit codes don't stop a script on their own).
    # Values in -Secrets are masked in the echoed command line and in the error message.
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [string[]]$Arguments = @(),
        [string[]]$Secrets = @()
    )
    $display = "$FilePath $($Arguments -join ' ')"
    foreach ($secret in $Secrets) {
        if (-not [string]::IsNullOrEmpty($secret)) { $display = $display.Replace($secret, '***') }
    }
    Write-Host ">> $display" -ForegroundColor DarkGray
    & $FilePath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "'$display' failed with exit code $LASTEXITCODE."
    }
}

function Assert-DockerRunning {
    & docker info --format '{{.ServerVersion}}' *> $null
    if ($LASTEXITCODE -ne 0) {
        throw 'Docker is not running. Start Docker Desktop and retry (see docs/infra-issues.md, IS-001).'
    }
}

function New-RandomSecret {
    # Alphanumeric, from a cryptographic generator, without modulo bias.
    param([int]$Length = 24)
    $alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789'
    $generator = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $builder = New-Object System.Text.StringBuilder
        $buffer = New-Object byte[] 64
        while ($builder.Length -lt $Length) {
            $generator.GetBytes($buffer)
            foreach ($value in $buffer) {
                if ($value -lt 248 -and $builder.Length -lt $Length) {
                    [void]$builder.Append($alphabet[$value % 62])
                }
            }
        }
        return $builder.ToString()
    }
    finally {
        $generator.Dispose()
    }
}

function Initialize-DevEnvFile {
    # Creates properties/docker/.env from .env.example once, with a random value for every "change-me".
    if (Test-Path $DevEnvFile) {
        Write-Host "Keeping existing $DevEnvFile"
        return
    }
    $lines = Get-Content (Join-Path $DockerDir '.env.example')
    $output = foreach ($line in $lines) {
        if ($line -match '^\s*[A-Z_]+=change-me\s*$') { $line -replace 'change-me', (New-RandomSecret) } else { $line }
    }
    # LF line endings on every OS, like the rest of the repository; UTF-8 without BOM.
    $content = (([string[]]$output) -join "`n") + "`n"
    [System.IO.File]::WriteAllText($DevEnvFile, $content, (New-Object System.Text.UTF8Encoding $false))
    Write-Host "Created $DevEnvFile with random development passwords."
}

function Read-DevEnvFile {
    $values = @{}
    foreach ($line in (Get-Content $DevEnvFile)) {
        if ($line -match '^\s*([A-Z_]+)=(.*)$') { $values[$Matches[1]] = $Matches[2].Trim() }
    }
    return $values
}

function Get-ReservedHostPorts {
    # Returns the Compose host ports from .env that the operating system refuses to bind. Windows (WinNAT/Hyper-V)
    # reserves blocks of ports inside its dynamic port range; binding one fails with "access forbidden" (IS-007).
    # A port that is merely in use is not reported: the Compose stack itself may already hold it.
    $values = Read-DevEnvFile
    $reserved = @()
    foreach ($name in @('API_PORT', 'KEYCLOAK_PORT', 'POSTGRES_PORT')) {
        if (-not $values.ContainsKey($name)) { continue }
        $port = [int]$values[$name]
        $listener = New-Object System.Net.Sockets.TcpListener ([System.Net.IPAddress]::Loopback, $port)
        try {
            $listener.Start()
        }
        catch {
            $failure = $_.Exception
            while ($null -ne $failure -and -not ($failure -is [System.Net.Sockets.SocketException])) {
                $failure = $failure.InnerException
            }
            if ($null -ne $failure -and $failure.SocketErrorCode -eq [System.Net.Sockets.SocketError]::AccessDenied) {
                $reserved += "$name=$port"
            }
        }
        finally {
            $listener.Stop()
        }
    }
    return , $reserved
}

function Get-ReservedPortAdvice {
    param([string[]]$Reserved)
    return ("The operating system has reserved these host ports: {0}. Set ports outside the reserved ranges " +
        "(Windows lists them with: netsh interface ipv4 show excludedportrange protocol=tcp) in {1}, " +
        "then re-run properties/scripts/setup-dev.ps1. See docs/infra-issues.md, IS-007.") -f ($Reserved -join ', '), $DevEnvFile
}
