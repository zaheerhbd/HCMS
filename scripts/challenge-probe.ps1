<#
.SYNOPSIS
  Phase 0 recon probe for the Medblocks FHIR challenge sandbox.

.DESCRIPTION
  Calls the sandbox with the challenge bearer token and prints a SUMMARY only
  (status codes, counts, codes present). It never prints the token, and never
  prints patient names or other demographics.

  Token lookup order:
    1. $env:CHALLENGE_FHIR_TOKEN
    2. dotnet user-secrets of src/HCM.API  (key ChallengeFhir:BearerToken)

.EXAMPLE
  powershell -NonInteractive -File scripts/challenge-probe.ps1
#>

$ErrorActionPreference = 'Stop'

# ---------- Configuration ----------
$BaseUrl  = 'https://challenge.fhir.medblocks.com/fhir/bQcNSs3BROTOK6HbQl81cMN1ox59GSlA'
$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot '..')
$ApiProject = Join-Path $RepoRoot 'src\HCM.API'

# Returns the bearer token from the env var or dotnet user-secrets; exits if missing.
function Get-ChallengeToken {
    if ($env:CHALLENGE_FHIR_TOKEN) { return $env:CHALLENGE_FHIR_TOKEN }
    $line = dotnet user-secrets list --project $ApiProject 2>$null |
        Where-Object { $_ -like 'ChallengeFhir:BearerToken = *' } | Select-Object -First 1
    if (-not $line) {
        Write-Host 'No token found. Set it with:' -ForegroundColor Yellow
        Write-Host '  cd src/HCM.API; dotnet user-secrets set "ChallengeFhir:BearerToken" "<token>"'
        exit 1
    }
    return ($line -replace '^ChallengeFhir:BearerToken = ', '').Trim()
}

$Token = Get-ChallengeToken
$Headers = @{ Authorization = "Bearer $Token"; Accept = 'application/fhir+json' }

# Sends one request; returns @{ Status; Json; Headers } and never throws on 4xx/5xx.
function Invoke-Fhir([string]$Method, [string]$Path, [string]$Body = $null) {
    $url = if ($Path -like 'http*') { $Path } else { "$BaseUrl/$Path" }
    try {
        $params = @{ Uri = $url; Method = $Method; Headers = $Headers; UseBasicParsing = $true; TimeoutSec = 60 }
        if ($Body) { $params.Body = [Text.Encoding]::UTF8.GetBytes($Body); $params.ContentType = 'application/fhir+json' }
        $resp = Invoke-WebRequest @params
        $text = [Text.Encoding]::UTF8.GetString($resp.RawContentStream.ToArray())
        return @{ Status = [int]$resp.StatusCode; Json = ($text | ConvertFrom-Json); Headers = $resp.Headers }
    } catch [System.Net.WebException] {
        $code = if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { 0 }
        return @{ Status = $code; Json = $null; Headers = @{} }
    }
}

# Returns the URL of the Bundle link with relation "next" (forced to https), or $null.
function Get-NextLink($bundle) {
    $url = ($bundle.link | Where-Object { $_.relation -eq 'next' } | Select-Object -First 1).url
    # HAPI behind the sandbox proxy emits http:// links; following the 301 drops the Authorization header.
    if ($url) { $url = $url -replace '^http://', 'https://' }
    return $url
}

# Prints a section header.
function Write-Section([string]$title) { Write-Host "`n=== $title ===" -ForegroundColor Cyan }

# ---------- 1. Patient list: paging, total, _elements, _sort ----------
Write-Section 'Patient list'
$list = Invoke-Fhir GET 'Patient?_count=5&_sort=family&_elements=name,gender,birthDate&_total=accurate'
Write-Host "HTTP $($list.Status)"
if ($list.Status -eq 200) {
    $b = $list.Json
    Write-Host "entries on page: $(@($b.entry).Count) | total: $($b.total) | next link: $([bool](Get-NextLink $b))"
    $first = @($b.entry)[0].resource
    Write-Host "_elements honoured (no telecom/address on entry 1): $(-not $first.telecom -and -not $first.address)"
    Write-Host "SUBSETTED tag present: $([bool]($first.meta.tag | Where-Object { $_.code -eq 'SUBSETTED' }))"
    $nextUrl = Get-NextLink $b
    if ($nextUrl) {
        $uri = [Uri]$nextUrl
        Write-Host "next link host: $($uri.Host) | same host as base: $($uri.Host -eq ([Uri]$BaseUrl).Host)"
        $page2 = Invoke-Fhir GET $nextUrl
        Write-Host "page 2 HTTP $($page2.Status), entries $(@($page2.Json.entry).Count)"
    }
    $patientId = $first.id
}

