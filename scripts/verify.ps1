#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string[]]$Configuration = @('Debug', 'Release'),

    [switch]$SkipTests,

    [switch]$SkipUiSmoke,

    [switch]$SkipPublish,

    [string]$DotNetPath = 'dotnet'
)

. (Join-Path $PSScriptRoot 'common.ps1')

$root = Get-TongaPilotRoot -ScriptDirectory $PSScriptRoot
$dotnet = Resolve-TongaPilotDotNet -DotNetPath $DotNetPath
$version = Get-TongaPilotVersion -Root $root
$configurations = @($Configuration)
$timeoutSeconds = 30

Write-TongaPilotStep "Starting verification: Tonga-Pilot $version ($($configurations -join ', '))"

$runtimeDll = Assert-TongaPilotRuntimeDll -Root $root
Write-TongaPilotSuccess "Bundled runtime check passed: runtime\Tonga.dll ($($runtimeDll.Length) bytes, SHA-256 $($runtimeDll.Sha256))"

Invoke-TongaPilotBuild -Root $root -DotNetPath $dotnet -Configuration $configurations

if (-not $SkipTests) {
    foreach ($config in $configurations) {
        Invoke-TongaPilotOfflineTests -Root $root -Configuration $config
    }
}

if (-not $SkipUiSmoke) {
    # Run every detail regression once per verification. The delivered Release
    # build output is the preferred host; when only Debug is selected, use it.
    $fullSmokeConfiguration = if ($configurations -contains 'Release') { 'Release' } else { $configurations[0] }
    foreach ($config in $configurations) {
        $smokeProfile = if ($config -eq $fullSmokeConfiguration) { 'Full' } else { 'Core' }
        Invoke-TongaPilotUiSmoke -Root $root -Configuration $config -Profile $smokeProfile -TimeoutSeconds $timeoutSeconds
    }
}

if (-not $SkipPublish) {
    Invoke-TongaPilotPublish -Root $root -DotNetPath $dotnet -Mode 'Both'
    $distRoot = Join-Path $root 'dist'

    foreach ($target in @(Get-TongaPilotPublishTargets -Mode 'Both')) {
        $distDirectory = Join-Path $distRoot $target.Name

        if (-not $SkipUiSmoke) {
            $publishedExe = Join-Path $distDirectory 'TongaPilotLauncher.exe'
            try {
                Invoke-TongaPilotUiSmokeFile -Executable $publishedExe -Label "Published $($target.Name)" -Profile 'Core' -TimeoutSeconds $timeoutSeconds
            }
            finally {
                Remove-TongaPilotRuntimeState -Directory $distDirectory
            }
        }
    }
}

Write-TongaPilotStep "Verification passed ($($configurations -join ', '))"
