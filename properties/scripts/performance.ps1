<#
.SYNOPSIS
    Measures the running Compose stack over HTTP against the targets of docs/ARCHITECTURE.md section 11.
.DESCRIPTION
    Submits batches of 500 events, runs every kind of search and the summary, and prints the median and p95 of each,
    one request at a time. Seed the database first (seed.ps1): the results mean little on an empty one.
    It signs in as the dev realm's e2e-operator and gives the source "Performance check" a key that expires after an
    hour. Development only: it adds events and writes to the database as its owner.
    Set COMPOSE_PROJECT_NAME to use another stack than the everyday one (docs/TESTING.md section 9).
    Results: a table, and artifacts/performance/results.json.
.EXAMPLE
    powershell -File properties/scripts/performance.ps1
    powershell -File properties/scripts/performance.ps1 -Batches 200 -Samples 100
#>
param(
    [ValidateRange(10, 10000)][int]$Batches = 60,
    [ValidateRange(10, 1000)][int]$Samples = 30,
    [ValidateRange(1, 30)][int]$Days = 30
)
. (Join-Path $PSScriptRoot 'common.ps1')
Add-Type -AssemblyName System.Net.Http

Assert-DockerRunning
$settings = Read-DevEnvFile
# Not "localhost": Windows may first spend two seconds on trying IPv6.
$apiUrl = "http://127.0.0.1:$($settings['API_PORT'])"
$tokenUrl = "http://127.0.0.1:$($settings['KEYCLOAK_PORT'])/realms/observability/protocol/openid-connect/token"
$culture = [System.Globalization.CultureInfo]::InvariantCulture
$client = New-Object System.Net.Http.HttpClient
$client.Timeout = [TimeSpan]::FromSeconds(60)
$results = New-Object System.Collections.Generic.List[object]
$script:timeouts = 0

function New-IngestKey {
    # Written straight to the database, like the seed: creating a key through the API needs an administrator's second factor.
    $keyId = New-RandomSecret -Length 16
    $secret = New-RandomSecret -Length 43
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { $hash = -join ($sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($secret)) | ForEach-Object { $_.ToString('x2') }) }
    finally { $sha.Dispose() }
    $owner = '0193f000-5eed-7000-8000-000000000000'
    $source = '0193f000-5eed-7000-8000-000000000009'
    Invoke-Native docker @('compose', '-f', $ComposeFile, 'exec', '-T', 'postgres',
        'psql', '-q', '-v', 'ON_ERROR_STOP=1', '-U', 'observability', '-d', 'observability',
        '-c', "INSERT INTO sources (id, name, status, created_at, created_by_user_id) VALUES ('$source', 'Performance check', 0, now(), '$owner') ON CONFLICT DO NOTHING",
        '-c', "INSERT INTO source_api_keys (id, source_id, key_id, label, created_at, created_by_user_id, expires_at, secret_hash) VALUES (uuidv7(), '$source', '$keyId', 'performance.ps1', now(), '$owner', now() + interval '1 hour', decode('$hash', 'hex'))"
    ) -Secrets @($hash)
    return "obs_${keyId}_$secret"
}

function Get-AccessToken {
    $form = New-Object 'System.Collections.Generic.Dictionary[string,string]'
    $form['grant_type'] = 'password'
    $form['client_id'] = 'observability-e2e'
    $form['username'] = 'e2e-operator'
    $form['password'] = 'Dev-Operator-2026!'
    $form['scope'] = 'openid'
    $response = $client.PostAsync($tokenUrl, (New-Object System.Net.Http.FormUrlEncodedContent $form)).GetAwaiter().GetResult()
    $body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    if (-not $response.IsSuccessStatusCode) { throw "Signing in failed with $([int]$response.StatusCode)." }
    return ($body | ConvertFrom-Json).access_token
}

function New-Batch {
    # 500 events like a real service's: about 1 in 12 is an error with an exception.
    $now = [DateTimeOffset]::UtcNow
    $run = [Guid]::NewGuid().ToString('N')
    $items = for ($index = 0; $index -lt 500; $index++) {
        $at = $now.AddMilliseconds(-10 * $index).ToString('yyyy-MM-ddTHH:mm:ss.fffZ', $culture)
        $common = "`"eventId`":`"perf-$run-$index`",`"occurredAt`":`"$at`",`"environment`":`"performance`",`"correlationId`":`"perf-$run-$([int]($index / 3))`",`"attributes`":{`"release`":`"1.0.0`",`"region`":`"eu-1`"}"
        if ($index % 12 -eq 0) {
            "{$common,`"severity`":`"Error`",`"endpoint`":`"POST /api/checkout/$index`",`"httpStatus`":500,`"durationMs`":$(900 + $index),`"errorCategory`":`"Database`",`"message`":`"Checkout failed for order $index`",`"exception`":{`"type`":`"Npgsql.PostgresException`",`"message`":`"23505: duplicate key`",`"stackTrace`":`"   at Shop.CheckoutService.PayAsync(Order order) in /src/Shop/CheckoutService.cs:line 42\n   at Shop.CheckoutController.Post(Request request) in /src/Shop/CheckoutController.cs:line 18`"}}"
        }
        else {
            "{$common,`"severity`":`"Information`",`"endpoint`":`"GET /api/products/$index`",`"httpStatus`":200,`"durationMs`":$(20 + $index % 90),`"message`":`"Request completed`"}"
        }
    }
    return '{"events":[' + ($items -join ',') + ']}'
}

