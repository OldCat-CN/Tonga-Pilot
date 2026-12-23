#requires -Version 5.1
# Only dot-sourced by other scripts in this directory. Do not run directly.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Static runtime distributed with the launcher (Tonga-Admin-V9 plus the tools/TongaLanPatch LAN and talent-reset patches).
# When upgrading Tonga.dll, build it reproducibly from the approved baseline, update this file,
# runtime/README.md and every document that records hashes, and document the source and validation results.
$script:TongaPilotExpectedRuntimeDllSize = 9430528
$script:TongaPilotExpectedRuntimeDllSha256 = '03A2996CAF6ADB45C3CD32B16E76E47505CB35CB0FC6283C1FA62E017D580817'

function Get-TongaPilotRoot {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$ScriptDirectory
    )

    return [System.IO.Path]::GetFullPath((Join-Path $ScriptDirectory '..'))
}

function Write-TongaPilotStep {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Message
    )

    Write-Host ''
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Write-TongaPilotSuccess {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Message
    )

    Write-Host "  OK: $Message" -ForegroundColor Green
}

function Resolve-TongaPilotDotNet {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$DotNetPath
    )

    $command = Get-Command -Name $DotNetPath -ErrorAction SilentlyContinue
    if ($null -eq $command) {
        throw "Could not find the dotnet command '$DotNetPath'. Install the .NET 8 SDK or use -DotNetPath to provide the full path to dotnet.exe."
    }

    $pathProperty = $command.PSObject.Properties['Path']
    if ($null -eq $pathProperty) {
        throw "Could not resolve the dotnet command path: $DotNetPath."
    }

    $resolvedPath = [string]$pathProperty.Value
    if ([string]::IsNullOrWhiteSpace($resolvedPath) -or -not (Test-Path -LiteralPath $resolvedPath -PathType Leaf)) {
        throw "The dotnet command path is invalid: $DotNetPath."
    }

    return $resolvedPath
}

function Test-TongaPilotSha256Repository {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root
    )

    $gitCommand = Get-Command -Name 'git' -ErrorAction SilentlyContinue
    if ($null -eq $gitCommand) {
        return $false
    }

    $pathProperty = $gitCommand.PSObject.Properties['Path']
    if ($null -eq $pathProperty -or [string]::IsNullOrWhiteSpace([string]$pathProperty.Value)) {
        return $false
    }

    try {
        $format = & ([string]$pathProperty.Value) -C $Root rev-parse --show-object-format 2>$null
        if ($LASTEXITCODE -ne 0) {
            return $false
        }

        $firstLine = @($format) | Select-Object -First 1
        return ([string]$firstLine -eq 'sha256')
    }
    catch {
        return $false
    }
}

function Get-TongaPilotSourceControlArguments {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root
    )

    $arguments = @()
    if (Test-TongaPilotSha256Repository -Root $Root) {
        # .NET SDK 8 may fail to read source version information from a SHA-256 Git object-format repository.
        $arguments += '-p:EnableSourceControlManagerQueries=false'
        $arguments += '-p:IncludeSourceRevisionInInformationalVersion=false'
    }

    return $arguments
}

function Get-TongaPilotVersion {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root
    )

    $projectPath = Join-Path $Root 'src\TongaPilot.App\TongaPilot.App.csproj'
    if (-not (Test-Path -LiteralPath $projectPath -PathType Leaf)) {
        throw "Could not find the App project file: $projectPath"
    }

    [xml]$project = Get-Content -LiteralPath $projectPath -Raw -Encoding UTF8
    $versionNode = $project.SelectSingleNode('/Project/PropertyGroup/Version')
    if ($null -eq $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
        throw "The App project is missing a usable <Version>: $projectPath"
    }

    return $versionNode.InnerText.Trim()
}

function Assert-TongaPilotRuntimeDll {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root
    )

    $runtimeDllPath = Join-Path $Root 'runtime\Tonga.dll'
    if (-not (Test-Path -LiteralPath $runtimeDllPath -PathType Leaf)) {
        throw "The bundled runtime file is missing: $runtimeDllPath. Restore the original Tonga.dll from the repository."
    }

    $runtimeDll = Get-Item -LiteralPath $runtimeDllPath
    if ($runtimeDll.Length -ne $script:TongaPilotExpectedRuntimeDllSize) {
        throw "Bundled runtime\Tonga.dll size mismatch: expected $($script:TongaPilotExpectedRuntimeDllSize) bytes, actual $($runtimeDll.Length) bytes ($runtimeDllPath). This file must not be replaced by ordinary changes; if you are upgrading the runtime, update scripts/common.ps1, runtime/README.md and the related documentation."
    }

    $actualHash = (Get-FileHash -LiteralPath $runtimeDllPath -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($actualHash -ne $script:TongaPilotExpectedRuntimeDllSha256) {
        throw "Bundled runtime\Tonga.dll hash mismatch: expected $($script:TongaPilotExpectedRuntimeDllSha256), actual $actualHash ($runtimeDllPath). This file must not be replaced by ordinary changes; if you are upgrading the runtime, update scripts/common.ps1, runtime/README.md and the related documentation."
    }

    return [pscustomobject]@{
        Path   = $runtimeDllPath
        Length = $runtimeDll.Length
        Sha256 = $actualHash
    }
}

