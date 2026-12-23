#requires -Version 5.1
# 仅供 scripts 目录下的其他脚本点源引用，请勿直接运行本文件。
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# 随发布启动器一起分发的静态运行时（Tonga-Admin-V9 + tools/TongaLanPatch 的 LAN 与专长重置补丁）。
# 升级 Tonga.dll 时必须使用可复现的补丁构建，并在同一个经审核的改动中同步更新此处、
# runtime/README.md 和所有记录哈希的文档，并说明来源与验证结果。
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
        throw "找不到 dotnet 命令 '$DotNetPath'。请安装 .NET 8 SDK，或使用 -DotNetPath 指定 dotnet.exe 的完整路径。"
    }

    $pathProperty = $command.PSObject.Properties['Path']
    if ($null -eq $pathProperty) {
        throw "无法解析 dotnet 命令的路径：$DotNetPath。"
    }

    $resolvedPath = [string]$pathProperty.Value
    if ([string]::IsNullOrWhiteSpace($resolvedPath) -or -not (Test-Path -LiteralPath $resolvedPath -PathType Leaf)) {
        throw "dotnet 命令路径无效：$DotNetPath。"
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
        # .NET SDK 8 在 SHA-256 Git 对象格式仓库中读取源版本信息可能失败。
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
        throw "找不到 App 项目文件：$projectPath"
    }

    [xml]$project = Get-Content -LiteralPath $projectPath -Raw -Encoding UTF8
    $versionNode = $project.SelectSingleNode('/Project/PropertyGroup/Version')
    if ($null -eq $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
        throw "App 项目缺少可用的 <Version>：$projectPath"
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
        throw "缺少随附运行时文件：$runtimeDllPath。请从仓库恢复原始 Tonga.dll。"
    }

    $runtimeDll = Get-Item -LiteralPath $runtimeDllPath
    if ($runtimeDll.Length -ne $script:TongaPilotExpectedRuntimeDllSize) {
        throw "随附 runtime\Tonga.dll 大小不符：期望 $($script:TongaPilotExpectedRuntimeDllSize) 字节，实际 $($runtimeDll.Length) 字节（$runtimeDllPath）。该文件不应由普通改动替换；如确认升级运行时，必须同步更新 scripts/common.ps1、runtime/README.md 及相关文档。"
    }

    $actualHash = (Get-FileHash -LiteralPath $runtimeDllPath -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($actualHash -ne $script:TongaPilotExpectedRuntimeDllSha256) {
        throw "随附 runtime\Tonga.dll 哈希与固定值不一致：期望 $($script:TongaPilotExpectedRuntimeDllSha256)，实际 $actualHash（$runtimeDllPath）。该文件不应由普通改动替换；如确认升级运行时，必须同步更新 scripts/common.ps1、runtime/README.md 及相关文档。"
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
        throw "$Description 失败（退出码 $exitCode）。"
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
            throw "不支持的构建配置：$item。仅支持 Debug 或 Release。"
        }
    }

    $solutionPath = Join-Path $Root 'TongaPilot.sln'
    if (-not (Test-Path -LiteralPath $solutionPath -PathType Leaf)) {
        throw "找不到解决方案文件：$solutionPath"
    }

    $null = Assert-TongaPilotRuntimeDll -Root $Root
    $scmArguments = @(Get-TongaPilotSourceControlArguments -Root $Root)

    foreach ($config in $Configuration) {
        if ($Clean) {
            Write-TongaPilotStep "清理 $config 构建输出"
            $cleanArguments = @('clean', $solutionPath, '-c', $config)
            $cleanArguments += $scmArguments
            Invoke-TongaPilotProcess -FilePath $DotNetPath -ArgumentList $cleanArguments `
                -WorkingDirectory $Root -Description "清理 $config 构建输出"
        }

        Write-TongaPilotStep "构建 $config"
        $buildArguments = @('build', $solutionPath, '-c', $config)
        if ($NoRestore) {
            $buildArguments += '--no-restore'
        }
        $buildArguments += $scmArguments
        Invoke-TongaPilotProcess -FilePath $DotNetPath -ArgumentList $buildArguments `
            -WorkingDirectory $Root -Description "构建 $config"
        Write-TongaPilotSuccess "$config 构建成功"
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
        throw "找不到 $Configuration 测试运行器：$testExe。请先执行构建。"
    }

    $null = Assert-TongaPilotRuntimeDll -Root $Root

    Write-TongaPilotStep "运行 $Configuration 离线自动化测试"
    Invoke-TongaPilotProcess -FilePath $testExe -WorkingDirectory $Root -Description "运行 $Configuration 离线测试"
    Write-TongaPilotSuccess "$Configuration 离线测试通过"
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
        throw "检测到正在运行的 TongaPilotLauncher 进程（PID：$processIds）。请先关闭所有启动器实例，再运行 UI 冒烟测试，避免单实例转发造成误判。"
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
                # 进程可能在超时后自行退出，忽略清理异常，继续报告超时。
            }
            $null = $process.WaitForExit(5000)
            throw "UI 冒烟测试超时（${TimeoutSeconds} 秒）：$resolvedExecutable $argumentText。请确认没有正在运行的 TongaPilotLauncher 实例。"
        }

        $exitCode = $process.ExitCode
    }
    finally {
        $process.Dispose()
    }

    if ($exitCode -ne 0) {
        throw "UI 冒烟测试失败（退出码 $exitCode）：$resolvedExecutable $argumentText"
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
        throw "找不到启动器可执行文件：$Executable。请先构建或发布。"
    }

    $prefix = ''
    if (-not [string]::IsNullOrWhiteSpace($Label)) {
        $prefix = "${Label}："
    }
    Write-TongaPilotStep "${prefix}UI 冒烟测试"

    Invoke-TongaPilotUiSmokeCase -Executable $Executable -Arguments @('--ui-smoke-test') -TimeoutSeconds $TimeoutSeconds
    Invoke-TongaPilotUiSmokeCase -Executable $Executable -Arguments @('--ui-smoke-test', '--ui-smoke-tab=1') -TimeoutSeconds $TimeoutSeconds
    Invoke-TongaPilotUiSmokeCase -Executable $Executable -Arguments @('--ui-smoke-test', '--ui-smoke-tab=2') -TimeoutSeconds $TimeoutSeconds
    Write-TongaPilotSuccess "${prefix}UI 冒烟测试通过"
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
    Invoke-TongaPilotUiSmokeFile -Executable $launcherExe -Label "构建输出 $Configuration" -TimeoutSeconds $TimeoutSeconds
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
        throw "拒绝清理 dist 目录之外的路径：$target"
    }

    if (Test-Path -LiteralPath $target) {
        Remove-Item -LiteralPath $target -Recurse -Force
        Write-TongaPilotSuccess "已清理 dist\$([System.IO.Path]::GetFileName($target))"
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
        throw "发布产物缺少启动器：$exePath"
    }
    if (-not (Test-Path -LiteralPath $dllPath -PathType Leaf)) {
        throw "发布产物缺少 Tonga.dll：$dllPath"
    }

    $actualVersion = [string](Get-Item -LiteralPath $exePath).VersionInfo.ProductVersion
    if ([string]::IsNullOrWhiteSpace($actualVersion)) {
        throw "无法读取启动器 ProductVersion：$exePath"
    }
    $baseVersion = ($actualVersion.Trim() -split '\+', 2)[0]
    if ($baseVersion -ne $ExpectedVersion) {
        throw "启动器版本不一致：期望 $ExpectedVersion，实际 $actualVersion（$exePath）。"
    }

    $runtimeDllInfo = Assert-TongaPilotRuntimeDll -Root $Root
    $publishedDll = Get-Item -LiteralPath $dllPath
    if ($publishedDll.Length -ne $runtimeDllInfo.Length) {
        throw "发布产物 Tonga.dll 大小不一致：期望 $($runtimeDllInfo.Length) 字节，实际 $($publishedDll.Length) 字节（$dllPath）。"
    }
    $actualHash = (Get-FileHash -LiteralPath $dllPath -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($actualHash -ne $runtimeDllInfo.Sha256) {
        throw "发布产物 Tonga.dll 哈希与固定值不一致：期望 $($runtimeDllInfo.Sha256)，实际 $actualHash（$dllPath）。"
    }

    $publishedName = Split-Path -Leaf $OutputDirectory
    Write-TongaPilotSuccess "产物校验通过：dist\$publishedName（版本 $ExpectedVersion，Tonga.dll SHA-256 $actualHash）"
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
        throw "找不到 App 项目文件：$projectPath"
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

        Write-TongaPilotStep "发布 $($target.Name)（Release / win-x64）"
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
            -WorkingDirectory $Root -Description "发布 $($target.Name)"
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
            Write-TongaPilotSuccess "已移除运行期文件：$fileName"
        }
    }
}
