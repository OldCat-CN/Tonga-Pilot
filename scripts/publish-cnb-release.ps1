#requires -Version 5.1
<#
.SYNOPSIS
    Publish a Tonga-Pilot tag release and its packaged assets to CNB.

.DESCRIPTION
    CI helper used by .github/workflows/release.yml after package-release.ps1.
    It validates the release notes and packaged assets, ensures the tag exists
    on the CNB mirror, creates or updates the matching CNB Release, and uploads
    the ZIP archives, update manifest and checksum file.

    The CNB access token is read from the CNB_TOKEN environment variable. The
    script never prints the token. It creates no tag and does not modify the
    GitHub Release. Uploads are idempotent: an existing asset with the same
    name and size is skipped, while changed content requests an overwrite.

.PARAMETER Tag
    Release tag in vMAJOR.MINOR.PATCH form. It must match the project version
    and docs\releases\v<version>.md.

.PARAMETER Repository
    CNB repository slug. Defaults to OldCat-CN/Tonga-Pilot.

.PARAMETER ApiEndpoint
    CNB OpenAPI base URL. Defaults to https://api.cnb.cool.

.PARAMETER RepositoryUrl
    CNB Git repository URL. Defaults to https://cnb.cool/OldCat-CN/Tonga-Pilot.

.PARAMETER ValidateOnly
    Validate the tag, release notes and local packaged assets only. No Git push
    or CNB API request is made, and CNB_TOKEN is not required.

.PARAMETER Backfill
    Publish assets downloaded from an existing GitHub Release. This accepts the
    legacy framework-dependent/self-contained ZIP names as well as the current
    lite/full names, and does not require the tag to match the project version
    or the checked-out HEAD commit.

.PARAMETER NotLatest
    Do not mark the CNB Release as latest. Used when backfilling historical
    releases so the latest release remains the current GitHub latest release.

.PARAMETER NotesPath
    Optional Markdown file to use as the CNB Release body instead of
    docs\releases\v<version>.md. Used to mirror the current GitHub Release body.

.PARAMETER ReleaseName
    Optional CNB Release title override. Defaults to Tonga-Pilot <version>.

.PARAMETER Prerelease
    Mark the CNB Release as a pre-release.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Tag,

    [string]$Repository = 'OldCat-CN/Tonga-Pilot',

    [string]$ApiEndpoint = 'https://api.cnb.cool',

    [string]$RepositoryUrl = 'https://cnb.cool/OldCat-CN/Tonga-Pilot',

    [switch]$ValidateOnly,

    [switch]$Backfill,

    [switch]$NotLatest,

    [string]$NotesPath = '',

    [string]$ReleaseName = '',

    [switch]$Prerelease
)

$ErrorActionPreference = 'Stop'
$env:GIT_TERMINAL_PROMPT = '0'

. (Join-Path $PSScriptRoot 'common.ps1')

function Invoke-GitCapture {
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments
    )

    $output = @(& git -C $root @Arguments)
    if ($LASTEXITCODE -ne 0) {
        throw "git $($Arguments -join ' ') failed with exit code $LASTEXITCODE."
    }
    return $output
}

function Get-CnbTagHash {
    param(
        [Parameter(Mandatory = $true)]
        [string]$TagName
    )

    $lines = @(Invoke-GitCapture @('ls-remote', '--tags', $RepositoryUrl, "refs/tags/$TagName"))
    foreach ($line in $lines) {
        $parts = $line -split "`t"
        if ($parts.Count -eq 2 -and $parts[1] -eq "refs/tags/$TagName") {
            return [string]$parts[0]
        }
    }
    return ''
}

function Get-ReleaseAssetMap {
    param(
        [Parameter(Mandatory = $true)]
        [object]$Release
    )

    $map = @{}
    $assetsProperty = $Release.PSObject.Properties['assets']
    if ($null -ne $assetsProperty -and $null -ne $assetsProperty.Value) {
        foreach ($asset in @($assetsProperty.Value)) {
            if ($null -ne $asset -and -not [string]::IsNullOrWhiteSpace([string]$asset.name)) {
                $map[[string]$asset.name] = $asset
            }
        }
    }
    return $map
}

Add-Type -AssemblyName System.Net.Http

$token = $env:CNB_TOKEN
if ($Tag -notmatch '^v(?<version>\d+\.\d+\.\d+)$') {
    throw "CNB release tag must use vMAJOR.MINOR.PATCH: $Tag"
}
$version = $Matches['version']

