# CI 与合并验证

当前版本：`1.6.1`（最新 release 为 `1.6.0`）。

## 1. 工作流

- `.github/workflows/ci.yml`：`pull_request` 指向 `main` 或 `workflow_dispatch` 手动触发；一个 `verify` job 在 `windows-latest` 上安装/使用 .NET `8.0.x`，运行 `./scripts/verify.ps1 -Configuration Release`，只验证实际交付的 Release 配置，不重复整套 Debug 构建、测试和 UI 冒烟。成功后上传 `dist/` 作为工件 7 天；失败时先把 `%TEMP%\TongaPilot.UiSmoke.last.txt` 指向的隔离冒烟日志复制到 `ci-failure-logs/`，再随构建、发布和测试目录中的 `launcher.log` 一起上传，便于定位具体断言。`verify.ps1` 每次只在一个构建配置的构建输出上运行 `full`（有 Release 时用 Release，否则用首个所选配置），其余构建配置和两个发布目录只运行 `core` 冒烟。
- `.github/workflows/release.yml`：仅在 `v*.*.*` tag 推送时运行。先校验 tag 符合 `vX.Y.Z`、与 App csproj `<Version>` 一致，且 HEAD 是 `origin/main` 的祖先；随后运行默认参数的 `./scripts/verify.ps1`（完整验证 Debug 与 Release），写 `dist/SHA256SUMS.txt` 并上传 `dist/` 90 天。它不创建或发布 GitHub Release，也不创建 CNB Release；GitHub Release 仍由项目负责人手动发布。
- `.github/workflows/cnb-sync.yml`：在 `main` push、任意 tag push、`release` 的 `published`/`edited` 事件或 `workflow_dispatch` 手动触发时运行。它在 `ubuntu-latest` 上使用 HTTPS 和 GitHub 仓库 Secret `CNB`，将 `main`（仅快进）与全部 tag 推送到 CNB 只读镜像 `https://cnb.cool/OldCat-CN/Tonga-Pilot`；不同步其他分支，不强制覆盖 CNB 上分叉的历史。当前 GitHub 仓库是 SHA-256 对象格式而 CNB 只接受 SHA-1，工作流使用 `git fast-export` / `git fast-import` 生成 SHA-1 派生镜像：分支名、tag 名和文件内容保持一致，但 commit/tag 哈希与 GitHub 不同，GitHub 提交签名在 CNB 侧不再验证。令牌需要 `repo-code:rw`。
- `.github/workflows/cnb-release-sync.yml`：由 GitHub Release 的 `published`/`edited` 事件驱动，也可用 `workflow_dispatch` 输入已有 tag 手动同步（例如 `v1.4.0`）。它在 `windows-latest` 上读取 GitHub Release 当前元数据、正文和附件，下载附件后调用 `./scripts/publish-cnb-release.ps1 -Tag <tag> -Backfill -NotesPath <GitHub Release 正文> -ReleaseName <GitHub Release 标题>`，并同步 prerelease 状态；GitHub 标题为空或等于 tag 时，CNB 标题使用 `Tonga-Pilot <version>`，自定义标题原样镜像。只有 GitHub 当前 `releases/latest` 对应的版本会在 CNB 标记 latest。工作流使用 `GITHUB_TOKEN` 读取 GitHub Release，使用仓库 Secret `CNB`（需要 `repo-release:rw`）发布 CNB Release。
- `.github/workflows/cnb-release-reset.yml`：仅通过 `workflow_dispatch` 手动触发，必须输入 `RESET` 确认。它在 `windows-latest` 上运行 `./scripts/reset-cnb-releases.ps1`，删除指定 CNB 仓库的全部 Release（不删除 tag），用于按版本顺序整体重建 CNB Release；需要仓库 Secret `CNB` 且令牌具备 `repo-release:rw`。需要整体重建时先运行本工作流清空，再按版本从低到高逐个通过 `CNB Release Sync` 手动触发回填，使 CNB 页面按最新版本在前显示。
- 工作流不调用真实 BFV/RCON/LAN/更新源；WinUI 依赖从 NuGet 固定版本恢复。

