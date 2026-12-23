#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string[]]$Configuration = @('Debug', 'Release'),

    [switch]$NoBuild,

    [string]$DotNetPath = 'dotnet'
)

. (Join-Path $PSScriptRoot 'common.ps1')

$root = Get-TongaPilotRoot -ScriptDirectory $PSScriptRoot
$dotnet = Resolve-TongaPilotDotNet -DotNetPath $DotNetPath

if (-not $NoBuild) {
    Invoke-TongaPilotBuild -Root $root -DotNetPath $dotnet -Configuration $Configuration
}

foreach ($config in $Configuration) {
    Invoke-TongaPilotOfflineTests -Root $root -Configuration $config
}

Write-TongaPilotStep 'Offline automated tests complete'
