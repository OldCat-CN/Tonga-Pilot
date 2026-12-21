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
    throw "找不到解决方案文件：$solutionPath"
}

$scmArguments = @(Get-TongaPilotSourceControlArguments -Root $root)

foreach ($config in $configurations) {
    Write-TongaPilotStep "清理 $config 构建输出"
    $cleanArguments = @('clean', $solutionPath, '-c', $config)
    $cleanArguments += $scmArguments
    Invoke-TongaPilotProcess -FilePath $dotnet -ArgumentList $cleanArguments `
        -WorkingDirectory $root -Description "清理 $config 构建输出"
    Write-TongaPilotSuccess "$config 构建输出已清理"
}

if ($IncludeDist) {
    Write-TongaPilotStep '清理发布目录'
    foreach ($target in @(Get-TongaPilotPublishTargets -Mode 'Both')) {
        Remove-TongaPilotOutputDirectory -Root $root -OutputDirectory (Join-Path (Join-Path $root 'dist') $target.Name)
    }
}

Write-TongaPilotStep '清理完成'
