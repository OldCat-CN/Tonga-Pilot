#requires -Version 5.1
<#
.SYNOPSIS
    Build Tonga-Pilot release assets manually: two flavor ZIPs, update-manifest.json and SHA256SUMS.txt.

.DESCRIPTION
    Reads the two release directories already produced by publish.ps1 or verify.ps1, validates the
    launcher version and bundled Tonga.dll, then writes upload-ready assets to dist\release by default:

      - Tonga-Pilot-<version>-win-x64-framework-dependent.zip
      - Tonga-Pilot-<version>-win-x64-self-contained.zip
      - update-manifest.json
      - SHA256SUMS.txt

    This script does not build, publish, or modify the launcher version, source files, project
    configuration, or the two release source directories.

    ZIP entries are stored at the archive root. Root-level runtime files settings.json and
    launcher.log are excluded. The update-manifest.json notes value comes from -NotesPath. When
    it is omitted, the script looks for docs\releases\v<version>.md and docs\releases\<version>.md.
    If no notes file is found, notes is empty and a warning is written to the console.

    This file is intentionally ASCII-only. Windows PowerShell 5.1 can misread a BOM-less UTF-8
    script as the system ANSI code page, corrupting localized strings and causing parser errors.
    Do not add non-ASCII text to this script.

.PARAMETER NotesPath
    Player-facing update notes in Markdown. Relative paths are resolved against the repository
    root. When omitted, the script tries docs\releases\v<version>.md and
    docs\releases\<version>.md.

.PARAMETER OutputDirectory
    Directory for the generated assets. Defaults to dist\release. Relative paths are resolved
    against the repository root. The directory must be inside the repository dist directory and
    is cleared before generation. It must not overlap either release source directory.

.EXAMPLE
    .\scripts\publish.ps1
    .\scripts\package-release.ps1

.EXAMPLE
    .\scripts\package-release.ps1 -NotesPath .\docs\releases\v1.0.1.md

.EXAMPLE
    .\scripts\package-release.ps1 -OutputDirectory .\dist\release-check
#>
[CmdletBinding()]
param(
    [string]$NotesPath = '',

    [string]$OutputDirectory = ''
)

. (Join-Path $PSScriptRoot 'common.ps1')

function Resolve-TongaPilotReleasePath {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root,
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    if ([System.IO.Path]::IsPathRooted($Path)) {
        return [System.IO.Path]::GetFullPath($Path)
    }

    return [System.IO.Path]::GetFullPath((Join-Path $Root $Path))
}