$root = Get-TongaPilotRoot -ScriptDirectory $PSScriptRoot
$projectVersion = Get-TongaPilotVersion -Root $root
if (-not $Backfill -and $projectVersion -ne $version) {
    throw "Release tag version $version does not match project version $projectVersion."
}

if (-not [string]::IsNullOrWhiteSpace($NotesPath)) {
    $notesPath = if ([System.IO.Path]::IsPathRooted($NotesPath)) {
        [System.IO.Path]::GetFullPath($NotesPath)
    }
    else {
        [System.IO.Path]::GetFullPath((Join-Path $root $NotesPath))
    }
}
else {
    $notesPath = Join-Path (Join-Path $root 'docs\releases') "$Tag.md"
    if (-not (Test-Path -LiteralPath $notesPath -PathType Leaf)) {
        $notesPath = Join-Path (Join-Path $root 'docs\releases') "$version.md"
    }
}
if (-not (Test-Path -LiteralPath $notesPath -PathType Leaf)) {
    throw "Release notes file not found for ${Tag}: $notesPath"
}

$assetsDirectory = Join-Path (Join-Path $root 'dist') 'release'
if (-not (Test-Path -LiteralPath $assetsDirectory -PathType Container)) {
    throw "Release assets directory not found: $assetsDirectory. Run scripts/package-release.ps1 first."
}
$assetFiles = @(Get-ChildItem -LiteralPath $assetsDirectory -File | Sort-Object Name)
$assetNames = @($assetFiles | ForEach-Object { $_.Name })

$currentZips = @(
    "Tonga-Pilot-$version-win-x64-lite.zip",
    "Tonga-Pilot-$version-win-x64-full.zip"
)
$legacyZips = @(
    "Tonga-Pilot-$version-win-x64-framework-dependent.zip",
    "Tonga-Pilot-$version-win-x64-self-contained.zip"
)
$zipPairs = @()
$zipPairs += ,$currentZips
if ($Backfill) {
    $zipPairs += ,$legacyZips
}
$zipNames = @($assetNames | Where-Object { $_.EndsWith('.zip', [System.StringComparison]::OrdinalIgnoreCase) } | Sort-Object)
$matchedZips = $null
foreach ($pair in $zipPairs) {
    $pairSorted = @($pair | Sort-Object)
    if ($zipNames.Count -eq 2 -and (($zipNames -join '|') -eq ($pairSorted -join '|'))) {
        $matchedZips = $pair
        break
    }
}
if ($null -eq $matchedZips) {
    throw "Release assets directory contains an unexpected ZIP set: $($zipNames -join ', ')"
}
$expectedAssets = @(@($matchedZips) + @('update-manifest.json', 'SHA256SUMS.txt') | Sort-Object)
$unexpectedAssets = @($assetNames | Where-Object { $expectedAssets -notcontains $_ })
if ($assetFiles.Count -ne $expectedAssets.Count -or $unexpectedAssets.Count -gt 0) {
    throw "Release assets directory must contain exactly: $($expectedAssets -join ', '). Found: $($assetNames -join ', ')"
}
foreach ($expected in $expectedAssets) {
    if ($assetNames -notcontains $expected) {
        throw "Required release asset is missing: $expected"
    }
}

