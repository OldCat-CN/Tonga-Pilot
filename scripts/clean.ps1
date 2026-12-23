#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('All', 'Debug', 'Release')]
    [string]$Configuration = 'All',

    [switch]$IncludeDist,

    [string]$DotNetPath = 'dotnet'
)

. (Join-Path $PSScriptRoot 'common.ps1')

$root = Get-TongaPilotRoot -ScriptDirectory $PSScriptRoot
$dotnet = Resolve-TongaPilotDotNet -DotNetPath $DotNetPath

if ($Configuration -eq 'All') {
    $configurations = @('Debug', 'Release')
}
else {
    $configurations = @($Configuration)
}

$solutionPath = Join-Path $root 'TongaPilot.sln'
if (-not (Test-Path -LiteralPath $solutionPath -PathType Leaf)) {
    throw "Could not find the solution file: $solutionPath"
}

$scmArguments = @(Get-TongaPilotSourceControlArguments -Root $root)

foreach ($config in $configurations) {
    Write-TongaPilotStep "Clean $config build output"
    $cleanArguments = @('clean', $solutionPath, '-c', $config)
    $cleanArguments += $scmArguments
    Invoke-TongaPilotProcess -FilePath $dotnet -ArgumentList $cleanArguments `
        -WorkingDirectory $root -Description "Clean $config build output"
    Write-TongaPilotSuccess "$config build output cleaned"
}

if ($IncludeDist) {
    Write-TongaPilotStep 'Clean publish directories'
    foreach ($target in @(Get-TongaPilotPublishTargets -Mode 'Both')) {
        Remove-TongaPilotOutputDirectory -Root $root -OutputDirectory (Join-Path (Join-Path $root 'dist') $target.Name)
    }
}

Write-TongaPilotStep 'Clean complete'
