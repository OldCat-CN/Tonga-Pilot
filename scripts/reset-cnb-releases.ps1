#requires -Version 5.1
<#
.SYNOPSIS
    Delete all CNB Releases for Tonga-Pilot while keeping Git tags.

.DESCRIPTION
    Maintenance helper used to rebuild CNB Releases in a deterministic order.
    It reads CNB_TOKEN from the environment, lists all Releases from the CNB
    OpenAPI endpoint, deletes each Release, and verifies the list is empty.
    Git branches and tags are not modified.

.PARAMETER Repository
    CNB repository slug. Defaults to OldCat-CN/Tonga-Pilot.

.PARAMETER ApiEndpoint
    CNB OpenAPI base URL. Defaults to https://api.cnb.cool.
#>
[CmdletBinding()]
param(
    [string]$Repository = 'OldCat-CN/Tonga-Pilot',

    [string]$ApiEndpoint = 'https://api.cnb.cool'
)

$ErrorActionPreference = 'Stop'
$token = $env:CNB_TOKEN
if ([string]::IsNullOrWhiteSpace($token)) {
    throw 'CNB_TOKEN environment variable is required.'
}

Add-Type -AssemblyName System.Net.Http

$releasesBase = $ApiEndpoint.TrimEnd('/') + '/' + $Repository.Trim('/') + '/-/releases'
$client = New-Object System.Net.Http.HttpClient
$client.Timeout = [TimeSpan]::FromMinutes(5)
$client.DefaultRequestHeaders.Authorization =
    New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $token)
$client.DefaultRequestHeaders.Accept.Add(
    (New-Object System.Net.Http.Headers.MediaTypeWithQualityHeaderValue('application/json')))

function Invoke-CnbApi {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Method,

        [Parameter(Mandatory = $true)]
        [string]$Uri
    )

    $request = New-Object System.Net.Http.HttpRequestMessage
    $request.Method = New-Object System.Net.Http.HttpMethod($Method)
    $request.RequestUri = [Uri]$Uri
    try {
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        try {
            $status = [int]$response.StatusCode
            $text = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        }
        finally {
            $response.Dispose()
        }
    }
    finally {
        $request.Dispose()
    }

    if ($status -lt 200 -or $status -ge 300) {
        throw "CNB API $Method $Uri failed with HTTP ${status}: $text"
    }
    if ([string]::IsNullOrWhiteSpace($text)) {
        return $null
    }
    return ($text | ConvertFrom-Json)
}

try {
    $deleted = 0
    while ($true) {
        $releases = @(Invoke-CnbApi -Method 'GET' -Uri ($releasesBase + '?page=1&page_size=100'))
        if ($releases.Count -eq 0) {
            break
        }
        foreach ($release in $releases) {
            $id = [string]$release.id
            $tag = [string]$release.tag_name
            if ([string]::IsNullOrWhiteSpace($id)) {
                throw 'CNB Release list entry is missing an id.'
            }
            $null = Invoke-CnbApi -Method 'DELETE' -Uri ($releasesBase + '/' + $id)
            Write-Host "Deleted CNB Release $tag ($id)."
            $deleted++
        }
    }

    $remaining = @(Invoke-CnbApi -Method 'GET' -Uri ($releasesBase + '?page=1&page_size=100'))
    if ($remaining.Count -gt 0) {
        throw "CNB Releases still remain after reset: $($remaining.Count)"
    }
    Write-Host "Deleted $deleted CNB Releases; Git branches and tags were not changed."
}
finally {
    $client.Dispose()
}
