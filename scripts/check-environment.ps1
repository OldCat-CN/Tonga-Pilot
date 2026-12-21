#requires -Version 5.1
[CmdletBinding()]
param(
    [string]$DotNetPath = 'dotnet'
)

. (Join-Path $PSScriptRoot 'common.ps1')

$root = Get-TongaPilotRoot -ScriptDirectory $PSScriptRoot
$warnings = 0

Write-TongaPilotStep '检查 Tonga-Pilot 构建环境'

if ([System.Environment]::OSVersion.Platform -ne [System.PlatformID]::Win32NT) {
    throw 'Tonga-Pilot 仅支持 Windows 10 / 11 x64。'
}
if (-not [System.Environment]::Is64BitOperatingSystem) {
    throw '需要 64 位 Windows（x64）。'
}
Write-TongaPilotSuccess 'Windows x64 环境通过'
Write-Host "  PowerShell：$($PSVersionTable.PSVersion)"

$dotnet = Resolve-TongaPilotDotNet -DotNetPath $DotNetPath
$dotnetVersion = & $dotnet --version
if ($LASTEXITCODE -ne 0) {
    throw "无法读取 dotnet 版本：$dotnet"
}
Write-Host "  dotnet：$dotnetVersion（$dotnet）"

$sdks = @(& $dotnet --list-sdks)
if ($LASTEXITCODE -ne 0) {
    throw '无法列出已安装的 .NET SDK。'
}
$supportedSdk = $null
foreach ($line in $sdks) {
    if ($line -match '^(?<major>\d+)\.') {
        if ([int]$Matches['major'] -ge 8) {
            $supportedSdk = $line
            break
        }
    }
}
if ($null -eq $supportedSdk) {
    throw '未找到 .NET 8 或更高版本的 SDK。请安装能够构建 net8.0-windows 的 .NET SDK。'
}
Write-TongaPilotSuccess ".NET SDK 可用：$supportedSdk"

$runtimes = @(& $dotnet --list-runtimes)
if ($LASTEXITCODE -ne 0) {
    throw '无法列出已安装的 .NET 运行时。'
}
$desktopRuntime = $null
foreach ($line in $runtimes) {
    if ($line -match '^Microsoft\.WindowsDesktop\.App\s+(?<major>\d+)\.') {
        if ([int]$Matches['major'] -ge 8) {
            $desktopRuntime = $line
            break
        }
    }
}
if ($null -eq $desktopRuntime) {
    $warnings++
    Write-Host '  WARN: 未检测到 Microsoft.WindowsDesktop.App 8+ 运行时；框架依赖版无法直接运行。仍可构建并发布自包含版。' -ForegroundColor Yellow
}
else {
    Write-TongaPilotSuccess ".NET Desktop Runtime 可用：$desktopRuntime"
}

$solutionPath = Join-Path $root 'TongaPilot.sln'
if (-not (Test-Path -LiteralPath $solutionPath -PathType Leaf)) {
    throw "找不到解决方案文件：$solutionPath"
}
Write-TongaPilotSuccess '解决方案文件存在'

$runtimeDllPath = Join-Path $root 'runtime\Tonga.dll'
if (-not (Test-Path -LiteralPath $runtimeDllPath -PathType Leaf)) {
    throw "缺少随附运行时文件：$runtimeDllPath。请从仓库恢复原始 Tonga.dll。"
}
$runtimeDll = Get-Item -LiteralPath $runtimeDllPath
$runtimeHash = (Get-FileHash -LiteralPath $runtimeDllPath -Algorithm SHA256).Hash
Write-TongaPilotSuccess "runtime\Tonga.dll 存在（$($runtimeDll.Length) 字节）"
Write-Host "  SHA-256：$runtimeHash"

$version = Get-TongaPilotVersion -Root $root
Write-TongaPilotSuccess "项目版本：$version（取自 TongaPilot.App.csproj 的 <Version>）"

$gitCommand = Get-Command -Name 'git' -ErrorAction SilentlyContinue
if ($null -eq $gitCommand) {
    $warnings++
    Write-Host '  WARN: 未检测到 Git；构建/发布脚本不会自动附加 SHA-256 Git 对象格式兼容参数。' -ForegroundColor Yellow
}
elseif (Test-TongaPilotSha256Repository -Root $root) {
    Write-Host '  Git 对象格式：sha256；构建/发布脚本会自动关闭 .NET 的源版本查询。'
}
else {
    Write-Host '  Git 对象格式：非 sha256 或无法识别；无需附加源版本查询兼容参数。'
}

Write-TongaPilotStep '环境检查完成'
if ($warnings -gt 0) {
    Write-Host "  提示：共有 $warnings 项警告，请根据上方输出确认。" -ForegroundColor Yellow
}
