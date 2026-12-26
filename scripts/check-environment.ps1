#requires -Version 5.1
[CmdletBinding()]
param(
    [string]$DotNetPath = 'dotnet'
)

. (Join-Path $PSScriptRoot 'common.ps1')

$root = Get-TongaPilotRoot -ScriptDirectory $PSScriptRoot
$warnings = 0

Write-TongaPilotStep 'Check Tonga-Pilot build environment'

if ([System.Environment]::OSVersion.Platform -ne [System.PlatformID]::Win32NT) {
    throw 'Tonga-Pilot supports Windows 10 / 11 x64 only.'
}
if (-not [System.Environment]::Is64BitOperatingSystem) {
    throw '64-bit Windows (x64) is required.'
}
Write-TongaPilotSuccess 'Windows x64 environment check passed'
Write-Host "  PowerShell: $($PSVersionTable.PSVersion)"

$dotnet = Resolve-TongaPilotDotNet -DotNetPath $DotNetPath
$dotnetVersion = & $dotnet --version
if ($LASTEXITCODE -ne 0) {
    throw "Could not read the dotnet version: $dotnet"
}
Write-Host "  dotnet: $dotnetVersion ($dotnet)"

$sdks = @(& $dotnet --list-sdks)
if ($LASTEXITCODE -ne 0) {
    throw 'Could not list the installed .NET SDKs.'
}
$supportedSdk = $null
foreach ($line in $sdks) {
    if ($line -match '^(?<major>\d+)\.') {
        if ([int]$Matches['major'] -ge 8) {
            $supportedSdk = $line
            break
        }
    }
}
if ($null -eq $supportedSdk) {
    throw 'No .NET 8 or newer SDK was found. Install a .NET SDK that can build net8.0-windows.'
}
Write-TongaPilotSuccess ".NET SDK available: $supportedSdk"

try {
    $vcvars = Find-TongaPilotVcVars64
    Write-TongaPilotSuccess "MSVC x64 build tools available (required for the native lite startup shell): $vcvars"
}
catch {
    $warnings++
    Write-Host '  WARN: MSVC x64 build tools were not found; publishing lite needs Visual Studio 2022 Build Tools with the Desktop development with C++ workload. Publishing full is still available.' -ForegroundColor Yellow
}

$runtimes = @(& $dotnet --list-runtimes)
if ($LASTEXITCODE -ne 0) {
    throw 'Could not list the installed .NET runtimes.'
}
$netRuntime = $null
foreach ($line in $runtimes) {
    if ($line -match '^Microsoft\.NETCore\.App\s+(?<major>\d+)\.') {
        if ([int]$Matches['major'] -ge 8) {
            $netRuntime = $line
            break
        }
    }
}
if ($null -eq $netRuntime) {
    $warnings++
    Write-Host '  WARN: Microsoft.NETCore.App 8+ runtime was not found; the lite WinUI folder cannot run directly. Publishing full is still available. Windows App SDK 1.8 is app-local for both editions.' -ForegroundColor Yellow
}
else {
    Write-TongaPilotSuccess ".NET Runtime available: $netRuntime (Windows App SDK 1.8 is app-local for both editions)"
}

$solutionPath = Join-Path $root 'TongaPilot.sln'
if (-not (Test-Path -LiteralPath $solutionPath -PathType Leaf)) {
    throw "Could not find the solution file: $solutionPath"
}
Write-TongaPilotSuccess 'Solution file found'

$runtimeDll = Assert-TongaPilotRuntimeDll -Root $root
Write-TongaPilotSuccess "runtime\Tonga.dll exists and matches the fixed size and SHA-256 ($($runtimeDll.Length) bytes)"
Write-Host "  SHA-256: $($runtimeDll.Sha256)"

$version = Get-TongaPilotVersion -Root $root
Write-TongaPilotSuccess "Project version: $version (from <Version> in TongaPilot.App.csproj)"

$gitCommand = Get-Command -Name 'git' -ErrorAction SilentlyContinue
if ($null -eq $gitCommand) {
    $warnings++
    Write-Host '  WARN: Git was not found; the build/publish scripts will not add SHA-256 Git object-format compatibility arguments.' -ForegroundColor Yellow
}
elseif (Test-TongaPilotSha256Repository -Root $root) {
    Write-Host '  Git object format: sha256; build/publish scripts will automatically disable .NET source version queries.'
}
else {
    Write-Host '  Git object format: not sha256 or unknown; no source-version compatibility arguments are needed.'
}

Write-TongaPilotStep 'Environment check complete'
if ($warnings -gt 0) {
    Write-Host "  Note: $warnings warning(s). Review the output above." -ForegroundColor Yellow
}
