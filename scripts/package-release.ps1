#requires -Version 5.1
<#
.SYNOPSIS
    手动生成 Tonga-Pilot 发布资产：两个安装方式的 ZIP、update-manifest.json 和 SHA256SUMS.txt。

.DESCRIPTION
    读取已经由 publish.ps1 或 verify.ps1 生成的两个 dist 发布目录，校验启动器版本和随附 Tonga.dll 后，
    在默认的 dist\release 中生成可直接上传到 GitHub Release 的资产：

      - Tonga-Pilot-<version>-win-x64-framework-dependent.zip
      - Tonga-Pilot-<version>-win-x64-self-contained.zip
      - update-manifest.json
      - SHA256SUMS.txt

    本脚本不构建代码、不发布、不修改启动器版本、源码、项目配置或两个发布目录。
    ZIP 内文件位于根目录，根目录下的运行期文件 settings.json 和 launcher.log 不会被打包。
    update-manifest.json 的 notes 来自 -NotesPath；未指定时会尝试读取
    doc\releases\v<version>.md 或 doc\releases\<version>.md，找不到时 notes 为空并在控制台提示。

.PARAMETER NotesPath
    面向玩家的更新日志 Markdown 文件。相对路径相对于仓库根目录。不提供时自动尝试
    doc\releases\v<version>.md、doc\releases\<version>.md。

.PARAMETER OutputDirectory
    发布资产输出目录，默认是 dist\release。相对路径相对于仓库根目录；目录必须位于仓库 dist 下，
    并会在生成前清空。不能指向两个发布源目录。

.EXAMPLE
    .\scripts\publish.ps1
    .\scripts\package-release.ps1

.EXAMPLE
    .\scripts\package-release.ps1 -NotesPath .\doc\releases\v0.31.2.md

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
        throw "缺少发布源目录：$SourceDirectory"
    }
    if (Test-Path -LiteralPath $DestinationPath) {
        throw "目标 ZIP 已存在，拒绝覆盖：$DestinationPath"
    }

    Add-Type -AssemblyName 'System.IO.Compression'
    Add-Type -AssemblyName 'System.IO.Compression.FileSystem'

    $separator = [System.IO.Path]::DirectorySeparatorChar
    $trimChars = [System.Char[]]@($separator, [System.IO.Path]::AltDirectorySeparatorChar)
    $sourceFull = [System.IO.Path]::GetFullPath($SourceDirectory).TrimEnd($trimChars)
    $sourcePrefix = $sourceFull + $separator
    $files = @(Get-ChildItem -LiteralPath $sourceFull -Recurse -File -Force | Sort-Object FullName)
    if ($files.Count -eq 0) {
        throw "发布源目录为空：$SourceDirectory"
    }

    $archive = [System.IO.Compression.ZipFile]::Open(
        $DestinationPath,
        [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in $files) {
            if (-not $file.FullName.StartsWith($sourcePrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "拒绝打包发布源目录之外的文件：$($file.FullName)"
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
                throw "生成的 ZIP 缺少必要文件 $required：$DestinationPath"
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
    throw "启动器版本不是 MAJOR.MINOR.PATCH 格式：$version"
}

Write-TongaPilotStep "生成 Tonga-Pilot $version 发布资产"

$runtime = Assert-TongaPilotRuntimeDll -Root $root
$targets = @(Get-TongaPilotPublishTargets -Mode 'Both')
foreach ($target in $targets) {
    $sourceDirectory = Join-Path (Join-Path $root 'dist') $target.Name
    if (-not (Test-Path -LiteralPath $sourceDirectory -PathType Container)) {
        throw "缺少发布目录：$sourceDirectory。请先运行 scripts\publish.ps1 或 scripts\verify.ps1。"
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
    throw "发布资产只能生成在仓库 dist 目录内：$releaseOutput"
}

foreach ($target in $targets) {
    $sourceFull = [System.IO.Path]::GetFullPath(
        (Join-Path (Join-Path $root 'dist') $target.Name)).TrimEnd($trimChars)
    if ($releaseOutput -eq $sourceFull -or
        $releaseOutput.StartsWith($sourceFull + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase) -or
        $sourceFull.StartsWith($releaseOutput + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "输出目录不能与发布源目录重叠：$releaseOutput"
    }
}

$notesFile = $null
if (-not [string]::IsNullOrWhiteSpace($NotesPath)) {
    $notesCandidate = Resolve-TongaPilotReleasePath -Root $referenceRoot -Path $NotesPath
    if (-not (Test-Path -LiteralPath $notesCandidate -PathType Leaf)) {
        throw "找不到更新日志文件：$notesCandidate"
    }
    $notesFile = $notesCandidate
}
else {
    foreach ($candidate in @(
        (Join-Path $root "doc\releases\v$version.md"),
        (Join-Path $root "doc\releases\$version.md"))) {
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
        Write-Host "  注意：更新日志为空：$notesFile" -ForegroundColor Yellow
    }
    else {
        Write-TongaPilotSuccess "使用更新日志：$notesFile"
    }
}
else {
    Write-Host '  注意：未找到更新日志；update-manifest.json 的 notes 为空。' -ForegroundColor Yellow
    Write-Host '        可通过 -NotesPath 指定，或创建 doc\releases\v<version>.md。' -ForegroundColor Yellow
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
    Write-TongaPilotSuccess "已生成 $zipName（$($zipFile.Length) 字节，SHA-256 $zipHash）"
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
Write-TongaPilotSuccess '已生成 update-manifest.json'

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
Write-TongaPilotSuccess '已生成 SHA256SUMS.txt'

Write-TongaPilotStep "发布资产已生成：$releaseOutput"
Get-ChildItem -LiteralPath $releaseOutput -File |
    Sort-Object Name |
    ForEach-Object { Write-Host ("  {0}  ({1} 字节)" -f $_.Name, $_.Length) }
Write-Host ''
Write-Host '下一步：将两个 ZIP、update-manifest.json 和 SHA256SUMS.txt 上传到同一 GitHub Release。'
Write-Host '如果 update-manifest.json 的 notes 为空，请通过 -NotesPath 提供玩家更新日志后重新生成。'
