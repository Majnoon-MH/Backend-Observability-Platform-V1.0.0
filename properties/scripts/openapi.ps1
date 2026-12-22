<#
.SYNOPSIS
    Publishes the API contract: writes docs/api/openapi.json from the running code (D-066).
.DESCRIPTION
    Runs the contract test in update mode. The test starts the API in process against a PostgreSQL test container, so
    Docker must be running. Afterwards review the diff, and add a row to docs/hand-off.md section 13 for every change.
.EXAMPLE
    powershell -File properties/scripts/openapi.ps1
#>
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug'
)
. (Join-Path $PSScriptRoot 'common.ps1')

Assert-DockerRunning
$env:UPDATE_OPENAPI_CONTRACT = 'true'
try {
    Invoke-Native dotnet @('test', '--project', (Join-Path $RepoRoot $TestProjects['functional']), '--configuration', $Configuration,
        '--filter', 'FullyQualifiedName~OpenApiContractTests')
}
finally {
    Remove-Item Env:UPDATE_OPENAPI_CONTRACT
}

Invoke-Native git @('-C', $RepoRoot, 'status', '--short', '--', 'docs/api')