# ---------- 2. Name search ----------
Write-Section 'Name search'
foreach ($q in @('a', 'smi')) {
    $s = Invoke-Fhir GET "Patient?name=$q&_count=5&_total=accurate"
    Write-Host "name=$q -> HTTP $($s.Status), total $($s.Json.total)"
}

# ---------- 3. Read one: ETag / versionId ----------
Write-Section 'Read one patient'
if ($patientId) {
    $one = Invoke-Fhir GET "Patient/$patientId"
    Write-Host "HTTP $($one.Status) | ETag header: $($one.Headers['ETag']) | meta.versionId: $($one.Json.meta.versionId)"
}

# ---------- 4. Clinical data volumes ----------
Write-Section 'Resource totals'
foreach ($q in @(
    'Observation?_summary=count',
    'Observation?category=vital-signs&_summary=count',
    'Condition?_summary=count',
    'Condition?clinical-status=active&_summary=count',
    'MedicationRequest?_summary=count',
    'MedicationRequest?status=active&_summary=count',
    'MedicationStatement?_summary=count')) {
    $r = Invoke-Fhir GET $q
    Write-Host ("{0,-52} HTTP {1}  total {2}" -f $q, $r.Status, $r.Json.total)
}

# ---------- 5. Observation categories and vital-sign codes ----------
Write-Section 'Observation codes (first 500 vital-signs)'
$codeCounts = @{}
$categoryCounts = @{}
$bpWithComponents = 0
$url = 'Observation?category=vital-signs&_count=250&_total=accurate&_elements=code,category,component,valueQuantity'
$pages = 0
while ($url -and $pages -lt 2) {
    $r = Invoke-Fhir GET $url
    if ($r.Status -ne 200) { Write-Host "HTTP $($r.Status)"; break }
    foreach ($e in @($r.Json.entry)) {
        $o = $e.resource
        foreach ($c in @($o.code.coding)) {
            $key = "$($c.system)|$($c.code) $($c.display)"
            $codeCounts[$key] = 1 + [int]$codeCounts[$key]
        }
        if ($o.PSObject.Properties['component']) { $bpWithComponents++ }
    }
    $url = Get-NextLink $r.Json
    $pages++
}
$codeCounts.GetEnumerator() | Sort-Object Value -Descending | ForEach-Object { Write-Host ("{0,5}  {1}" -f $_.Value, $_.Key) }
Write-Host "observations with component[] (e.g. BP panels): $bpWithComponents"

$r = Invoke-Fhir GET 'Observation?_count=250&_elements=category'
foreach ($e in @($r.Json.entry)) {
    foreach ($cat in @($e.resource.category)) {
        foreach ($c in @($cat.coding)) { $categoryCounts[$c.code] = 1 + [int]$categoryCounts[$c.code] }
    }
}
Write-Host "categories seen in a 250-observation sample: $(($categoryCounts.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ', ')"

# ---------- 6. Batch support ----------
Write-Section 'Batch bundle'
if ($patientId) {
    $batch = @"
{ "resourceType": "Bundle", "type": "batch", "entry": [
  { "request": { "method": "GET", "url": "Patient/$patientId" } },
  { "request": { "method": "GET", "url": "Observation?patient=$patientId&category=vital-signs&_sort=-date&_count=100" } },
  { "request": { "method": "GET", "url": "Condition?patient=$patientId&clinical-status=active" } },
  { "request": { "method": "GET", "url": "MedicationRequest?patient=$patientId&status=active" } }
]}
"@
    $br = Invoke-Fhir POST '' $batch
    Write-Host "HTTP $($br.Status) | type: $($br.Json.type) | entry statuses: $((@($br.Json.entry) | ForEach-Object { $_.response.status }) -join ', ')"
}

# ---------- 7. A patient that actually has vitals ----------
Write-Section 'Patients with vitals'
$withVitals = Invoke-Fhir GET 'Patient?_has:Observation:patient:category=vital-signs&_count=5&_total=accurate&_elements=id'
Write-Host "HTTP $($withVitals.Status) | patients having vital-signs: $($withVitals.Json.total) | sample ids: $((@($withVitals.Json.entry) | ForEach-Object { $_.resource.id }) -join ', ')"

Write-Host "`nDone. Token and demographics were not printed." -ForegroundColor Green