## 2. `verify.ps1` 完整覆盖

默认完整入口在仓库根目录依次执行，任一步失败即非零退出；CI 用 `-Configuration Release` 只对 Release 执行下面第 2–4 步，发布本身仍固定为 Release：

1. 校验随附 `runtime\Tonga.dll` 的大小与 SHA-256（9,452,032 字节 / `33667F7693F0064DF1E92E738039AA10475A362AD641B31F97921F86FDA6FB19`）。
2. `Invoke-TongaPilotBuild`：按所选配置执行 `dotnet build TongaPilot.sln -c <Config>`（自动附加 SHA-256 Git 仓库的两个 SCM 属性）；默认构建 Debug 与 Release，CI 只构建 Release；预期 0 警告 0 错误。
3. 离线测试：`tests\TongaPilot.Tests\bin\<Config>\net8.0-windows\TongaPilot.Tests.exe` 对所选配置各跑一次；默认 Debug/Release 各 110 项通过（87 项 Core + 23 项 Application 回归，包含强制离线运行时门禁、自动离线握手与前端识别、运行时阵营标签、CNB 镜像回退、无清单时发布页入口仍可用、虚拟局域网网卡准入（含 `/32` 虚拟点对点网卡）、发现方式默认值与跨子网手动查询、匿名心跳请求契约与退避/恢复/超时，以及防火墙规则评估和开房前预检/提权流程，以及 MOD 清单/图标解析与回填/启动参数/内容寻址缓存/v2 安装清单与活动安装/平铺存储与旧目录迁移/拖入刷新/卸载清理/拖动排序/结构化进度回报与启动联接），CI 只运行 Release 的 110 项。
4. 构建输出 UI 冒烟：`src\TongaPilot.App\bin\<Config>\net8.0-windows10.0.19041.0\win-x64\TongaPilotLauncher.exe --ui-smoke-test`；默认对 Debug/Release 各运行一次，CI 只运行 Release。默认 `core` 档验证真实 WinUI 窗口首帧、启动 cloak 释放、启动/设置/帮助/MOD 管理/模组库页与未解锁返回流程、MOD 管理页两列结构（左侧本地插件目录的搜索框绑定、导入/打开目录/刷新按钮，右侧已安装插件管理与可拖动列表）和安装命令绑定、语言即时生效与草稿保持、固定深色 HUD、全部 13 个功能页视图 XAML 构造与正常关闭。每次验证会在所选构建配置中的一个（有 Release 时用 Release，否则用首个配置）追加 `--ui-smoke-profile=full`：HUD 样式与顶栏/底栏/页面边距几何、共享模板、设置页 4×2 等宽按钮、更新日志样张渲染、语言下拉完整弹层闭环、主菜单双战区命名元素、单/多变体游戏模式占位切换。所有布局/弹层/本地化/样张等待均为 16ms 条件轮询、单项 2 秒超时，成功和失败日志（以及脚本输出）记录耗时。冒烟首帧等待最多 20 秒（常规启动交接仍为 5 秒），单个冒烟进程的脚本超时默认 90 秒。`bot-layout` 以行为和结构断言为主，不校验像素级行列对齐、固定尺寸或默认窗口无滚动。
5. 发布：`Invoke-TongaPilotPublish -Mode Both` 生成 `dist\Tonga-Pilot`（lite：根原生引导器、受保护的 `bots\`、`runtime\app\` 托管主体与 `runtime\Tonga.dll`）与 `dist\Tonga-Pilot-selfcontained`（full：.NET 与 Windows App SDK 自包含单文件，根 `Tonga.dll` 与 `bots`）。lite 的原生引导器需要 MSVC x64 生成工具，`windows-latest` 已提供；CI 不安装运行时或启动 BFV。
6. 产物校验：`Assert-TongaPilotArtifact` 校验 exe 版本 1.6.1、lite `runtime\Tonga.dll` / full 根 `Tonga.dll` 大小与哈希、lite 根目录仅含引导器/`bots`/`runtime` 且 `runtime\app\` 含 `TongaPilotLauncher.exe/.dll/.pri/deps/runtimeconfig`、必要 WinUI 文件与图标，full 无外置 app DLL/PRI 且 exe ≥140 MB；两者文件数 ≤4096、展开大小 ≤512 MiB，并拒绝旧 `TongaPilotLauncher.Managed.*` 命名、已裁剪的 WinUI/Windows App SDK 可选载荷及非保留语言 MUI。
7. 发布目录 UI 冒烟：两个 `dist` 目录的 `TongaPilotLauncher.exe --ui-smoke-test`（只跑 `core`，覆盖真实发布布局下的启动、页面与全部功能页 XAML 构造；细节回归已在构建输出的 `full` 中完成）；结束后清理可能残留的根状态文件（冒烟本身不写真实用户目录）。

当前完整入口和 `-Configuration Release` 快速入口均在本机通过；`verify.ps1` 成功时以退出码 0 结束。

## 3. 本地等价命令

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify.ps1

# GitHub Actions 的 verify 等价命令
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify.ps1 -Configuration Release
```

