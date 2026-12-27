#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string[]]$Configuration = @('Debug', 'Release'),

    [switch]$NoBuild,

    [ValidateSet('Core', 'Full')]
    [string]$Profile = 'Core',

    [ValidateSet('popup', 'styles', 'settings-layout', 'release-notes', 'main-menu', 'lan-mode', 'bot-layout', 'server-rules')]
    [string[]]$Detail = @(),

    [ValidateRange(5, 300)]
    [int]$TimeoutSeconds = 90,

    [string]$DotNetPath = 'dotnet'
)

. (Join-Path $PSScriptRoot 'common.ps1')

$root = Get-TongaPilotRoot -ScriptDirectory $PSScriptRoot
$dotnet = Resolve-TongaPilotDotNet -DotNetPath $DotNetPath

if (-not $NoBuild) {
    Invoke-TongaPilotBuild -Root $root -DotNetPath $dotnet -Configuration $Configuration
}

foreach ($config in $Configuration) {
    Invoke-TongaPilotUiSmoke -Root $root -Configuration $config -Profile $Profile -Detail $Detail -TimeoutSeconds $TimeoutSeconds
}

Write-TongaPilotStep 'UI smoke tests complete'
