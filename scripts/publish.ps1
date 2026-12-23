#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Both', 'FrameworkDependent', 'SelfContained')]
    [string]$Mode = 'Both',

    [switch]$SkipClean,

    [string]$DotNetPath = 'dotnet'
)

. (Join-Path $PSScriptRoot 'common.ps1')

$root = Get-TongaPilotRoot -ScriptDirectory $PSScriptRoot
$dotnet = Resolve-TongaPilotDotNet -DotNetPath $DotNetPath

Invoke-TongaPilotPublish -Root $root -DotNetPath $dotnet -Mode $Mode -SkipClean:$SkipClean
Write-TongaPilotStep 'Publish complete'