function New-TongaPilotReleaseZip {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$SourceDirectory,
        [Parameter(Mandatory = $true)]
        [string]$DestinationPath,
        [string[]]$ExcludedRootFiles = @()
    )

    if (-not (Test-Path -LiteralPath $SourceDirectory -PathType Container)) {
        throw "Release source directory not found: $SourceDirectory"
    }
    if (Test-Path -LiteralPath $DestinationPath) {
        throw "Destination ZIP already exists; refusing to overwrite: $DestinationPath"
    }

    Add-Type -AssemblyName 'System.IO.Compression'
    Add-Type -AssemblyName 'System.IO.Compression.FileSystem'

    $separator = [System.IO.Path]::DirectorySeparatorChar
    $trimChars = [System.Char[]]@($separator, [System.IO.Path]::AltDirectorySeparatorChar)
    $sourceFull = [System.IO.Path]::GetFullPath($SourceDirectory).TrimEnd($trimChars)
    $sourcePrefix = $sourceFull + $separator
    $files = @(Get-ChildItem -LiteralPath $sourceFull -Recurse -File -Force | Sort-Object FullName)
    if ($files.Count -eq 0) {
        throw "Release source directory is empty: $SourceDirectory"
    }

    $archive = [System.IO.Compression.ZipFile]::Open(
        $DestinationPath,
        [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in $files) {
            if (-not $file.FullName.StartsWith($sourcePrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "Refusing to package a file outside the release source directory: $($file.FullName)"
            }

            if ($file.DirectoryName -eq $sourceFull -and $ExcludedRootFiles -contains $file.Name) {
                continue
            }

            $relative = $file.FullName.Substring($sourcePrefix.Length).Replace('\', '/')
            $entry = $archive.CreateEntry($relative, [System.IO.Compression.CompressionLevel]::Optimal)
            $input = [System.IO.File]::OpenRead($file.FullName)
            try {
                $output = $entry.Open()
                try {
                    $input.CopyTo($output)
                }
                finally {
                    $output.Dispose()
                }
            }
            finally {
                $input.Dispose()
            }
        }
    }
    finally {
        $archive.Dispose()
    }

    $check = [System.IO.Compression.ZipFile]::OpenRead($DestinationPath)
    try {
        $names = @($check.Entries | ForEach-Object { $_.FullName })
        foreach ($required in @('TongaPilotLauncher.exe', 'Tonga.dll')) {
            if ($names -notcontains $required) {
                throw "Generated ZIP is missing required file ${required}: $DestinationPath"
            }
        }
    }
    finally {
        $check.Dispose()
    }
}

function Get-TongaPilotReleaseSha256 {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToUpperInvariant()
}

$root = Get-TongaPilotRoot -ScriptDirectory $PSScriptRoot
$version = Get-TongaPilotVersion -Root $root
if ($version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Launcher version is not MAJOR.MINOR.PATCH: $version"
}

Write-TongaPilotStep "Generate Tonga-Pilot $version release assets"

$runtime = Assert-TongaPilotRuntimeDll -Root $root
$targets = @(Get-TongaPilotPublishTargets -Mode 'Both')
foreach ($target in $targets) {
    $sourceDirectory = Join-Path (Join-Path $root 'dist') $target.Name
    if (-not (Test-Path -LiteralPath $sourceDirectory -PathType Container)) {
        throw "Release directory not found: $sourceDirectory. Run scripts\publish.ps1 or scripts\verify.ps1 first."
    }

    Assert-TongaPilotArtifact -Root $root -OutputDirectory $sourceDirectory -ExpectedVersion $version
}

$trimChars = [System.Char[]]@([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
$distRoot = [System.IO.Path]::GetFullPath((Join-Path $root 'dist')).TrimEnd($trimChars)
$referenceRoot = [System.IO.Path]::GetFullPath($root).TrimEnd($trimChars)
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $releaseOutput = Join-Path $distRoot 'release'
}
else {
    $releaseOutput = Resolve-TongaPilotReleasePath -Root $referenceRoot -Path $OutputDirectory
}
$releaseOutput = $releaseOutput.TrimEnd($trimChars)
$distPrefix = $distRoot + [System.IO.Path]::DirectorySeparatorChar
if (-not $releaseOutput.StartsWith($distPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Release assets must be generated inside the repository dist directory: $releaseOutput"
}

foreach ($target in $targets) {
    $sourceFull = [System.IO.Path]::GetFullPath(
        (Join-Path (Join-Path $root 'dist') $target.Name)).TrimEnd($trimChars)
    if ($releaseOutput -eq $sourceFull -or
        $releaseOutput.StartsWith($sourceFull + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase) -or
        $sourceFull.StartsWith($releaseOutput + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Output directory must not overlap a release source directory: $releaseOutput"
    }
}

$notesFile = $null
if (-not [string]::IsNullOrWhiteSpace($NotesPath)) {
    $notesCandidate = Resolve-TongaPilotReleasePath -Root $referenceRoot -Path $NotesPath
    if (-not (Test-Path -LiteralPath $notesCandidate -PathType Leaf)) {
        throw "Update notes file not found: $notesCandidate"
    }
    $notesFile = $notesCandidate
}
else {
    foreach ($candidate in @(
        (Join-Path $root "docs\releases\v$version.md"),
        (Join-Path $root "docs\releases\$version.md"))) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            $notesFile = $candidate
            break
        }
    }
}

$notesText = ''
if ($null -ne $notesFile) {
    $rawNotes = Get-Content -LiteralPath $notesFile -Raw -Encoding UTF8
    $notesText = ([string]$rawNotes).Trim()
    $notesText = $notesText -replace "`r`n", "`n"
    $notesText = $notesText -replace "`r", "`n"
    if ([string]::IsNullOrWhiteSpace($notesText)) {
        Write-Host "  WARNING: Update notes file is empty: $notesFile" -ForegroundColor Yellow
    }
    else {
        Write-TongaPilotSuccess "Using update notes: $notesFile"
    }
}
else {
    Write-Host '  WARNING: No update notes file found; update-manifest.json notes will be empty.' -ForegroundColor Yellow
    Write-Host '           Pass -NotesPath or create docs\releases\v<version>.md.' -ForegroundColor Yellow
}

Remove-TongaPilotOutputDirectory -Root $root -OutputDirectory $releaseOutput
New-Item -ItemType Directory -Path $releaseOutput -Force | Out-Null

$assets = @()
foreach ($target in $targets) {
    $flavor = if ($target.SelfContained) { 'self-contained' } else { 'framework-dependent' }
    $zipName = "Tonga-Pilot-$version-win-x64-$flavor.zip"
    $zipPath = Join-Path $releaseOutput $zipName
    $sourceDirectory = Join-Path (Join-Path $root 'dist') $target.Name

    New-TongaPilotReleaseZip -SourceDirectory $sourceDirectory -DestinationPath $zipPath `
        -ExcludedRootFiles @('settings.json', 'launcher.log')

    $zipFile = Get-Item -LiteralPath $zipPath
    $zipHash = Get-TongaPilotReleaseSha256 -Path $zipPath
    $assets += [pscustomobject][ordered]@{
        flavor = $flavor
        file   = $zipName
        size   = [long]$zipFile.Length
        sha256 = $zipHash
    }
    Write-TongaPilotSuccess "Created $zipName ($($zipFile.Length) bytes, SHA-256 $zipHash)"
}

$manifest = [ordered]@{
    schemaVersion  = 1
    version        = $version
    tag            = "v$version"
    runtimeSha256  = $runtime.Sha256
    notes          = $notesText
    assets         = @($assets)
}
$manifestPath = Join-Path $releaseOutput 'update-manifest.json'
$manifestJson = $manifest | ConvertTo-Json -Depth 8
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText(
    $manifestPath,
    $manifestJson + [Environment]::NewLine,
    $utf8NoBom)
Write-TongaPilotSuccess 'Created update-manifest.json'

$checksumEntries = @()
foreach ($asset in $assets) {
    $checksumEntries += [pscustomobject]@{
        Name = $asset.file
        Hash = $asset.sha256
    }
}
$checksumEntries += [pscustomobject]@{
    Name = 'update-manifest.json'
    Hash = Get-TongaPilotReleaseSha256 -Path $manifestPath
}
$checksumLines = @(
    $checksumEntries |
        Sort-Object -Property Name |
        ForEach-Object { "$($_.Hash)  $($_.Name)" }
)
$checksumPath = Join-Path $releaseOutput 'SHA256SUMS.txt'
[System.IO.File]::WriteAllText(
    $checksumPath,
    (($checksumLines -join "`n") + "`n"),
    [System.Text.Encoding]::ASCII)
Write-TongaPilotSuccess 'Created SHA256SUMS.txt'

Write-TongaPilotStep "Release assets generated: $releaseOutput"
Get-ChildItem -LiteralPath $releaseOutput -File |
    Sort-Object Name |
    ForEach-Object { Write-Host ("  {0}  ({1} bytes)" -f $_.Name, $_.Length) }
Write-Host ''
Write-Host 'Next: upload both ZIPs, update-manifest.json and SHA256SUMS.txt to the same GitHub Release.'
Write-Host 'If update-manifest.json notes is empty, pass -NotesPath and run again.'
