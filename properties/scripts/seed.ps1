<#
.SYNOPSIS
    Adds synthetic events to the local Docker Compose database, for development, demos and query plans (D-049).
.DESCRIPTION
    Starts the Compose stack if needed (the API applies the migrations), then runs properties/testing/seed/events.sql
    as the schema owner inside the PostgreSQL container, and refreshes the table statistics.
    Each run adds -Events new events, spread over the last -Days days (or over -Days days ending -SkipDays days ago),
    to three sources named "Seed ...".
    The same -RandomSeed gives the same data. Development only: never point it at real data.
    To start again from an empty database: docker compose -f properties/docker/compose.yaml down -v
.EXAMPLE
    powershell -File properties/scripts/seed.ps1
    powershell -File properties/scripts/seed.ps1 -Events 1000000 -Days 30
#>
param(
    [ValidateRange(1, 20000000)][int]$Events = 100000,
    [ValidateRange(1, 365)][int]$Days = 30,
    [ValidateRange(0, 365)][int]$SkipDays = 0,
    [ValidateRange(-1.0, 1.0)][double]$RandomSeed = 0.42
)
. (Join-Path $PSScriptRoot 'common.ps1')

Assert-DockerRunning
Initialize-DevEnvFile
$reserved = Get-ReservedHostPorts
if ($reserved.Count -gt 0) {
    throw (Get-ReservedPortAdvice $reserved)
}
Invoke-Native docker @('compose', '-f', $ComposeFile, 'up', '-d', '--wait')

$seedFile = Join-Path $RepoRoot 'properties/testing/seed/events.sql'
$containerFile = '/tmp/observability-seed-events.sql'
$culture = [System.Globalization.CultureInfo]::InvariantCulture
Invoke-Native docker @('compose', '-f', $ComposeFile, 'cp', $seedFile, "postgres:$containerFile")
try {
    Invoke-Native docker @(
        'compose', '-f', $ComposeFile, 'exec', '-T', 'postgres',
        'psql', '-v', 'ON_ERROR_STOP=1', '-U', 'observability', '-d', 'observability',
        '-c', "SET seed.events = '$($Events.ToString($culture))'",
        '-c', "SET seed.days = '$($Days.ToString($culture))'",
        '-c', "SET seed.skip = '$($SkipDays.ToString($culture))'",
        '-c', "SET seed.random = '$($RandomSeed.ToString($culture))'",
        '-f', $containerFile,
        '-c', 'VACUUM (ANALYZE) sources, events')
}
finally {
    Invoke-Native docker @('compose', '-f', $ComposeFile, 'exec', '-T', 'postgres', 'rm', '-f', $containerFile)
}
$period = if ($SkipDays -gt 0) { "$Days days, ending $SkipDays days ago" } else { "the last $Days days" }
Write-Host "Seeded $Events events over $period. Sign in as e2e-operator to search them (docs/TESTING.md section 8)."