function Send-Timed {
    # The time from sending the request to having the whole answer, in milliseconds. A 504 (the API's own time limit)
    # is a result too: it is counted.
    param([System.Net.Http.HttpRequestMessage]$Request)
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $response = $client.SendAsync($Request).GetAwaiter().GetResult()
    $body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    $watch.Stop()
    if ([int]$response.StatusCode -eq 504) { $script:timeouts++ }
    elseif (-not $response.IsSuccessStatusCode) { throw "$($Request.RequestUri.PathAndQuery) answered $([int]$response.StatusCode): $body" }
    return $watch.Elapsed.TotalMilliseconds
}

function Add-Result {
    param([string]$Name, [double[]]$Times, [string]$Target)
    $sorted = @($Times | Sort-Object)
    $at = { param($share) [Math]::Round($sorted[[Math]::Max(0, [int][Math]::Ceiling($share * $sorted.Count) - 1)], 1) }
    $results.Add([pscustomobject]@{
            Measurement = $Name; Requests = $sorted.Count; MedianMs = (& $at 0.5); P95Ms = (& $at 0.95); MaxMs = [Math]::Round($sorted[-1], 1); Timeouts = $script:timeouts; Target = $Target
        })
    $script:timeouts = 0
}

function Measure-Query {
    param([string]$Name, [string]$Query, [int]$Count, [string]$Target)
    $script:token = Get-AccessToken
    $times = for ($index = 0; $index -lt $Count; $index++) {
        $request = New-Object System.Net.Http.HttpRequestMessage ([System.Net.Http.HttpMethod]::Get), "$apiUrl$Query"
        $request.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue 'Bearer', $script:token
        $time = Send-Timed $request
        $time
        # Stay under the limit of 10 requests per second and person.
        if ($time -lt 110) { Start-Sleep -Milliseconds ([int](110 - $time)) }
    }
    Add-Result $Name $times $Target
}

$key = New-IngestKey
$bodies = for ($index = 0; $index -lt $Batches; $index++) { New-Batch }
$total = [System.Diagnostics.Stopwatch]::StartNew()
$times = foreach ($body in $bodies) {
    $request = New-Object System.Net.Http.HttpRequestMessage ([System.Net.Http.HttpMethod]::Post), "$apiUrl/api/v1/ingest/events"
    $request.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue 'ApiKey', $key
    $request.Content = New-Object System.Net.Http.StringContent $body, ([System.Text.Encoding]::UTF8), 'application/json'
    $time = Send-Timed $request
    $time
    # Stay under the limit of 20 requests per second and source.
    if ($time -lt 55) { Start-Sleep -Milliseconds ([int](55 - $time)) }
}
$total.Stop()
Add-Result 'Ingest 500 events' $times 'p95 < 500 ms'
$perSecond = [Math]::Round($Batches * 500 / $total.Elapsed.TotalSeconds)

$to = [DateTimeOffset]::UtcNow
$to = $to.AddTicks(-($to.Ticks % [TimeSpan]::TicksPerMinute))
$period = "from=$($to.AddDays(-$Days).ToString('yyyy-MM-ddTHH:mm:ssZ', $culture))&to=$($to.ToString('yyyy-MM-ddTHH:mm:ssZ', $culture))"
$search = 'p95 < 1 s'
Measure-Query 'Search: newest' "/api/v1/events?$period" $Samples $search
Measure-Query 'Search: Error and Critical' "/api/v1/events?$period&severity=Error&severity=Critical" $Samples $search
Measure-Query 'Search: one endpoint' "/api/v1/events?$period&endpoint=POST%20%2Fapi%2Forders" $Samples $search
Measure-Query 'Search: category and source' "/api/v1/events?$period&errorCategory=Database&sourceId=0193f000-5eed-7000-8000-000000000002" $Samples $search
Measure-Query 'Search: longest first' "/api/v1/events?$period&sort=Longest" $Samples $search
Measure-Query 'Incidents: most recent' "/api/v1/incidents?$period" $Samples $search
Measure-Query "Summary: $Days days, computed" "/api/v1/metrics/summary?$period&refresh=true" $Samples '< 3 s'
Measure-Query "Summary: $Days days, cached" "/api/v1/metrics/summary?$period" $Samples '< 50 ms'

$results | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
Write-Host "Ingestion, one connection: $perSecond events per second (target: at least 1,000)"
$folder = Join-Path $RepoRoot 'artifacts/performance'
New-Item -ItemType Directory -Force $folder | Out-Null
$report = @{ measuredAt = [DateTimeOffset]::UtcNow.ToString('O', $culture); days = $Days; eventsPerSecond = $perSecond; results = $results }
[System.IO.File]::WriteAllText((Join-Path $folder 'results.json'), ($report | ConvertTo-Json -Depth 5) + "`n", (New-Object System.Text.UTF8Encoding $false))
