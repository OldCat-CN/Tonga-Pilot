#requires -Version 5.1
<#
.SYNOPSIS
    Build Tonga-Pilot release assets manually: two flavor ZIPs, update-manifest.json and SHA256SUMS.txt.

.DESCRIPTION
    Reads the two release directories already produced by publish.ps1 or verify.ps1, validates the
    launcher version and bundled Tonga.dll, then writes upload-ready assets to dist\release by default:

      - Tonga-Pilot-<version>-win-x64-lite.zip      (framework-dependent)
      - Tonga-Pilot-<version>-win-x64-full.zip      (self-contained)
      - update-manifest.json
      - SHA256SUMS.txt

    This script does not build, publish, or modify the launcher version, source files, project
    configuration, or the two release source directories.

    ZIP entries are stored at the archive root. Root-level runtime files settings.json and
    launcher.log are excluded. Release notes are maintained in one Markdown file per released
    version, docs\releases\v<version>.md, that is also the ready-to-paste GitHub Release body:
    Simplified Chinese notes first, then the marker line "<!-- English -->", then the English
    notes. The marker is an HTML comment, so GitHub does not display it. When -NotesPath is
    omitted, the script looks for docs\releases\v<version>.md (the version-only file name is
    also accepted) and splits that file into notesI18n[zh-CN] and notesI18n[en-US]. Each
    manifest entry is prefixed with "# Tonga-Pilot <version>" when its section does not
    already start with that heading; the Release body keeps its single top title and does
    not repeat it for English. A single English file can still override the English section
    with -EnglishNotesPath. A missing or empty section produces an empty entry and a warning
    in the console. The combined release history under docs\releases is for browsing and is
    not read by this script.

    The manifest publishes schemaVersion 2 and carries only "notesI18n". The launcher still
    accepts schemaVersion 1 for old manifests and caches, but this script no longer writes
    the legacy "notes" field.

    GitHub Release pages cannot switch language per viewer, so the notes source file itself
    is the bilingual release description: Chinese first, then English. The launcher does not
    read that file; it uses the manifest notesI18n entries instead.

    This file is intentionally ASCII-only. Windows PowerShell 5.1 can misread a BOM-less UTF-8
    script as the system ANSI code page, corrupting localized strings and causing parser errors.
    Do not add non-ASCII text to this script.

.PARAMETER NotesPath
    Single-version player-facing update notes in Markdown: Simplified Chinese first, then the
    "<!-- English -->" marker line, then the English notes. Relative paths are resolved
    against the repository root. When omitted, the script looks for
    docs\releases\v<version>.md (the version-only file name is also accepted). The same file
    can be pasted directly as the GitHub Release body.

.PARAMETER EnglishNotesPath
    Optional separate player-facing English update notes in Markdown. Relative paths are
    resolved against the repository root. When omitted, the English section after the
    "<!-- English -->" marker in the single-version notes file is used.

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

    [string]$EnglishNotesPath = '',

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

function Find-TongaPilotReleaseNotesFile {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root,
        [Parameter(Mandatory = $true)]
        [string]$Version
    )

    foreach ($candidate in @(
        (Join-Path $Root "docs\releases\v$Version.md"),
        (Join-Path $Root "docs\releases\$Version.md"))) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return $candidate
        }
    }

    return $null
}

function Read-TongaPilotReleaseNotesText {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    $rawNotes = Get-Content -LiteralPath $Path -Raw -Encoding UTF8
    $notesText = ([string]$rawNotes).Trim()
    $notesText = $notesText -replace "`r`n", "`n"
    $notesText = $notesText -replace "`r", "`n"
    return $notesText
}

function Split-TongaPilotReleaseNotes {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyString()]
        [string]$Text
    )

    $normalized = $Text -replace "`r`n", "`n"
    $normalized = $normalized -replace "`r", "`n"
    $marker = [System.Text.RegularExpressions.Regex]::Match(
        $normalized,
        '(?im)^[ \t]*<!--[ \t]*English[ \t]*-->[ \t]*(?:\n|$)')
    if (-not $marker.Success) {
        return [pscustomobject]@{
            Chinese = $normalized.Trim()
            English = ''
        }
    }

    return [pscustomobject]@{
        Chinese = $normalized.Substring(0, $marker.Index).Trim()
        English = $normalized.Substring($marker.Index + $marker.Length).Trim()
    }
}

