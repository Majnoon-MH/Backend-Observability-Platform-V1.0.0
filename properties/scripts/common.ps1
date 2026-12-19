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
    # Creates properties/docker/.env from .env.example, with a random value for every "change-me". An existing file
    # keeps its values; keys added to the template since it was created are appended, new passwords random too.
    $template = @(Get-Content (Join-Path $DockerDir '.env.example'))
    if (-not (Test-Path $DevEnvFile)) {
        $lines = foreach ($line in $template) { ConvertTo-DevEnvLine $line }
        Write-DevEnvFile ((([string[]]$lines) -join "`n") + "`n")
        Write-Host "Created $DevEnvFile with random development passwords."
        return
    }

    $existing = Read-DevEnvFile
    $missing = @($template | Where-Object { ($_ -match '^\s*([A-Z_]+)=') -and -not $existing.ContainsKey($Matches[1]) })
    if ($missing.Count -eq 0) {
        Write-Host "Keeping existing $DevEnvFile"
        return
    }

    $content = [System.IO.File]::ReadAllText($DevEnvFile)
    if ($content.Length -gt 0 -and -not $content.EndsWith("`n")) { $content += "`n" }
    $added = foreach ($line in $missing) { ConvertTo-DevEnvLine $line }
    Write-DevEnvFile ($content + (([string[]]$added) -join "`n") + "`n")
    $names = foreach ($line in $missing) { ($line -split '=', 2)[0].Trim() }
    Write-Host ("Added to {0}: {1}" -f $DevEnvFile, ($names -join ', '))
}

function ConvertTo-DevEnvLine {
    param([string]$Line)
    if ($Line -match '^\s*[A-Z_]+=change-me\s*$') { return $Line -replace 'change-me', (New-RandomSecret) }
    return $Line
}

function Write-DevEnvFile {
    # LF line endings on every OS, like the rest of the repository; UTF-8 without BOM.
    param([string]$Content)
    [System.IO.File]::WriteAllText($DevEnvFile, $Content, (New-Object System.Text.UTF8Encoding $false))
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
