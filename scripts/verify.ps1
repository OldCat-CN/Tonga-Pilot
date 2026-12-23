#requires -Version 5.1
[CmdletBinding()]
param(
    [switch]$SkipTests,

    [switch]$SkipUiSmoke,

    [switch]$SkipPublish,

    [string]$DotNetPath = 'dotnet'
)

. (Join-Path $PSScriptRoot 'common.ps1')

$root = Get-TongaPilotRoot -ScriptDirectory $PSScriptRoot
$dotnet = Resolve-TongaPilotDotNet -DotNetPath $DotNetPath
$version = Get-TongaPilotVersion -Root $root
$configurations = @('Debug', 'Release')
$timeoutSeconds = 30

Write-TongaPilotStep "Starting full verification: Tonga-Pilot $version"

$runtimeDll = Assert-TongaPilotRuntimeDll -Root $root
Write-TongaPilotSuccess "Bundled runtime check passed: runtime\Tonga.dll ($($runtimeDll.Length) bytes, SHA-256 $($runtimeDll.Sha256))"

Invoke-TongaPilotBuild -Root $root -DotNetPath $dotnet -Configuration $configurations

if (-not $SkipTests) {
    foreach ($config in $configurations) {
        Invoke-TongaPilotOfflineTests -Root $root -Configuration $config
    }
}

if (-not $SkipUiSmoke) {
    foreach ($config in $configurations) {
        Invoke-TongaPilotUiSmoke -Root $root -Configuration $config -TimeoutSeconds $timeoutSeconds
    }
}

if (-not $SkipPublish) {
    Invoke-TongaPilotPublish -Root $root -DotNetPath $dotnet -Mode 'Both'
    $distRoot = Join-Path $root 'dist'

    foreach ($target in @(Get-TongaPilotPublishTargets -Mode 'Both')) {
        $distDirectory = Join-Path $distRoot $target.Name
        Assert-TongaPilotArtifact -Root $root -OutputDirectory $distDirectory -ExpectedVersion $version

        if (-not $SkipUiSmoke) {
            $publishedExe = Join-Path $distDirectory 'TongaPilotLauncher.exe'
            try {
                Invoke-TongaPilotUiSmokeFile -Executable $publishedExe -Label "Published $($target.Name)" -TimeoutSeconds $timeoutSeconds
            }
            finally {
                Remove-TongaPilotRuntimeState -Directory $distDirectory
            }
        }
    }
}

Write-TongaPilotStep 'Full verification passed'
