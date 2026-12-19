<#
.SYNOPSIS
    Builds the whole solution. Warnings are errors, so a clean build means 0 warnings.
.EXAMPLE
    powershell -File properties/scripts/build.ps1 -Configuration Release
#>
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug'
)
. (Join-Path $PSScriptRoot 'common.ps1')

Invoke-Native dotnet @('build', $Solution, '--configuration', $Configuration, '-nologo')