$manifestPath = Join-Path $assetsDirectory 'update-manifest.json'
try {
    $manifest = [System.IO.File]::ReadAllText($manifestPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
}
catch {
    throw "Unable to parse update-manifest.json: $($_.Exception.Message)"
}
$manifestVersionProperty = $manifest.PSObject.Properties['version']
$manifestTagProperty = $manifest.PSObject.Properties['tag']
$manifestAssetsProperty = $manifest.PSObject.Properties['assets']
if ($null -eq $manifestVersionProperty -or [string]$manifestVersionProperty.Value -ne $version) {
    throw "update-manifest.json version does not match release tag $Tag."
}
if ($null -eq $manifestTagProperty -or [string]$manifestTagProperty.Value -ne $Tag) {
    throw "update-manifest.json tag does not match release tag $Tag."
}
$manifestAssetNames = @()
if ($null -ne $manifestAssetsProperty -and $null -ne $manifestAssetsProperty.Value) {
    foreach ($manifestAsset in @($manifestAssetsProperty.Value)) {
        $fileProperty = $manifestAsset.PSObject.Properties['file']
        if ($null -ne $fileProperty -and -not [string]::IsNullOrWhiteSpace([string]$fileProperty.Value)) {
            $manifestAssetNames += [string]$fileProperty.Value
        }
    }
}
foreach ($zipName in $matchedZips) {
    if ($manifestAssetNames -notcontains $zipName) {
        throw "update-manifest.json does not reference packaged asset: $zipName"
    }
}

$checksumPath = Join-Path $assetsDirectory 'SHA256SUMS.txt'
$checksumNames = @()
foreach ($line in [System.IO.File]::ReadAllLines($checksumPath, [System.Text.Encoding]::ASCII)) {
    if ([string]::IsNullOrWhiteSpace($line)) {
        continue
    }
    if ($line -notmatch '^([0-9A-Fa-f]{64})  (.+)$') {
        throw "Invalid SHA256SUMS.txt entry: $line"
    }
    $expectedHash = $Matches[1].ToUpperInvariant()
    $name = $Matches[2]
    if ([System.IO.Path]::IsPathRooted($name) -or
        $name.Contains('/') -or
        $name.Contains('\') -or
        $name -eq '.' -or
        $name -eq '..') {
        throw "Invalid asset path in SHA256SUMS.txt: $name"
    }
    $filePath = Join-Path $assetsDirectory $name
    if (-not (Test-Path -LiteralPath $filePath -PathType Leaf)) {
        throw "Asset listed in SHA256SUMS.txt is missing: $name"
    }
    $actualHash = (Get-FileHash -LiteralPath $filePath -Algorithm SHA256).Hash
    if ($actualHash -ne $expectedHash) {
        throw "SHA-256 mismatch for release asset: $name"
    }
    $checksumNames += $name
}
$unexpectedChecksums = @($checksumNames | Where-Object { $_ -eq 'SHA256SUMS.txt' -or $expectedAssets -notcontains $_ })
if ($unexpectedChecksums.Count -gt 0) {
    throw "SHA256SUMS.txt contains unexpected entries: $($unexpectedChecksums -join ', ')"
}
foreach ($listed in $expectedAssets) {
    if ($listed -eq 'SHA256SUMS.txt') {
        continue
    }
    if ($checksumNames -notcontains $listed) {
        throw "SHA256SUMS.txt does not cover required release asset: $listed"
    }
}

if ($ValidateOnly) {
    Write-Host "Release validation passed for $Tag ($($expectedAssets.Count) assets)."
    return
}

if ([string]::IsNullOrWhiteSpace($token)) {
    throw 'CNB_TOKEN environment variable is required.'
}

$localTag = ([string](@(Invoke-GitCapture @('rev-parse', "refs/tags/$Tag")) | Select-Object -First 1)).Trim()
$sourceObjectFormat = ([string](@(Invoke-GitCapture @('rev-parse', '--show-object-format')) | Select-Object -First 1)).Trim()
$headCommit = ([string](@(Invoke-GitCapture @('rev-parse', 'HEAD^{commit}')) | Select-Object -First 1)).Trim()
$tagCommit = ([string](@(Invoke-GitCapture @('rev-parse', "$Tag^{commit}")) | Select-Object -First 1)).Trim()
if ([string]::IsNullOrWhiteSpace($localTag) -or [string]::IsNullOrWhiteSpace($tagCommit)) {
    throw "Tag $Tag is not available in the local checkout."
}
if (-not $Backfill -and $tagCommit -ne $headCommit) {
    throw "Tag $Tag does not point at the checked-out HEAD commit."
}

$remoteTag = Get-CnbTagHash -TagName $Tag
if ($sourceObjectFormat -eq 'sha256') {
    # CNB accepts only SHA-1. CNB Mirror converts main and all tags into a
    # SHA-1 derived mirror, so this tag cannot be pushed from the local
    # SHA-256 object store. Wait for the mirror workflow to publish it.
    if ([string]::IsNullOrWhiteSpace($remoteTag)) {
        Write-Host "Waiting for CNB Mirror to publish the SHA-1 derived tag $Tag."
        for ($attempt = 0; $attempt -lt 60; $attempt++) {
            Start-Sleep -Seconds 10
            $remoteTag = Get-CnbTagHash -TagName $Tag
            if (-not [string]::IsNullOrWhiteSpace($remoteTag)) {
                break
            }
        }
    }
    if ([string]::IsNullOrWhiteSpace($remoteTag)) {
        throw "CNB tag $Tag is not available after waiting for CNB Mirror. Publish the SHA-1 derived mirror before creating the CNB Release."
    }
}
elseif ([string]::IsNullOrWhiteSpace($remoteTag)) {
    $credentialHelper = '!f() { echo username=cnb; echo "password=$CNB_TOKEN"; }; f'
    Write-Host "Tag $Tag is not on CNB yet; pushing the tag."
    & git -C $root -c 'credential.helper=' -c "credential.helper=$credentialHelper" push $RepositoryUrl "refs/tags/${Tag}:refs/tags/${Tag}"
    if ($LASTEXITCODE -ne 0) {
        # The mirror workflow may have pushed the same tag concurrently.
        $remoteTag = Get-CnbTagHash -TagName $Tag
        if ($remoteTag -ne $localTag) {
            throw "Unable to push tag $Tag to CNB."
        }
    }
    $remoteTag = Get-CnbTagHash -TagName $Tag
}
if ($sourceObjectFormat -ne 'sha256' -and $remoteTag -ne $localTag) {
    throw "CNB tag $Tag points to $remoteTag, expected $localTag. Refusing to overwrite mirrored history."
}

$apiBase = $ApiEndpoint.TrimEnd('/') + '/' + $Repository.Trim('/') + '/-/releases'
$releaseUri = $apiBase + '/tags/' + $Tag
$releaseBody = [System.IO.File]::ReadAllText($notesPath, [System.Text.Encoding]::UTF8).Trim()
$releaseName = if ([string]::IsNullOrWhiteSpace($ReleaseName)) {
    "Tonga-Pilot $version"
}
else {
    $ReleaseName.Trim()
}
$makeLatestValue = if ($NotLatest) { 'false' } else { 'true' }
$prereleaseValue = [bool]$Prerelease.IsPresent

$apiClient = New-Object System.Net.Http.HttpClient
$apiClient.Timeout = [TimeSpan]::FromMinutes(15)
$apiClient.DefaultRequestHeaders.Authorization =
    New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $token)
$apiClient.DefaultRequestHeaders.Accept.Add(
    (New-Object System.Net.Http.Headers.MediaTypeWithQualityHeaderValue('application/json')))

$uploadClient = New-Object System.Net.Http.HttpClient
$uploadClient.Timeout = [TimeSpan]::FromMinutes(30)

function Invoke-CnbApi {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Method,

        [Parameter(Mandatory = $true)]
        [string]$Uri,

        [string]$Description = '',

        [object]$Payload = $null,

        [switch]$AllowNotFound
    )

    $request = New-Object System.Net.Http.HttpRequestMessage
    $request.Method = New-Object System.Net.Http.HttpMethod($Method)
    $request.RequestUri = [Uri]$Uri
    try {
        if ($null -ne $Payload) {
            $json = $Payload | ConvertTo-Json -Depth 8 -Compress
            $request.Content = New-Object System.Net.Http.StringContent(
                $json,
                [System.Text.Encoding]::UTF8,
                'application/json')
        }
        $response = $apiClient.SendAsync($request).GetAwaiter().GetResult()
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

    $label = if ([string]::IsNullOrWhiteSpace($Description)) { $Uri } else { $Description }
    if ($status -eq 404 -and $AllowNotFound) {
        return $null
    }
    if ($status -lt 200 -or $status -ge 300) {
        throw "CNB API $Method $label failed with HTTP ${status}: $text"
    }
    if ([string]::IsNullOrWhiteSpace($text)) {
        return $null
    }
    return ($text | ConvertFrom-Json)
}

function Send-CnbAssetUpload {
    param(
        [Parameter(Mandatory = $true)]
        [string]$UploadUrl,

        [Parameter(Mandatory = $true)]
        [string]$FilePath,

        [Parameter(Mandatory = $true)]
        [long]$Size
    )

    $stream = [System.IO.File]::OpenRead($FilePath)
    $content = New-Object System.Net.Http.StreamContent($stream)
    try {
        $content.Headers.ContentType =
            New-Object System.Net.Http.Headers.MediaTypeHeaderValue('application/octet-stream')
        $content.Headers.ContentLength = $Size
        $response = $uploadClient.PutAsync($UploadUrl, $content).GetAwaiter().GetResult()
        try {
            $status = [int]$response.StatusCode
            $text = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        }
        finally {
            $response.Dispose()
        }
        if ($status -lt 200 -or $status -ge 300) {
            throw "CNB asset upload failed with HTTP ${status}: $text"
        }
    }
    finally {
        $content.Dispose()
        $stream.Dispose()
    }
}

try {
    $release = Invoke-CnbApi -Method 'GET' -Uri $releaseUri -AllowNotFound
    if ($null -eq $release) {
        $null = Invoke-CnbApi -Method 'POST' -Uri $apiBase -Payload ([ordered]@{
            tag_name         = $Tag
            target_commitish = $Tag
            name             = $releaseName
            body             = $releaseBody
            draft            = $false
            prerelease       = $prereleaseValue
            make_latest      = $makeLatestValue
        })
        Write-Host "Created CNB Release $Tag."
    }
    else {
        $releaseId = [string]$release.id
        if ([string]::IsNullOrWhiteSpace($releaseId)) {
            throw "CNB Release response for $Tag does not contain an id."
        }
        $null = Invoke-CnbApi -Method 'PATCH' -Uri ($apiBase + '/' + $releaseId) -Payload ([ordered]@{
            name        = $releaseName
            body        = $releaseBody
            draft       = $false
            prerelease  = $prereleaseValue
            make_latest = $makeLatestValue
        })
        Write-Host "Updated CNB Release $Tag."
    }

    # PATCH responses may omit the id/assets; always read the release back.
    $release = Invoke-CnbApi -Method 'GET' -Uri $releaseUri
    if ($null -eq $release) {
        throw "CNB Release $Tag was not found after create or update."
    }
    $releaseId = [string]$release.id
    if ([string]::IsNullOrWhiteSpace($releaseId)) {
        throw "CNB Release response for $Tag does not contain an id."
    }

    $existingAssets = Get-ReleaseAssetMap -Release $release
    foreach ($name in $expectedAssets) {
        $file = @($assetFiles | Where-Object { $_.Name -eq $name } | Select-Object -First 1)[0]
        $existing = $existingAssets[$name]
        if ($null -ne $existing -and [long]$existing.size -eq [long]$file.Length) {
            $sameContent = $true
            $hashAlgoProperty = $existing.PSObject.Properties['hash_algo']
            $hashValueProperty = $existing.PSObject.Properties['hash_value']
            if ($null -ne $hashAlgoProperty -and
                $null -ne $hashValueProperty -and
                -not [string]::IsNullOrWhiteSpace([string]$hashAlgoProperty.Value) -and
                ([string]$hashAlgoProperty.Value).ToLowerInvariant() -eq 'sha256' -and
                -not [string]::IsNullOrWhiteSpace([string]$hashValueProperty.Value)) {
                $localHash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
                $sameContent = [string]::Equals(
                    $localHash,
                    [string]$hashValueProperty.Value,
                    [System.StringComparison]::OrdinalIgnoreCase)
            }
            if ($sameContent) {
                Write-Host "CNB Release asset already present with matching SHA-256: $name"
                continue
            }
        }

        $upload = Invoke-CnbApi -Method 'POST' -Uri ($apiBase + '/' + $releaseId + '/asset-upload-url') -Payload ([ordered]@{
            asset_name = $name
            size       = [long]$file.Length
            overwrite  = ($null -ne $existing)
            ttl        = 0
        })
        if ($null -eq $upload -or
            [string]::IsNullOrWhiteSpace([string]$upload.upload_url) -or
            [string]::IsNullOrWhiteSpace([string]$upload.verify_url)) {
            throw "CNB did not return upload URLs for release asset: $name"
        }

        Send-CnbAssetUpload -UploadUrl ([string]$upload.upload_url) -FilePath $file.FullName -Size ([long]$file.Length)
        $null = Invoke-CnbApi -Method 'POST' -Uri ([string]$upload.verify_url) -Description 'CNB release asset confirmation'
        Write-Host "Uploaded CNB Release asset: $name"
    }

    $release = Invoke-CnbApi -Method 'GET' -Uri $releaseUri
    $finalAssets = Get-ReleaseAssetMap -Release $release
    foreach ($name in $expectedAssets) {
        $file = @($assetFiles | Where-Object { $_.Name -eq $name } | Select-Object -First 1)[0]
        $asset = $finalAssets[$name]
        if ($null -eq $asset) {
            throw "CNB Release is missing release asset after upload: $name"
        }
        if ([long]$asset.size -ne [long]$file.Length) {
            throw "CNB Release asset size mismatch for ${name}: remote $($asset.size), local $($file.Length)"
        }
        $hashAlgoProperty = $asset.PSObject.Properties['hash_algo']
        $hashValueProperty = $asset.PSObject.Properties['hash_value']
        if ($null -ne $hashAlgoProperty -and
            $null -ne $hashValueProperty -and
            -not [string]::IsNullOrWhiteSpace([string]$hashAlgoProperty.Value) -and
            ([string]$hashAlgoProperty.Value).ToLowerInvariant() -eq 'sha256' -and
            -not [string]::IsNullOrWhiteSpace([string]$hashValueProperty.Value)) {
            $localHash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
            if (-not [string]::Equals($localHash, [string]$hashValueProperty.Value, [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "CNB Release asset SHA-256 mismatch for $name."
            }
        }
    }

    Write-Host "CNB Release $Tag published: $RepositoryUrl/-/releases/tag/$Tag"
}
finally {
    $apiClient.Dispose()
    $uploadClient.Dispose()
}