function Add-TongaPilotReleaseNotesTitle {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyString()]
        [string]$Text,
        [Parameter(Mandatory = $true)]
        [string]$Version
    )

    if ([string]::IsNullOrWhiteSpace($Text)) {
        return ''
    }
    if ($Text -match '^\s*#\s+Tonga-Pilot\b') {
        return $Text
    }

    return "# Tonga-Pilot $Version`n`n$Text"
}

function New-TongaPilotReleaseZip {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$SourceDirectory,
        [Parameter(Mandatory = $true)]
        [string]$DestinationPath,
        [Parameter(Mandatory = $true)]
        [ValidateSet('framework-dependent', 'self-contained')]
        [string]$Flavor,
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
        foreach ($required in @('TongaPilotLauncher.exe')) {
            if ($names -notcontains $required) {
                throw "Generated ZIP is missing required file ${required}: $DestinationPath"
            }
        }
        if ($Flavor -eq 'framework-dependent') {
            if ($names -contains 'Tonga.dll') {
                throw "Framework-dependent ZIP must not keep Tonga.dll at the archive root: $DestinationPath"
            }
            if ($names -contains 'TongaPilotLauncher.dll' -or $names -contains 'Assets/launcher-icon.ico') {
                throw "Framework-dependent ZIP contains launcher payload outside runtime/app: $DestinationPath"
            }
            foreach ($required in @(
                'runtime/Tonga.dll',
                'runtime/app/TongaPilotLauncher.exe',
                'runtime/app/TongaPilotLauncher.dll',
                'runtime/app/TongaPilotLauncher.pri',
                'runtime/app/TongaPilotLauncher.deps.json',
                'runtime/app/TongaPilotLauncher.runtimeconfig.json',
                'runtime/app/TongaPilot.Core.dll',
                'runtime/app/TongaPilot.Application.dll',
                'runtime/app/Microsoft.WinUI.dll',
                'runtime/app/Microsoft.ui.xaml.dll',
                'runtime/app/Microsoft.WindowsAppRuntime.dll',
                'runtime/app/WinRT.Runtime.dll',
                'runtime/app/DWriteCore.dll',
                'runtime/app/Assets/launcher-icon.ico')) {
                if ($names -notcontains $required) {
                    throw "Framework-dependent ZIP is missing required WinUI file ${required}: $DestinationPath"
                }
            }
        }
        else {
            if ($names -notcontains 'Tonga.dll') {
                throw "Generated ZIP is missing required file Tonga.dll: $DestinationPath"
            }
            if ($names | Where-Object { $_ -like 'runtime/*' }) {
                throw "Self-contained ZIP unexpectedly contains the framework-dependent runtime tree: $DestinationPath"
            }
        }
        $frostyPrefix = if ($Flavor -eq 'framework-dependent') { 'runtime/app/Frosty/' } else { 'Frosty/' }
        foreach ($required in @(
            'TongaPilot.FrostyBuilder.exe',
            'TongaPilot.FrostyBuilder.exe.config',
            'FrostyCore.dll',
            'FrostyModSupport.dll',
            'FrostySdk.dll',
            'Profiles/BFVSDK.dll',
            'ThirdParty/CryptBase.dll')) {
            $frostyFile = $frostyPrefix + $required
            if ($names -notcontains $frostyFile) {
                throw "Generated ZIP is missing required Frosty component ${frostyFile}: $DestinationPath"
            }
        }
        if ($names -contains 'settings.json' -or $names -contains 'launcher.log') {
            throw "Generated ZIP unexpectedly contains launcher user state: $DestinationPath"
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
    $notesFile = Find-TongaPilotReleaseNotesFile -Root $root -Version $version
}

$overrideEnglishNotes = -not [string]::IsNullOrWhiteSpace($EnglishNotesPath)
$notesText = ''
$englishNotesText = ''
if ($null -ne $notesFile) {
    $combinedNotes = Read-TongaPilotReleaseNotesText -Path $notesFile
    $splitNotes = Split-TongaPilotReleaseNotes -Text $combinedNotes
    $notesText = Add-TongaPilotReleaseNotesTitle -Text $splitNotes.Chinese -Version $version
    $englishNotesText = Add-TongaPilotReleaseNotesTitle -Text $splitNotes.English -Version $version
    if ([string]::IsNullOrWhiteSpace($notesText)) {
        Write-Host "  WARNING: Simplified Chinese update notes are empty: $notesFile" -ForegroundColor Yellow
    }
    else {
        Write-TongaPilotSuccess "Using Simplified Chinese update notes: $notesFile"
    }
    if (-not $overrideEnglishNotes) {
        if ([string]::IsNullOrWhiteSpace($englishNotesText)) {
            Write-Host "  WARNING: No English section after the '<!-- English -->' marker found in: $notesFile" -ForegroundColor Yellow
            Write-Host '           notesI18n[en-US] will be empty and the launcher falls back to Chinese.' -ForegroundColor Yellow
        }
        else {
            Write-TongaPilotSuccess "Using English update notes: $notesFile (English section)"
        }
    }
}
else {
    Write-Host '  WARNING: No update notes file found; notesI18n will be empty.' -ForegroundColor Yellow
    Write-Host '           Pass -NotesPath or create docs\releases\v<version>.md.' -ForegroundColor Yellow
}

if ($overrideEnglishNotes) {
    $englishNotesCandidate = Resolve-TongaPilotReleasePath -Root $referenceRoot -Path $EnglishNotesPath
    if (-not (Test-Path -LiteralPath $englishNotesCandidate -PathType Leaf)) {
        throw "English update notes file not found: $englishNotesCandidate"
    }
    $englishNotesText = Add-TongaPilotReleaseNotesTitle `
        -Text (Read-TongaPilotReleaseNotesText -Path $englishNotesCandidate) `
        -Version $version
    if ([string]::IsNullOrWhiteSpace($englishNotesText)) {
        Write-Host "  WARNING: English update notes file is empty: $englishNotesCandidate" -ForegroundColor Yellow
    }
    else {
        Write-TongaPilotSuccess "Using English update notes: $englishNotesCandidate"
    }
}

Remove-TongaPilotOutputDirectory -Root $root -OutputDirectory $releaseOutput
New-Item -ItemType Directory -Path $releaseOutput -Force | Out-Null

$assets = @()
foreach ($target in $targets) {
    # The manifest flavor remains the update-protocol identity. lite/full is
    # only the public package label.
    $flavor = $target.UpdateFlavor
    $zipName = "Tonga-Pilot-$version-win-x64-$($target.ReleaseLabel).zip"
    $zipPath = Join-Path $releaseOutput $zipName
    $sourceDirectory = Join-Path (Join-Path $root 'dist') $target.Name

    New-TongaPilotReleaseZip -SourceDirectory $sourceDirectory -DestinationPath $zipPath -Flavor $flavor `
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

# Schema version 2 is the published format. Do not add the legacy "notes" field:
# schema 2 forbids it, and current launchers read localized notes from notesI18n.
$manifestSchemaVersion = 2
$notesI18n = [ordered]@{
    'zh-CN' = $notesText
    'en-US' = $englishNotesText
}

$manifest = [ordered]@{
    schemaVersion  = $manifestSchemaVersion
    version        = $version
    tag            = "v$version"
    runtimeSha256  = $runtime.Sha256
    notesI18n      = $notesI18n
    assets         = @($assets)
}
$manifestPath = Join-Path $releaseOutput 'update-manifest.json'
$manifestJson = $manifest | ConvertTo-Json -Depth 8
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText(
    $manifestPath,
    $manifestJson + [Environment]::NewLine,
    $utf8NoBom)

# Package-time contract check: catch an accidental fallback to schema 1 or a
# reintroduced legacy field before these assets can be uploaded.
$writtenManifest = [System.IO.File]::ReadAllText($manifestPath, $utf8NoBom) | ConvertFrom-Json
if ([int]$writtenManifest.schemaVersion -ne 2) {
    throw 'Generated update manifest is not schemaVersion 2.'
}
if (@($writtenManifest.PSObject.Properties.Name) -contains 'notes') {
    throw 'Generated schemaVersion 2 update manifest must not contain the legacy notes field.'
}
$notesI18nProperty = $writtenManifest.PSObject.Properties['notesI18n']
if ($null -eq $notesI18nProperty -or $notesI18nProperty.Value -isnot [pscustomobject]) {
    throw 'Generated update manifest is missing the notesI18n object.'
}
foreach ($languageCode in @('zh-CN', 'en-US')) {
    $languageProperty = $notesI18nProperty.Value.PSObject.Properties[$languageCode]
    if ($null -eq $languageProperty -or $languageProperty.Value -isnot [string]) {
        throw "Generated update manifest notesI18n is missing the $languageCode string."
    }
}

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
if ($null -ne $notesFile) {
    Write-Host "Use the release notes file as the GitHub Release description (not as an asset): $notesFile"
}
else {
    Write-Host 'Paste the release notes source file (docs\releases\v<version>.md) into the GitHub Release description (not as an asset).'
}
Write-Host 'If a notes entry is empty, pass -NotesPath / -EnglishNotesPath and run again.'