或分步：

```powershell
.\scripts\build.ps1
.\scripts\test.ps1 -NoBuild
.\scripts\ui-smoke-test.ps1 -NoBuild                    # 默认 core
.\scripts\ui-smoke-test.ps1 -Configuration Release -Profile Full
.\scripts\ui-smoke-test.ps1 -Configuration Release -NoBuild -Detail popup,styles
.\scripts\publish.ps1 -Mode Both
# 发布目录冒烟可用 scripts\common.ps1 的 Invoke-TongaPilotUiSmokeFile，或直接：
.\dist\Tonga-Pilot\TongaPilotLauncher.exe --ui-smoke-test
.\dist\Tonga-Pilot-selfcontained\TongaPilotLauncher.exe --ui-smoke-test
```

- 仅修改文档/REDME/注释文本时不需要重新构建或运行验证；修改代码、测试、脚本、项目配置后必须完整验证并重新生成两个 dist 目录。
- `-Configuration` 默认同时验证 Debug 与 Release；`-SkipTests`、`-SkipUiSmoke`、`-SkipPublish` 只用于局部排错；CI/发布前不跳过。

## 4. 合并与发布守则

- 每个提交必须带已验证签名（SSH 签名，本地 `.git\ssh-allowed-signers` 验证）；未签名不得绕过，签名不可用时停止并报告需要的用户步骤。
- 推送到当前分支上游；未经明确要求不推送到 `main` 或其它分支，不强推、不重写远端历史。PR 只在明确要求时创建。
- 仓库 Secret `CNB` 只保存在 GitHub Actions 中；`CNB Mirror` 在 `main`、tag、GitHub Release 发布/编辑和手动触发时同步源码镜像；`CNB Release Sync` 在 GitHub Release 发布/编辑时同步 Release 镜像，也可手动指定 tag 回填。GitHub Release 仍按原有流程由负责人手动发布；CNB 是 SHA-1 派生只读分发镜像，不作为构建或更新包来源的权威仓库。
- 版本号只来自 `src\TongaPilot.App\TongaPilot.App.csproj` 的 `<Version>`；当前 `1.6.1`。`docs\releases\` 仅记录已发布 tag 的正式说明，未发布开发版本的变更要点与已完成验证写入 `docs\development\开发版本更新说明.md`。
- CI `verify` 为合入 `main` 的必需检查；tag release 仍只在负责人确认 dist 与源码一致后手动创建。

## 5. 自动检查边界

- 自动验证覆盖离线 Core/Application 单元行为、构建、lite/full 发布布局、lite 原生启动壳的普通启动与退出码透传、产物完整性与 WinUI 窗口/页面 XAML 冒烟；测试替身成功不替代真实游戏端到端验证。
- 真实 BFV 启动/注入/EAAC 临时改名恢复、真实 RCON、BOT 插件游戏内确认、在线目录/更新源网络访问、双机 LAN、跨显示器真实 DPI 移动与高对比度视觉检查默认不在自动/离线验证内，需要用户明确授权后在真实环境进行。
- 正式发布记录见 `docs/releases/`；未发布开发版本的验证摘要（如有）见 `docs/development/开发版本更新说明.md`。
