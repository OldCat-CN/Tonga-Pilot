#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string[]]$Configuration = @('Debug', 'Release'),

    [switch]$Clean,

    [switch]$NoRestore,

    [string]$DotNetPath = 'dotnet'
)

. (Join-Path $PSScriptRoot 'common.ps1')

$root = Get-TongaPilotRoot -ScriptDirectory $PSScriptRoot
$dotnet = Resolve-TongaPilotDotNet -DotNetPath $DotNetPath

Invoke-TongaPilotBuild -Root $root -DotNetPath $dotnet -Configuration $Configuration -Clean:$Clean -NoRestore:$NoRestore
Write-TongaPilotStep 'Build complete'