function Invoke-TongaPilotProcess {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$FilePath,
        [string[]]$ArgumentList = @(),
        [Parameter(Mandatory = $true)]
        [string]$WorkingDirectory,
        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    $argumentText = ''
    if ($null -ne $ArgumentList -and $ArgumentList.Count -gt 0) {
        $argumentText = ' ' + ($ArgumentList -join ' ')
    }
    Write-Host "  > $FilePath$argumentText"

    Push-Location -LiteralPath $WorkingDirectory
    try {
        if ($null -ne $ArgumentList -and $ArgumentList.Count -gt 0) {
            & $FilePath @ArgumentList
        }
        else {
            & $FilePath
        }
        $exitCode = $LASTEXITCODE
    }
    finally {
        Pop-Location
    }

    if ($exitCode -ne 0) {
        throw "$Description failed (exit code $exitCode)."
    }
}

function Invoke-TongaPilotBuild {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root,
        [Parameter(Mandatory = $true)]
        [string]$DotNetPath,
        [Parameter(Mandatory = $true)]
        [string[]]$Configuration,
        [switch]$Clean,
        [switch]$NoRestore
    )

    foreach ($item in $Configuration) {
        if ($item -notin @('Debug', 'Release')) {
            throw "Unsupported build configuration: $item. Only Debug and Release are supported."
        }
    }

    $solutionPath = Join-Path $Root 'TongaPilot.sln'
    if (-not (Test-Path -LiteralPath $solutionPath -PathType Leaf)) {
        throw "Could not find the solution file: $solutionPath"
    }

    $null = Assert-TongaPilotRuntimeDll -Root $Root
    $scmArguments = @(Get-TongaPilotSourceControlArguments -Root $Root)

    foreach ($config in $Configuration) {
        if ($Clean) {
            Write-TongaPilotStep "Clean $config build output"
            $cleanArguments = @('clean', $solutionPath, '-c', $config)
            $cleanArguments += $scmArguments
            Invoke-TongaPilotProcess -FilePath $DotNetPath -ArgumentList $cleanArguments `
                -WorkingDirectory $Root -Description "Clean $config build output"
        }

        Write-TongaPilotStep "Build $config"
        $buildArguments = @('build', $solutionPath, '-c', $config)
        if ($NoRestore) {
            $buildArguments += '--no-restore'
        }
        $buildArguments += $scmArguments
        Invoke-TongaPilotProcess -FilePath $DotNetPath -ArgumentList $buildArguments `
            -WorkingDirectory $Root -Description "Build $config"
        Write-TongaPilotSuccess "$config build succeeded"
    }
}

function Invoke-TongaPilotOfflineTests {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root,
        [Parameter(Mandatory = $true)]
        [string]$Configuration
    )

    $testExe = Join-Path $Root "tests\TongaPilot.Tests\bin\$Configuration\net8.0-windows\TongaPilot.Tests.exe"
    if (-not (Test-Path -LiteralPath $testExe -PathType Leaf)) {
        throw "Could not find the $Configuration test runner: $testExe. Build it first."
    }

    $null = Assert-TongaPilotRuntimeDll -Root $Root

    Write-TongaPilotStep "Run $Configuration offline automated tests"
    Invoke-TongaPilotProcess -FilePath $testExe -WorkingDirectory $Root -Description "Run $Configuration offline tests"
    Write-TongaPilotSuccess "$Configuration offline tests passed"
}

