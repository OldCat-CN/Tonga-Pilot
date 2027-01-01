#requires -Version 5.1
# Only dot-sourced by other scripts in this directory. Do not run directly.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Static runtime with the LAN, talent-reset, GameSettings and deployment-restriction patches.
# When upgrading Tonga.dll, build it reproducibly from the approved baseline, update this file,
# runtime/README.md and every document that records hashes, and document the source and validation results.
$script:TongaPilotExpectedRuntimeDllSize = 9451520
$script:TongaPilotExpectedRuntimeDllSha256 = 'E99C77BD88B72E2395795539DA62BC819920AFC2EBFFE16058DDF456C4770CAC'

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

function Build-TongaPilotFrostyBuilder {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root,
        [Parameter(Mandatory = $true)]
        [string]$DotNetPath
    )

    $projectPath = Join-Path $Root 'tools\TongaPilot.FrostyBuilder\TongaPilot.FrostyBuilder.csproj'
    if (-not (Test-Path -LiteralPath $projectPath -PathType Leaf)) {
        throw "Could not find the Frosty builder project: $projectPath"
    }

    $buildArguments = @('build', $projectPath, '-c', 'Release') + @(Get-TongaPilotSourceControlArguments -Root $Root)
    Write-TongaPilotStep 'Build embedded Frosty MOD builder'
    $null = Invoke-TongaPilotProcess -FilePath $DotNetPath -ArgumentList $buildArguments `
        -WorkingDirectory $Root -Description 'Build embedded Frosty MOD builder'

    $outputDirectory = Join-Path $Root 'tools\TongaPilot.FrostyBuilder\bin\Release\net472'
    $builderPath = Join-Path $outputDirectory 'TongaPilot.FrostyBuilder.exe'
    $configPath = Join-Path $outputDirectory 'TongaPilot.FrostyBuilder.exe.config'
    foreach ($required in @($builderPath, $configPath)) {
        if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
            throw "The embedded Frosty builder output is missing: $required"
        }
    }

    Write-TongaPilotSuccess 'Embedded Frosty MOD builder is ready'
    return [pscustomobject]@{
        BuilderPath = $builderPath
        ConfigPath  = $configPath
    }
}

function Copy-TongaPilotFrostyRuntime {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root,
        [Parameter(Mandatory = $true)]
        [string]$DestinationDirectory,
        [Parameter(Mandatory = $true)]
        [pscustomobject]$Builder
    )

    $sourceDirectory = Join-Path $Root 'runtime\Frosty'
    if (-not (Test-Path -LiteralPath $sourceDirectory -PathType Container)) {
        throw "The bundled Frosty runtime directory is missing: $sourceDirectory"
    }

    New-Item -ItemType Directory -Path $DestinationDirectory -Force | Out-Null
    Get-ChildItem -LiteralPath $sourceDirectory -Force | Copy-Item -Destination $DestinationDirectory -Recurse -Force
    Copy-Item -LiteralPath $Builder.BuilderPath `
        -Destination (Join-Path $DestinationDirectory 'TongaPilot.FrostyBuilder.exe') -Force
    Copy-Item -LiteralPath $Builder.ConfigPath `
        -Destination (Join-Path $DestinationDirectory 'TongaPilot.FrostyBuilder.exe.config') -Force
    $destinationBuilder = Join-Path $DestinationDirectory 'TongaPilot.FrostyBuilder.exe'
    $destinationSupport = Join-Path $DestinationDirectory 'FrostyModSupport.dll'
    $patchArguments = '--patch-support "' + $destinationSupport + '"'
    $patchProcess = Start-Process -FilePath $destinationBuilder -ArgumentList $patchArguments `
        -WorkingDirectory $DestinationDirectory -WindowStyle Hidden -Wait -PassThru
    if ($patchProcess.ExitCode -ne 0) {
        throw "Could not disable Frosty automatic launch and game-directory writes (exit code $($patchProcess.ExitCode))."
    }

    $required = @(
        'FrostyCore.dll',
        'FrostyModSupport.dll',
        'FrostySdk.dll',
        'Profiles\BFVSDK.dll',
        'TongaPilot.FrostyBuilder.exe',
        'TongaPilot.FrostyBuilder.exe.config'
    )
    foreach ($relativePath in $required) {
        $path = Join-Path $DestinationDirectory $relativePath
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "Published output is missing a required Frosty component: $path"
        }
    }

    $loaderPath = Join-Path $DestinationDirectory 'ThirdParty\CryptBase.dll'
    if (-not (Test-Path -LiteralPath $loaderPath -PathType Leaf)) {
        throw "Published output is missing the required game-side MOD loader: $loaderPath"
    }
    $loaderHash = (Get-FileHash -LiteralPath $loaderPath -Algorithm SHA256).Hash
    if ($loaderHash -ne '3E87682118E593F334BA665826E2A6AB85BA460F2E1FE95B173A7199863AD454') {
        throw "The published game-side MOD loader has an unexpected SHA-256: $loaderHash"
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

function Find-TongaPilotVcVars64 {
    [CmdletBinding()]
    param()

    $vswhereCandidates = @(
        (Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'),
        (Join-Path $env:ProgramFiles 'Microsoft Visual Studio\Installer\vswhere.exe')
    )
    foreach ($vswhere in $vswhereCandidates) {
        if ([string]::IsNullOrWhiteSpace($vswhere) -or -not (Test-Path -LiteralPath $vswhere -PathType Leaf)) {
            continue
        }

        $locations = @(& $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath 2>$null)
        foreach ($location in $locations) {
            $installation = ([string]$location).Trim()
            if ([string]::IsNullOrWhiteSpace($installation)) {
                continue
            }
            $vcvars = Join-Path $installation 'VC\Auxiliary\Build\vcvars64.bat'
            if (Test-Path -LiteralPath $vcvars -PathType Leaf) {
                return $vcvars
            }
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($env:VSINSTALLDIR)) {
        $vcvars = Join-Path $env:VSINSTALLDIR.TrimEnd('\') 'VC\Auxiliary\Build\vcvars64.bat'
        if (Test-Path -LiteralPath $vcvars -PathType Leaf) {
            return $vcvars
        }
    }

    throw 'The native lite startup shell requires the MSVC x64 build tools. Install Visual Studio 2022 Build Tools with the Desktop development with C++ workload.'
}

function Build-TongaPilotNativeStartup {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root,
        [Parameter(Mandatory = $true)]
        [string]$Version
    )

    if ($Version -notmatch '^(?<major>\d+)\.(?<minor>\d+)\.(?<patch>\d+)$') {
        throw "The native startup shell needs a MAJOR.MINOR.PATCH version: $Version"
    }
    $versionMajor = [int]$Matches['major']
    $versionMinor = [int]$Matches['minor']
    $versionPatch = [int]$Matches['patch']

    $vcvars = Find-TongaPilotVcVars64
    $projectDirectory = Join-Path $Root 'src\TongaPilot.Startup'
    $sourcePath = Join-Path $projectDirectory 'TongaPilot.Startup.cpp'
    $manifestPath = Join-Path $projectDirectory 'app.manifest'
    $iconPath = Join-Path $Root 'src\TongaPilot.App\Assets\launcher-icon.ico'
    foreach ($required in @($vcvars, $sourcePath, $manifestPath, $iconPath)) {
        if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
            throw "Native startup dependency not found: $required"
        }
    }

    $buildDirectory = Join-Path $projectDirectory 'obj\Release\win-x64'
    $outputDirectory = Join-Path $projectDirectory 'bin\Release\win-x64'
    if (Test-Path -LiteralPath $buildDirectory) {
        Remove-Item -LiteralPath $buildDirectory -Recurse -Force
    }
    New-Item -ItemType Directory -Path $buildDirectory -Force | Out-Null
    New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null

    $resourcePath = Join-Path $buildDirectory 'TongaPilot.Startup.res'
    $resourceSourcePath = Join-Path $buildDirectory 'TongaPilot.Startup.rc'
    $batchPath = Join-Path $buildDirectory 'build-native.cmd'
    $outputPath = Join-Path $outputDirectory 'TongaPilotLauncher.exe'
    if (Test-Path -LiteralPath $outputPath) {
        Remove-Item -LiteralPath $outputPath -Force
    }

    $escapedIcon = $iconPath.Replace('\', '\\')
    $escapedManifest = $manifestPath.Replace('\', '\\')
    $resourceLines = @(
        '#include <windows.h>',
        ('1 ICON "' + $escapedIcon + '"'),
        ('1 24 "' + $escapedManifest + '"'),
        '1 VERSIONINFO',
        (" FILEVERSION $versionMajor,$versionMinor,$versionPatch,0"),
        (" PRODUCTVERSION $versionMajor,$versionMinor,$versionPatch,0"),
        ' FILEFLAGSMASK 0x3fL',
        ' FILEFLAGS 0',
        ' FILEOS VOS_NT_WINDOWS32',
        ' FILETYPE VFT_APP',
        ' FILESUBTYPE 0',
        'BEGIN',
        ' BLOCK "StringFileInfo"',
        ' BEGIN',
        '  BLOCK "040904b0"',
        '  BEGIN',
        '   VALUE "CompanyName", "Tonga-Pilot"',
        '   VALUE "FileDescription", "Tonga-Pilot Native Startup"',
        ('   VALUE "FileVersion", "' + $Version + '"'),
        '   VALUE "InternalName", "TongaPilotLauncher"',
        '   VALUE "OriginalFilename", "TongaPilotLauncher.exe"',
        '   VALUE "ProductName", "Tonga-Pilot"',
        ('   VALUE "ProductVersion", "' + $Version + '"'),
        '  END',
        ' END',
        ' BLOCK "VarFileInfo"',
        ' BEGIN',
        '  VALUE "Translation", 0x0409, 1200',
        ' END',
        'END'
    )
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllLines($resourceSourcePath, $resourceLines, $utf8NoBom)

    $batchLines = @(
        '@echo off',
        ('call "' + $vcvars + '" >nul'),
        'if errorlevel 1 exit /b 1',
        ('rc.exe /nologo /fo "' + $resourcePath + '" "' + $resourceSourcePath + '"'),
        'if errorlevel 1 exit /b 1',
        ('cl.exe /nologo /std:c++20 /O1 /MT /EHsc /W4 /WX /utf-8 /DUNICODE /D_UNICODE /Fo"' + $buildDirectory + '\\" /Fe"' + $outputPath + '" "' + $sourcePath + '" "' + $resourcePath + '" /link /SUBSYSTEM:WINDOWS /MANIFEST:NO'),
        'exit /b %errorlevel%'
    )
    $ascii = New-Object System.Text.ASCIIEncoding
    [System.IO.File]::WriteAllLines($batchPath, $batchLines, $ascii)

    Write-TongaPilotStep "Build native lite startup shell ($Version)"
    $null = Invoke-TongaPilotProcess -FilePath 'cmd.exe' -ArgumentList @('/d', '/c', $batchPath) `
        -WorkingDirectory $Root -Description 'Build native lite startup shell'
    if (-not (Test-Path -LiteralPath $outputPath -PathType Leaf)) {
        throw "The native lite startup shell was not produced: $outputPath"
    }

    $actualVersion = ([string](Get-Item -LiteralPath $outputPath).VersionInfo.ProductVersion).Trim()
    if ($actualVersion -ne $Version) {
        throw "Native lite startup shell version mismatch: expected $Version, actual $actualVersion ($outputPath)."
    }

    $built = Get-Item -LiteralPath $outputPath
    Write-TongaPilotSuccess "Native lite startup ready: $($built.Length) bytes, version $Version"
    return $built.FullName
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
        [int]$TimeoutSeconds = 90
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
                # The native lite entry waits for its managed child in smoke
                # mode. Terminate only this smoke process tree on timeout.
                & taskkill.exe /PID $process.Id /T /F 2>$null | Out-Null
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
        [ValidateSet('Core', 'Full')]
        [string]$Profile = 'Core',
        [ValidateSet('popup', 'styles', 'settings-layout', 'release-notes', 'main-menu', 'lan-mode', 'bot-layout', 'server-rules')]
        [string[]]$Detail = @(),
        [int]$TimeoutSeconds = 90
    )

    if (-not (Test-Path -LiteralPath $Executable -PathType Leaf)) {
        throw "Launcher executable not found: $Executable. Build or publish first."
    }

    $prefix = ''
    if (-not [string]::IsNullOrWhiteSpace($Label)) {
        $prefix = "${Label}: "
    }
    $suite = $Profile.ToLowerInvariant()
    $arguments = @('--ui-smoke-test', "--ui-smoke-profile=$suite")
    if ($Detail.Count -gt 0) {
        $detailText = ($Detail | ForEach-Object { $_.ToLowerInvariant() } | Select-Object -Unique) -join ','
        $arguments += "--ui-smoke-detail=$detailText"
        $suite = "$suite+$detailText"
    }
    Write-TongaPilotStep "${prefix}UI smoke test ($suite)"

    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        Invoke-TongaPilotUiSmokeCase -Executable $Executable -Arguments $arguments -TimeoutSeconds $TimeoutSeconds
    }
    finally {
        $watch.Stop()
        Write-Host ("  UI smoke elapsed: {0:N2} s" -f $watch.Elapsed.TotalSeconds)
    }
    Write-TongaPilotSuccess "${prefix}UI smoke test passed ($suite)"
}

function Invoke-TongaPilotUiSmoke {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root,
        [Parameter(Mandatory = $true)]
        [string]$Configuration,
        [ValidateSet('Core', 'Full')]
        [string]$Profile = 'Core',
        [ValidateSet('popup', 'styles', 'settings-layout', 'release-notes', 'main-menu', 'lan-mode', 'bot-layout', 'server-rules')]
        [string[]]$Detail = @(),
        [int]$TimeoutSeconds = 90
    )

    $launcherExe = Join-Path $Root "src\TongaPilot.App\bin\$Configuration\net8.0-windows10.0.19041.0\win-x64\TongaPilotLauncher.exe"
    Invoke-TongaPilotUiSmokeFile -Executable $launcherExe -Label "Build output $Configuration" `
        -Profile $Profile -Detail $Detail -TimeoutSeconds $TimeoutSeconds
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
            ReleaseLabel         = 'lite'
            SelfContained        = $false
            PublishSingleFile    = $false
            IncludeNativeLibraries = $false
            UpdateFlavor         = 'framework-dependent'
        }
    }
    if ($Mode -eq 'Both' -or $Mode -eq 'SelfContained') {
        $targets += [pscustomobject]@{
            Name                 = 'Tonga-Pilot-selfcontained'
            ReleaseLabel         = 'full'
            SelfContained        = $true
            PublishSingleFile    = $true
            IncludeNativeLibraries = $true
            UpdateFlavor         = 'self-contained'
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
    if (-not (Test-Path -LiteralPath $exePath -PathType Leaf)) {
        throw "Published output is missing the launcher: $exePath"
    }

    # The framework-dependent release has exactly one launcher-owned payload
    # directory. A top-level runtime directory is the marker for that layout.
    $isLite = Test-Path -LiteralPath (Join-Path $OutputDirectory 'runtime') -PathType Container
    $runtimeDllPath = if ($isLite) {
        Join-Path $OutputDirectory 'runtime\Tonga.dll'
    }
    else {
        Join-Path $OutputDirectory 'Tonga.dll'
    }
    if (-not (Test-Path -LiteralPath $runtimeDllPath -PathType Leaf)) {
        throw "Published output is missing Tonga.dll: $runtimeDllPath"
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
    $publishedDll = Get-Item -LiteralPath $runtimeDllPath
    if ($publishedDll.Length -ne $runtimeDllInfo.Length) {
        throw "Published Tonga.dll size mismatch: expected $($runtimeDllInfo.Length) bytes, actual $($publishedDll.Length) bytes ($runtimeDllPath)."
    }
    $actualHash = (Get-FileHash -LiteralPath $runtimeDllPath -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($actualHash -ne $runtimeDllInfo.Sha256) {
        throw "Published Tonga.dll hash mismatch: expected $($runtimeDllInfo.Sha256), actual $actualHash ($runtimeDllPath)."
    }

    $managedAppDirectory = Join-Path $OutputDirectory 'runtime\app'
    if ($isLite) {
        $expectedRootEntries = @('runtime', 'TongaPilotLauncher.exe') | Sort-Object
        $actualRootEntries = @(Get-ChildItem -LiteralPath $OutputDirectory -Force |
            ForEach-Object { $_.Name } | Sort-Object)
        if (($actualRootEntries -join '|') -ne ($expectedRootEntries -join '|')) {
            throw "Framework-dependent publish root must contain only TongaPilotLauncher.exe and runtime; found: $($actualRootEntries -join ', ')"
        }

        $expectedRuntimeEntries = @('app', 'Tonga.dll') | Sort-Object
        $actualRuntimeEntries = @(Get-ChildItem -LiteralPath (Join-Path $OutputDirectory 'runtime') -Force |
            ForEach-Object { $_.Name } | Sort-Object)
        if (($actualRuntimeEntries -join '|') -ne ($expectedRuntimeEntries -join '|')) {
            throw "Framework-dependent runtime directory must contain only app and Tonga.dll; found: $($actualRuntimeEntries -join ', ')"
        }
        if (Test-Path -LiteralPath (Join-Path $managedAppDirectory 'Tonga.dll')) {
            throw "Framework-dependent managed payload unexpectedly contains a duplicate Tonga.dll."
        }

        $managedExecutable = Join-Path $managedAppDirectory 'TongaPilotLauncher.exe'
        if (-not (Test-Path -LiteralPath $managedExecutable -PathType Leaf)) {
            throw "Framework-dependent publish is missing the managed launcher entry: $managedExecutable"
        }
        $managedVersion = ([string](Get-Item -LiteralPath $managedExecutable).VersionInfo.ProductVersion).Trim()
        if (($managedVersion -split '\+', 2)[0] -ne $ExpectedVersion) {
            throw "Managed lite launcher version mismatch: expected $ExpectedVersion, actual $managedVersion ($managedExecutable)."
        }

        $requiredFiles = @(
            'TongaPilotLauncher.exe',
            'TongaPilotLauncher.dll',
            'TongaPilotLauncher.deps.json',
            'TongaPilotLauncher.runtimeconfig.json',
            'TongaPilotLauncher.pri',
            'TongaPilot.Core.dll',
            'TongaPilot.Application.dll',
            'Microsoft.WinUI.dll',
            'Microsoft.ui.xaml.dll',
            'Microsoft.UI.Xaml.Controls.dll',
            'Microsoft.WindowsAppRuntime.dll',
            'WinRT.Runtime.dll',
            'DWriteCore.dll',
            'Assets\launcher-icon.ico'
        )
        foreach ($required in $requiredFiles) {
            $requiredPath = Join-Path $managedAppDirectory $required
            if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf)) {
                throw "Framework-dependent publish is missing a required WinUI file: $requiredPath"
            }
        }
        $frostyDirectory = Join-Path $managedAppDirectory 'Frosty'
    }
    else {
        # Self-contained single-file layout: the managed and native WinUI
        # payload is embedded in the apphost executable inside the bundle.
        $priPath = Join-Path $OutputDirectory 'TongaPilotLauncher.pri'
        if (Test-Path -LiteralPath $priPath -PathType Leaf) {
            throw "Self-contained single-file publish unexpectedly left an external app PRI beside the bundled executable: $priPath"
        }
        $exeSize = (Get-Item -LiteralPath $exePath).Length
        # The trimmed full payload is about 148 MiB. Keep a lower bound that
        # still catches a missing WinUI/.NET payload after removing the unused
        # optional components.
        if ($exeSize -lt 140MB) {
            throw "Self-contained single-file executable is unexpectedly small ($exeSize bytes); the Windows App SDK payload may be missing: $exePath"
        }
        $frostyDirectory = Join-Path $OutputDirectory 'Frosty'
    }

    foreach ($required in @(
        'FrostyCore.dll',
        'FrostyModSupport.dll',
        'FrostySdk.dll',
        'Profiles\BFVSDK.dll',
        'TongaPilot.FrostyBuilder.exe',
        'TongaPilot.FrostyBuilder.exe.config'
    )) {
        $requiredPath = Join-Path $frostyDirectory $required
        if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf)) {
            throw "Published output is missing a required Frosty component: $requiredPath"
        }
    }

    $publishedFiles = @(Get-ChildItem -LiteralPath $OutputDirectory -Recurse -File -Force)
    $publishedBytes = ($publishedFiles | Measure-Object -Property Length -Sum).Sum

    if ($isLite) {
        # Keep this list in sync with TongaPilotUnusedWindowsAppSDKPayload in
        # TongaPilot.App.csproj. These components are copied by the Windows App
        # SDK/WinUI packages even though the launcher does not use them.
        $trimmedPayloadNames = @(
            'Microsoft.UI.Designer.dll',
            'Microsoft.UI.Xaml.Phone.dll',
            'Microsoft.UI.Xaml.Phone.dll.mui',
            'Microsoft.UI.pri',
            'Microsoft.UI.Xaml.Controls.pri',
            'Microsoft.WindowsAppRuntime.pri',
            'Microsoft.Windows.ApplicationModel.Background.UniversalBGTask.dll',
            'PushNotificationsLongRunningTask.ProxyStub.dll',
            'RestartAgent.exe',
            'DwmSceneI.dll',
            'Microsoft.Graphics.Display.dll',
            'Microsoft.Web.WebView2.Core.dll',
            'WebView2Loader.dll',
            'Microsoft.WindowsAppRuntime.Bootstrap.dll',
            'Microsoft.WindowsAppRuntime.Bootstrap.Net.dll',
            'map.html',
            'NoiseAsset_256x256_PNG.png',
            'Microsoft.Security.Authentication.OAuth.Projection.dll',
            'Microsoft.Windows.ApplicationModel.Background.Projection.dll',
            'Microsoft.Windows.ApplicationModel.DynamicDependency.Projection.dll',
            'Microsoft.Windows.ApplicationModel.WindowsAppRuntime.Projection.dll',
            'Microsoft.Windows.AppLifecycle.Projection.dll',
            'Microsoft.Windows.AppNotifications.Builder.Projection.dll',
            'Microsoft.Windows.AppNotifications.Projection.dll',
            'Microsoft.Windows.BadgeNotifications.Projection.dll',
            'Microsoft.Windows.Foundation.Projection.dll',
            'Microsoft.Windows.Management.Deployment.Projection.dll',
            'Microsoft.Windows.Media.Capture.Projection.dll',
            'Microsoft.Windows.PushNotifications.Projection.dll',
            'Microsoft.Windows.Security.AccessControl.Projection.dll',
            'Microsoft.Windows.Storage.Pickers.Projection.dll',
            'Microsoft.Windows.Storage.Projection.dll',
            'Microsoft.Windows.System.Power.Projection.dll',
            'Microsoft.Windows.System.Projection.dll'
        )
        $trimmedPayloadFiles = @($publishedFiles | Where-Object {
            $_.Extension -ieq '.winmd' -or $_.Name -in $trimmedPayloadNames
        })
        if ($trimmedPayloadFiles.Count -gt 0) {
            throw "Published output unexpectedly contains trimmed Windows App SDK/WinUI payload: $($trimmedPayloadFiles[0].FullName)"
        }
    }

    if ($publishedFiles.Count -gt 4096) {
        throw "Published output has $($publishedFiles.Count) files, exceeding the update package limit of 4096."
    }
    if ($publishedBytes -gt 512MB) {
        throw "Published output expands to $publishedBytes bytes, exceeding the update package limit of 512 MiB."
    }

    $legacyManagedFiles = @($publishedFiles | Where-Object { $_.Name -like 'TongaPilotLauncher.Managed.*' })
    if ($legacyManagedFiles.Count -gt 0) {
        throw "Published output contains a legacy managed launcher file: $($legacyManagedFiles[0].FullName)"
    }

    $debugSymbols = @($publishedFiles | Where-Object { $_.Extension -ieq '.pdb' })
    if ($debugSymbols.Count -gt 0) {
        throw "Published output unexpectedly contains debugging symbols: $($debugSymbols[0].FullName)"
    }

    $svgSources = @($publishedFiles | Where-Object { $_.Extension -ieq '.svg' })
    if ($svgSources.Count -gt 0) {
        throw "Published output unexpectedly contains design-only SVG sources: $($svgSources[0].FullName)"
    }

    # Tonga-Pilot only uses WinUI and DWrite. Keep AI, ML and Widgets runtime
    # payloads from creeping back in through the Windows App SDK metapackage.
    $excludedRuntimePattern = '^(?:onnxruntime.*\.dll|DirectML\.dll|Microsoft\.Windows\.AI(?:\..+)?|Microsoft\.Windows\.Widgets(?:\..+)?|Microsoft\.Windows\.Workloads(?:\..+)?|Microsoft\.Windows\.Vision(?:.*)?|Microsoft\.Windows\.SemanticSearch(?:.*)?|Microsoft\.Graphics\.Imaging(?:.*)?|Microsoft\.Graphics\.Internal\.Imaging(?:.*)?|Microsoft\.Windows\.PrivateCommon(?:\..+)?|Microsoft\.Windows\.Private\.Workloads(?:\..+)?|Microsoft\.ML\.OnnxRuntime\.dll|System\.Numerics\.Tensors\.dll|SessionHandleIPCProxyStub\.dll|NPUDetect\.dll|workloads(?:\..+)?\.json)$'
    $excludedRuntimeFiles = @($publishedFiles | Where-Object { $_.Name -match $excludedRuntimePattern })
    if ($excludedRuntimeFiles.Count -gt 0) {
        throw "Published output unexpectedly contains unused Windows App SDK AI/ML/Widgets payload: $($excludedRuntimeFiles[0].FullName)"
    }

    $muiFiles = @($publishedFiles | Where-Object { $_.Extension -ieq '.mui' })
    $outputPrefix = [System.IO.Path]::GetFullPath($OutputDirectory).TrimEnd('\') + '\'
    $muiPattern = if ($isLite) { '^runtime\\app\\(?:en-us|zh-CN)\\' } else { '^(?:en-us|zh-CN)\\' }
    foreach ($muiFile in $muiFiles) {
        $relativeMui = $muiFile.FullName.Substring($outputPrefix.Length)
        if ($relativeMui -notmatch $muiPattern) {
            throw "Published output contains a WinUI locale resource outside the retained launcher languages: $relativeMui"
        }
    }
    if ($isLite) {
        $muiCultures = @($muiFiles | ForEach-Object { $_.Directory.Name } | Sort-Object -Unique)
        if (($muiCultures -join ',') -ne 'en-us,zh-CN') {
            throw "Framework-dependent publish must contain WinUI locale resources only for en-us and zh-CN; found: $($muiCultures -join ', ')"
        }
        $depsText = Get-Content -LiteralPath (Join-Path $managedAppDirectory 'TongaPilotLauncher.deps.json') -Raw
        foreach ($excludedPackage in @('Microsoft.WindowsAppSDK.AI/', 'Microsoft.WindowsAppSDK.ML/', 'Microsoft.WindowsAppSDK.Widgets/')) {
            if ($depsText.Contains($excludedPackage)) {
                throw "Framework-dependent publish unexpectedly depends on $excludedPackage"
            }
        }
    }

    $publishedName = Split-Path -Leaf $OutputDirectory
    Write-TongaPilotSuccess "Artifact validation passed: dist\$publishedName (version $ExpectedVersion, $($publishedFiles.Count) files, $([math]::Round($publishedBytes / 1MB, 1)) MB, Tonga.dll SHA-256 $actualHash)"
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
    $frostyBuilder = Build-TongaPilotFrostyBuilder -Root $Root -DotNetPath $DotNetPath
    $scmArguments = @(Get-TongaPilotSourceControlArguments -Root $Root)
    $targets = @(Get-TongaPilotPublishTargets -Mode $Mode)

    foreach ($target in $targets) {
        $distDirectory = Join-Path (Join-Path $Root 'dist') $target.Name
        if (-not $SkipClean) {
            Remove-TongaPilotOutputDirectory -Root $Root -OutputDirectory $distDirectory
        }

        Write-TongaPilotStep "Publish $($target.Name) (Release / win-x64)"
        $stageDirectory = $null
        $publishOutputDirectory = $distDirectory
        if (-not $target.SelfContained) {
            $distParent = Split-Path -Parent $distDirectory
            $stageDirectory = Join-Path $distParent ('.TongaPilot-publish-' + [System.Guid]::NewGuid().ToString('N'))
            $publishOutputDirectory = Join-Path $stageDirectory 'runtime\app'
            New-Item -ItemType Directory -Path $publishOutputDirectory -Force | Out-Null
        }

        $publishArguments = @('publish', $projectPath, '-c', 'Release', '-r', 'win-x64', '--self-contained')
        if ($target.SelfContained) {
            $publishArguments += 'true'
        }
        else {
            $publishArguments += 'false'
        }
        $publishArguments += '-p:WindowsAppSDKSelfContained=true'
        $publishArguments += '-p:EnableMsixTooling=true'
        if ($target.PublishSingleFile) {
            $publishArguments += '-p:PublishSingleFile=true'
        }
        else {
            $publishArguments += '-p:PublishSingleFile=false'
        }
        if ($target.IncludeNativeLibraries) {
            $publishArguments += '-p:IncludeNativeLibrariesForSelfExtract=true'
        }
        $publishArguments += "-p:LauncherUpdateFlavor=$($target.UpdateFlavor)"
        $publishArguments += @('-o', $publishOutputDirectory)
        $publishArguments += $scmArguments

        try {
            Invoke-TongaPilotProcess -FilePath $DotNetPath -ArgumentList $publishArguments `
                -WorkingDirectory $Root -Description "Publish $($target.Name)"
            if (-not $target.SelfContained) {
                # Move the static runtime out of runtime\app. Bot sources are
                # downloaded only during installation and are never part of a release.
                Move-Item -LiteralPath (Join-Path $publishOutputDirectory 'Tonga.dll') `
                    -Destination (Join-Path $stageDirectory 'runtime\Tonga.dll')

                $nativeStartup = Build-TongaPilotNativeStartup -Root $Root -Version $version
                Copy-Item -LiteralPath $nativeStartup -Destination (Join-Path $stageDirectory 'TongaPilotLauncher.exe') -Force
            }

            $frostyDirectory = if ($target.SelfContained) {
                Join-Path $distDirectory 'Frosty'
            }
            else {
                Join-Path $publishOutputDirectory 'Frosty'
            }
            Copy-TongaPilotFrostyRuntime -Root $Root -DestinationDirectory $frostyDirectory -Builder $frostyBuilder

            if ($null -ne $stageDirectory) {
                if (Test-Path -LiteralPath $distDirectory) {
                    Remove-TongaPilotOutputDirectory -Root $Root -OutputDirectory $distDirectory
                }
                Move-Item -LiteralPath $stageDirectory -Destination $distDirectory
                $stageDirectory = $null
            }
        }
        finally {
            if ($null -ne $stageDirectory -and (Test-Path -LiteralPath $stageDirectory)) {
                Remove-Item -LiteralPath $stageDirectory -Recurse -Force
            }
        }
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
