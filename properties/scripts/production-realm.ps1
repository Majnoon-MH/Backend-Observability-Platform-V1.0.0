<#
.SYNOPSIS
    Writes Keycloak's production realm from the development realm (docs/OPERATIONS.md, section 6.2).
.DESCRIPTION
    Keeps what makes sign-in work (the web client, the MFA flows, the platform-admins group, the token mappers and the
    password and lockout rules) and removes everything that is for development only: the dev users with their public
    passwords, the password-grant client for automated tests, the localhost origins and reusable one-time codes.
    People are created in Keycloak afterwards. The file holds no secrets.
.EXAMPLE
    powershell -File properties/scripts/production-realm.ps1 -WebOrigin https://dashboard.example.com
#>
param(
    [Parameter(Mandatory = $true)][string]$WebOrigin,
    [string]$Output
)
. (Join-Path $PSScriptRoot 'common.ps1')

if ($WebOrigin -cnotmatch '^https://[a-z0-9.-]+(:[0-9]+)?$') {
    throw "WebOrigin must be an https origin in lower case without a path, for example https://dashboard.example.com; got '$WebOrigin'."
}
if (-not $Output) {
    $Output = Join-Path $DockerDir 'production/realm/realm-observability.json'
}

$source = Join-Path $DockerDir 'keycloak/realm-observability.dev.json'
$realm = [System.IO.File]::ReadAllText($source) | ConvertFrom-Json
$realm.displayName = 'Observability Platform'
$realm.sslRequired = 'all'
$realm.otpPolicyCodeReusable = $false
$realm.PSObject.Properties.Remove('users')

$web = @($realm.clients | Where-Object { $_.clientId -eq 'observability-web' })
if ($web.Count -ne 1) { throw "The client observability-web is missing from $source." }
$web[0].description = 'Public browser client: Authorization Code + PKCE (S256).'
$web[0].redirectUris = @("$WebOrigin/*")
$web[0].webOrigins = @($WebOrigin)
$web[0].attributes.'post.logout.redirect.uris' = "$WebOrigin/*"
$realm.clients = @($web[0])

$json = ($realm | ConvertTo-Json -Depth 100) -replace "`r`n", "`n"
if ($json -match 'localhost|e2e-|Dev-|DEVELOPMENT') {
    throw "The realm still holds something for development only: '$($Matches[0])'."
}

$directory = Split-Path -Parent $Output
if (-not (Test-Path $directory)) {
    New-Item -ItemType Directory -Force $directory | Out-Null
}
[System.IO.File]::WriteAllText($Output, $json + "`n", (New-Object System.Text.UTF8Encoding $false))
Write-Host "Production realm: $Output" -ForegroundColor Green