function Invoke-TongaPilotUiSmokeCase {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Executable,
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments,
        [int]$TimeoutSeconds = 30
    )

    $existing = @(Get-Process -Name 'TongaPilotLauncher' -ErrorAction SilentlyContinue)
    if ($existing.Count -gt 0) {
        $processIds = ($existing | ForEach-Object { $_.Id }) -join ', '
        throw "Detected a running TongaPilotLauncher process (PID: $processIds). Close all launcher instances before running UI smoke tests to avoid false results caused by single-instance forwarding."
    }

    $resolvedExecutable = (Resolve-Path -LiteralPath $Executable).Path
    $argumentText = $Arguments -join ' '
    Write-Host "  > $resolvedExecutable $argumentText"

    $process = Start-Process -FilePath $resolvedExecutable -ArgumentList $Arguments `
        -WorkingDirectory (Split-Path -Parent $resolvedExecutable) -PassThru
    try {
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            try {
                if (-not $process.HasExited) {
                    $process.Kill()
                }
            }
            catch {
                # The process may exit on its own after the timeout; ignore cleanup errors and continue reporting the timeout.
            }
            $null = $process.WaitForExit(5000)
            throw "UI smoke test timed out (${TimeoutSeconds} seconds): $resolvedExecutable $argumentText. Make sure no TongaPilotLauncher instance is running."
        }

        $exitCode = $process.ExitCode
    }
    finally {
        $process.Dispose()
    }

    if ($exitCode -ne 0) {
        throw "UI smoke test failed (exit code $exitCode): $resolvedExecutable $argumentText"
    }
}

function Invoke-TongaPilotUiSmokeFile {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Executable,
        [string]$Label = '',
        [int]$TimeoutSeconds = 30
    )

    if (-not (Test-Path -LiteralPath $Executable -PathType Leaf)) {
        throw "Launcher executable not found: $Executable. Build or publish first."
    }

    $prefix = ''
    if (-not [string]::IsNullOrWhiteSpace($Label)) {
        $prefix = "${Label}: "
    }
    Write-TongaPilotStep "${prefix}UI smoke test"

    Invoke-TongaPilotUiSmokeCase -Executable $Executable -Arguments @('--ui-smoke-test') -TimeoutSeconds $TimeoutSeconds
    Invoke-TongaPilotUiSmokeCase -Executable $Executable -Arguments @('--ui-smoke-test', '--ui-smoke-tab=1') -TimeoutSeconds $TimeoutSeconds
    Invoke-TongaPilotUiSmokeCase -Executable $Executable -Arguments @('--ui-smoke-test', '--ui-smoke-tab=2') -TimeoutSeconds $TimeoutSeconds
    Write-TongaPilotSuccess "${prefix}UI smoke tests passed"
}

function Invoke-TongaPilotUiSmoke {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root,
        [Parameter(Mandatory = $true)]
        [string]$Configuration,
        [int]$TimeoutSeconds = 30
    )

    $launcherExe = Join-Path $Root "src\TongaPilot.App\bin\$Configuration\net8.0-windows\TongaPilotLauncher.exe"
    Invoke-TongaPilotUiSmokeFile -Executable $launcherExe -Label "Build output $Configuration" -TimeoutSeconds $TimeoutSeconds
}

function Get-TongaPilotPublishTargets {
    [CmdletBinding()]
    param(
        [ValidateSet('Both', 'FrameworkDependent', 'SelfContained')]
        [string]$Mode = 'Both'
    )

    $targets = @()
    if ($Mode -eq 'Both' -or $Mode -eq 'FrameworkDependent') {
        $targets += [pscustomobject]@{
            Name                 = 'Tonga-Pilot'
            SelfContained        = $false
            IncludeNativeLibraries = $false
        }
    }
    if ($Mode -eq 'Both' -or $Mode -eq 'SelfContained') {
        $targets += [pscustomobject]@{
            Name                 = 'Tonga-Pilot-selfcontained'
            SelfContained        = $true
            IncludeNativeLibraries = $true
        }
    }

    return $targets
}

function Remove-TongaPilotOutputDirectory {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root,
        [Parameter(Mandatory = $true)]
        [string]$OutputDirectory
    )

    $separator = [System.IO.Path]::DirectorySeparatorChar
    $trimChars = [System.Char[]]@($separator, [System.IO.Path]::AltDirectorySeparatorChar)
    $distRoot = [System.IO.Path]::GetFullPath((Join-Path $Root 'dist')).TrimEnd($trimChars)
    $target = [System.IO.Path]::GetFullPath($OutputDirectory).TrimEnd($trimChars)
    $allowedPrefix = $distRoot + $separator

    if (-not $target.StartsWith($allowedPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to clean a path outside the dist directory: $target"
    }

    if (Test-Path -LiteralPath $target) {
        Remove-Item -LiteralPath $target -Recurse -Force
        Write-TongaPilotSuccess "Cleaned dist\$([System.IO.Path]::GetFileName($target))"
    }
}

function Assert-TongaPilotArtifact {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root,
        [Parameter(Mandatory = $true)]
        [string]$OutputDirectory,
        [Parameter(Mandatory = $true)]
        [string]$ExpectedVersion
    )

    $exePath = Join-Path $OutputDirectory 'TongaPilotLauncher.exe'
    $dllPath = Join-Path $OutputDirectory 'Tonga.dll'
    if (-not (Test-Path -LiteralPath $exePath -PathType Leaf)) {
        throw "Published output is missing the launcher: $exePath"
    }
    if (-not (Test-Path -LiteralPath $dllPath -PathType Leaf)) {
        throw "Published output is missing Tonga.dll: $dllPath"
    }

    $actualVersion = [string](Get-Item -LiteralPath $exePath).VersionInfo.ProductVersion
    if ([string]::IsNullOrWhiteSpace($actualVersion)) {
        throw "Could not read launcher ProductVersion: $exePath"
    }
    $baseVersion = ($actualVersion.Trim() -split '\+', 2)[0]
    if ($baseVersion -ne $ExpectedVersion) {
        throw "Launcher version mismatch: expected $ExpectedVersion, actual $actualVersion ($exePath)."
    }

    $runtimeDllInfo = Assert-TongaPilotRuntimeDll -Root $Root
    $publishedDll = Get-Item -LiteralPath $dllPath
    if ($publishedDll.Length -ne $runtimeDllInfo.Length) {
        throw "Published Tonga.dll size mismatch: expected $($runtimeDllInfo.Length) bytes, actual $($publishedDll.Length) bytes ($dllPath)."
    }
    $actualHash = (Get-FileHash -LiteralPath $dllPath -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($actualHash -ne $runtimeDllInfo.Sha256) {
        throw "Published Tonga.dll hash mismatch: expected $($runtimeDllInfo.Sha256), actual $actualHash ($dllPath)."
    }

    $publishedName = Split-Path -Leaf $OutputDirectory
    Write-TongaPilotSuccess "Artifact validation passed: dist\$publishedName (version $ExpectedVersion, Tonga.dll SHA-256 $actualHash)"
}

function Invoke-TongaPilotPublish {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root,
        [Parameter(Mandatory = $true)]
        [string]$DotNetPath,
        [ValidateSet('Both', 'FrameworkDependent', 'SelfContained')]
        [string]$Mode = 'Both',
        [switch]$SkipClean
    )

    $projectPath = Join-Path $Root 'src\TongaPilot.App\TongaPilot.App.csproj'
    if (-not (Test-Path -LiteralPath $projectPath -PathType Leaf)) {
        throw "Could not find the App project file: $projectPath"
    }

    $version = Get-TongaPilotVersion -Root $Root
    $null = Assert-TongaPilotRuntimeDll -Root $Root
    $scmArguments = @(Get-TongaPilotSourceControlArguments -Root $Root)
    $targets = @(Get-TongaPilotPublishTargets -Mode $Mode)

    foreach ($target in $targets) {
        $distDirectory = Join-Path (Join-Path $Root 'dist') $target.Name
        if (-not $SkipClean) {
            Remove-TongaPilotOutputDirectory -Root $Root -OutputDirectory $distDirectory
        }

        Write-TongaPilotStep "Publish $($target.Name) (Release / win-x64)"
        $publishArguments = @('publish', $projectPath, '-c', 'Release', '-r', 'win-x64', '--self-contained')
        if ($target.SelfContained) {
            $publishArguments += 'true'
        }
        else {
            $publishArguments += 'false'
        }
        $publishArguments += '-p:PublishSingleFile=true'
        if ($target.IncludeNativeLibraries) {
            $publishArguments += '-p:IncludeNativeLibrariesForSelfExtract=true'
        }
        $publishArguments += @('-o', $distDirectory)
        $publishArguments += $scmArguments

        Invoke-TongaPilotProcess -FilePath $DotNetPath -ArgumentList $publishArguments `
            -WorkingDirectory $Root -Description "Publish $($target.Name)"
        Assert-TongaPilotArtifact -Root $Root -OutputDirectory $distDirectory -ExpectedVersion $version
    }
}

function Remove-TongaPilotRuntimeState {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Directory
    )

    foreach ($fileName in @('settings.json', 'launcher.log')) {
        $filePath = Join-Path $Directory $fileName
        if (Test-Path -LiteralPath $filePath -PathType Leaf) {
            Remove-Item -LiteralPath $filePath -Force
            Write-TongaPilotSuccess "Removed runtime state file: $fileName"
        }
    }
}
