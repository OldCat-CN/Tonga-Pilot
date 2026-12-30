# Tonga-Pilot 脚本

本目录集中存放 Tonga-Pilot 的编译、测试、UI 冒烟测试、发布、清理和环境检查脚本。脚本会根据自身位置自动定位仓库根目录（`TongaPilot.sln` 所在目录），因此可以从任意工作目录调用，不需要先手动 `cd` 到仓库根目录。

> **安全范围**：这些脚本只执行 .NET 构建、离线自动化测试、启动器 UI 冒烟测试和发布，不会启动 Battlefield V、不会修改 EAAC 文件、不会连接真实 RCON 或公共目录，也不会调用 `--live-env`、`--rcon-probe`、`--inject-selftest` 等本机显式探针。

## 环境要求

- Windows 10 / 11 x64。
- PowerShell 5.1（Windows 自带）或 PowerShell 7+。
- .NET SDK 8.0 或更高版本，需能够构建 `net8.0-windows`；可先运行“环境检查”脚本。
- 发布 lite 需要 Visual Studio 2022 的 MSVC x64 生成工具（Desktop development with C++ 工作负载），用于编译不依赖 .NET 的原生启动壳；仅构建托管项目或只发布 full 不要求。`windows-latest` 运行器已自带。
- 仓库中存在 `runtime/Tonga.dll`；脚本只读取，并在构建、测试入口和发布前对照 `common.ps1` 中固定记录的大小与 SHA-256 校验它，不会修改或替换。普通改动不得替换该文件；确需升级时必须在同一审核改动中同步更新记录和文档。
- 两个发行版都随包携带 Windows App SDK 1.8 / WinUI 3 app-local 运行时。lite（框架依赖）是多文件目录，运行还需要本机 x64 .NET Runtime 8+，并由原生 `TongaPilotLauncher.exe` 在启动前检查、缺失时显示系统任务对话框；full（自包含）是单文件 exe，不需要另装 .NET 或 Windows App Runtime。Release ZIP 分别使用 `-win-x64-lite.zip` / `-win-x64-full.zip` 后缀，清单的 flavor 仍为 `framework-dependent` / `self-contained`。
- 可选：Git。若检测到仓库使用 SHA-256 Git 对象格式，脚本会自动为构建、清理和发布命令附加 `-p:EnableSourceControlManagerQueries=false -p:IncludeSourceRevisionInInformationalVersion=false`，避免部分 .NET SDK 8 版本读取源版本信息失败。
- 如果本机 PowerShell 执行策略阻止脚本，可使用：

  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify.ps1
  ```

## 快速开始

在仓库根目录执行：

```powershell
# 1. 检查环境（只读，可随时运行）
.\scripts\check-environment.ps1

# 2. 构建 Debug 和 Release
.\scripts\build.ps1

# 3. 运行 Debug 和 Release 的离线自动化测试（默认会先构建）
.\scripts\test.ps1

# 4. 发布 lite 和 full 的内部构建目录到 dist\ 下
.\scripts\publish.ps1

# 5. 提交前/发布前的完整验证（默认 Debug + Release）
.\scripts\verify.ps1

# PR CI 使用的快速验证（只验证交付的 Release 配置）
.\scripts\verify.ps1 -Configuration Release
```

脚本会把 `dotnet build` / `dotnet publish` 的完整参数和结果输出到控制台；任一命令失败时立即停止，并以非零退出码结束。

## 脚本一览

| 脚本 | 用途 | 默认行为 |
| --- | --- | --- |
| [build.ps1](build.ps1) | 编译解决方案 | 依次构建 Debug、Release |
| [test.ps1](test.ps1) | 运行离线自动化测试 | 先构建所选配置，再运行对应的 `TongaPilot.Tests.exe` |
| [ui-smoke-test.ps1](ui-smoke-test.ps1) | 启动器 UI 冒烟测试 | 先构建所选配置，再对每个配置运行一次 UI 冒烟（依次检查启动页、设置页、帮助页） |
| [publish.ps1](publish.ps1) | 发布发行版本 | 清理并发布 lite 多文件版和 full 单文件版；lite 同时编译并放入原生启动壳 |
| [package-release.ps1](package-release.ps1) | 生成 GitHub Release 资产 | 使用 `dist\` 中已发布的两种版本和 `docs\releases\v<version>.md` 生成 ZIP、更新清单与校验和 |
| [publish-cnb-release.ps1](publish-cnb-release.ps1) | 发布 CNB Release | 使用 `dist\release` 资产与 `CNB_TOKEN` 创建或更新 CNB 同名 Release 并上传附件 |
| [reset-cnb-releases.ps1](reset-cnb-releases.ps1) | 清空 CNB Release | 在确认后删除全部 CNB Release，保留 Git 分支与 tag，用于按顺序重建镜像 |
| [verify.ps1](verify.ps1) | 完整验证流程 | 默认构建、测试、UI 冒烟 Debug 和 Release，并发布、校验两种发行版 |
| [clean.ps1](clean.ps1) | 清理构建输出 | 对 Debug、Release 执行 `dotnet clean` |
| [check-environment.ps1](check-environment.ps1) | 检查构建环境 | 只读检查平台、PowerShell、SDK、运行时、版本和 `Tonga.dll` |
| [common.ps1](common.ps1) | 脚本公共函数 | 由其他脚本点源引用，不直接运行 |

### 通用参数

除 `common.ps1` 外，脚本均支持 `-DotNetPath`，默认值为 `dotnet`。若 `dotnet` 不在 `PATH` 中，可传入完整路径：

```powershell
.\scripts\build.ps1 -DotNetPath 'C:\Program Files\dotnet\dotnet.exe'
```

`build.ps1`、`test.ps1`、`ui-smoke-test.ps1` 的 `-Configuration` 接受 `Debug`、`Release` 或数组，默认是两者：

```powershell
.\scripts\build.ps1 -Configuration Debug
.\scripts\build.ps1 -Configuration Debug, Release
.\scripts\test.ps1 -Configuration Release -NoBuild
```

## 各脚本说明

### build.ps1

默认构建 Debug 和 Release。构建前后会使用与手动命令相同的解决方案和配置，不修改 `<Version>` 或项目配置。

| 参数 | 说明 |
| --- | --- |
| `-Configuration` | `Debug`、`Release` 或两者，默认两者 |
| `-Clean` | 构建前先对每个配置执行 `dotnet clean` |
| `-NoRestore` | 构建时传入 `--no-restore`，适用于已还原依赖的环境 |
| `-DotNetPath` | dotnet 可执行文件或命令名 |

```powershell
.\scripts\build.ps1
.\scripts\build.ps1 -Configuration Release
.\scripts\build.ps1 -Clean
```

### test.ps1

先构建所选配置，再运行对应输出的离线测试运行器。该测试项目是自包含控制台程序，**不是** xUnit/NUnit，因此脚本不使用 `dotnet test`。

| 参数 | 说明 |
| --- | --- |
| `-Configuration` | 参与的配置，默认 Debug 和 Release |
| `-NoBuild` | 跳过构建，直接运行已存在的测试运行器 |
| `-DotNetPath` | dotnet 可执行文件或命令名 |

```powershell
.\scripts\test.ps1
.\scripts\test.ps1 -Configuration Debug
.\scripts\test.ps1 -Configuration Debug -NoBuild
```

### ui-smoke-test.ps1

对所选配置的 `TongaPilotLauncher.exe` 各运行一次 `--ui-smoke-test`，默认是轻量的 `core` 档：

- `core`：测试进程先创建隔离的临时 `AppPaths`，等待真实 WinUI 3 主窗口与 XAML 布局就绪，随后依次显示启动页、设置页和帮助页，验证未解锁时的返回流程、语言即时切换、草稿保持、固定深色 HUD、正常关闭，并以不导航、不解锁的方式构造全部 13 个功能页视图检查 XAML 资源。等待使用条件轮询（单条件 2 秒超时），不再用固定的毫秒延时等布局或弹层；脚本会为每次运行打印 elapsed。
- `--ui-smoke-profile=full`（脚本 `-Profile Full`）在 `core` 之上追加全部细节回归：HUD 样式/模板、底栏/标题栏/页面边距几何、设置页操作区等宽按钮、更新日志样张、语言下拉完整弹层闭环、主菜单双战区命名元素、游戏模式单/多变体占位、Bot 行为双栏对账布局与草稿保存。`--ui-smoke-detail=popup,styles,settings-layout,release-notes,main-menu,lan-mode,bot-layout,server-rules`（脚本 `-Detail`，可多选）只追加对应分组：`popup` 对应 `HudComboBox`/语言下拉，`styles` 对应 `App.xaml`/共享控件/底栏/标题栏/页面边距、在线与局域网房间详情的固定页头与右卡内滚动结构、LAN 房间控制三列等宽工具卡结构，以及轮换页固定双卡、队列视口、空位绑定、静态装饰与主槽位按钮位置，`settings-layout` 对应设置页操作区，`release-notes` 对应 `ReleaseNotesView`/更新日志，`main-menu` 对应主菜单双战区，`lan-mode` 对应 `LanHostViewModel` 模式变体，`bot-layout` 对应 `BotBehaviorPage` 的两列对账板、分类页签、当前值/草稿行与滑块实体化、双方/单队独立值、两队不一致时隐藏当前值并保留统一目标草稿、恢复默认只标记与当前有效值不同的项、草稿/当前值分离及保存同步，`server-rules` 对应独立服务器设置页的三列等高分栏、49 项实体化、待保存汇总更新、回合时间滑块与数字框双向同步和宽度稳定检查。`bot-layout` 与 `server-rules` 不校验像素级行列对齐、固定尺寸、范围下拉宽度或默认窗口无滚动。改到共享资源或共享控件时建议直接跑 `Full`。
- `--ui-smoke-page=start|settings|help`（与 `--ui-smoke-test` 一起使用）可以只检查指定外壳页（多个用逗号分隔）；默认检查全部三个外壳页。它只裁外壳页循环，不替代 `core`/`full` 档。
- 冒烟模式不读取真实用户配置/游戏目录，不连接 BFV/RCON/LAN，跳过自动更新/Bot 插件联网检查和真实游戏扫描；成功的临时目录会被删除，失败时保留并把路径写入 `%TEMP%\TongaPilot.UiSmoke.last.txt`。`verify.ps1` 只在所选构建配置中的一个（有 Release 时用 Release）运行 `full`，其余构建配置和两个发布目录只运行 `core`。

默认先构建；超时会终止本次启动的进程并报错。

| 参数 | 说明 |
| --- | --- |
| `-Configuration` | 参与的配置，默认 Debug 和 Release |
| `-NoBuild` | 跳过构建，直接使用已有输出 |
| `-Profile` | `Core`（默认）或 `Full`；`Full` 追加全部细节回归 |
| `-Detail` | 在 `core` 上只追加 `popup`、`styles`、`settings-layout`、`release-notes`、`main-menu`、`lan-mode`、`bot-layout`、`server-rules` 中的一个或多个分组 |
| `-TimeoutSeconds` | 单个冒烟用例的超时，默认 90 秒，范围 5–300 |
| `-DotNetPath` | dotnet 可执行文件或命令名 |

```powershell
.\scripts\ui-smoke-test.ps1
.\scripts\ui-smoke-test.ps1 -Configuration Debug -NoBuild
```

> UI 冒烟只验证窗口启动、外壳就绪、启动页/设置页/帮助页、全部功能页 XAML 构造、主题/语言切换和退出，不启动 BFV、不注入、不连接 RCON。脚本会在启动前检测正在运行的 `TongaPilotLauncher` 进程并拒绝继续，避免单实例转发或竞争造成误判；脚本只会终止自己启动且超时的冒烟进程，不会结束用户已有的启动器实例。

### publish.ps1

在 Release 配置下执行 win-x64 的 WinUI 3 发布。默认清理并重新生成两个目录，避免混入旧产物：

| 模式 | 输出目录 | 说明 |
| --- | --- | --- |
| lite（框架依赖） | `dist\Tonga-Pilot` | .NET 框架依赖的多文件目录（需本机 x64 .NET Runtime 8+），Windows App SDK 1.8 app-local 自包含；根目录为原生引导器 `TongaPilotLauncher.exe` 和 `runtime\`，真正的 WinUI 主体位于 `runtime\app\TongaPilotLauncher.exe`，随附运行时位于 `runtime\Tonga.dll` |
| full（自包含） | `dist\Tonga-Pilot-selfcontained` | .NET 与 Windows App SDK 均自包含的单文件 exe，同目录保留 `Tonga.dll`，不包含 Bot 源码包 |

`Tonga.dll` 始终是外部伴随文件，不会被嵌入单文件 exe；lite 中位于 `runtime\Tonga.dll`，full 中位于根目录 `Tonga.dll`。App 直接引用 Windows App SDK 1.8 的 WinUI/DWrite 组件包而不使用元包；发布按 `TongaPilot.App.csproj` 的显式名单同步裁剪 lite 与 full 中未使用的 WinUI/Windows App SDK 可选 DLL、`.winmd`、PRI、Phone MUI、WebView2 原生载荷、`RestartAgent.exe`、地图与噪声资源，不携带 AI/ML/Widgets 运行时；WinUI 的 `.mui` 只保留 `en-us`、`zh-CN` 的 `Microsoft.ui.xaml.dll.mui`，PDB、SVG 设计源不进入发布包。lite 先把 App 发布到暂存 `runtime\app\`，再把 `Tonga.dll` 移到 `runtime\`，并由 `Build-TongaPilotNativeStartup` 用 MSVC 把 `src\TongaPilot.Startup\TongaPilot.Startup.cpp` 编译为根 `TongaPilotLauncher.exe`，最后整体切换到 `dist\Tonga-Pilot`。产物校验要求 lite 根目录恰为引导器和 `runtime`，`runtime\app\` 中 `TongaPilotLauncher.exe/.dll/.deps.json/.runtimeconfig.json/.pri`、Core/Application DLL、关键 WinUI 原生 DLL、`DWriteCore.dll` 与图标齐全，拒绝旧 `TongaPilotLauncher.Managed.*` 和已裁剪载荷。full 校验外置 app DLL/PRI 不存在且单文件 exe 达到大小阈值。两种版本都检查版本与项目 `<Version>` 一致、随附 `Tonga.dll` 大小/SHA-256、文件数 ≤4096、展开大小 ≤512 MiB，并拒绝 PDB、SVG、已排除的 AI/ML/Widgets 载荷及保留语言之外的 `.mui`。

| 参数 | 说明 |
| --- | --- |
| `-Mode` | `Both`（默认）、`FrameworkDependent`、`SelfContained` |
| `-SkipClean` | 跳过发布前预清理；full 直接写入现有目录，lite 仍完整暂存后替换发布目录；一般不建议使用 |
| `-DotNetPath` | dotnet 可执行文件或命令名 |

```powershell
.\scripts\publish.ps1
.\scripts\publish.ps1 -Mode FrameworkDependent
.\scripts\publish.ps1 -Mode SelfContained
```

> `publish.ps1` 会删除仓库 `dist\` 下对应的两个已知输出目录后再发布。请不要把需要保留的个人文件放在这些目录中。`dist\` 本身不入库，release tag 与对外分发仍由项目负责人按仓库规则处理。

### package-release.ps1

读取 `dist\Tonga-Pilot` 和 `dist\Tonga-Pilot-selfcontained` 中已生成的发布目录，校验启动器版本、随附 `Tonga.dll` 与发布产物，然后在 `dist\release`（或 `-OutputDirectory` 指定的目录）生成 `Tonga-Pilot-<version>-win-x64-lite.zip`、`Tonga-Pilot-<version>-win-x64-full.zip`、`update-manifest.json` 和 `SHA256SUMS.txt`。清单的 `flavor` 仍分别是 `framework-dependent` / `self-contained`，`file` 指向新的 lite/full 文件名。lite ZIP 用根引导器、`runtime/Tonga.dll` 与 `runtime/app/*` 组成新布局；full ZIP 保持根 `Tonga.dll`。脚本不重新构建、不发布，也不修改源码或两个发布目录。

| 参数 | 说明 |
| --- | --- |
| `-NotesPath` | 可选的单版本 Markdown 更新说明文件；省略时默认读取当前版本的 `docs\releases\v<version>.md`（兼容不带 `v` 的文件名） |
| `-EnglishNotesPath` | 可选的单独英文说明文件，覆盖说明文件中的英文段 |
| `-OutputDirectory` | 输出目录，默认为 `dist\release`；必须位于仓库 `dist\` 内，且不得与发布目录重叠 |

`docs\releases\v<version>.md` 即该版本已发布的 GitHub Release 正文，也是发布脚本的默认说明来源：简体中文在前，`<!-- English -->` 标记后为英文。脚本按标记拆出中英文写入更新清单的 `notesI18n`，并在任一段缺少标题时补上 `# Tonga-Pilot <version>`。清单固定发布 `schemaVersion` 2，只写 `notesI18n`，不写旧字段 `notes`；写出后会自检版本、字段集合和两种语言的字符串条目。脚本不生成单独的 Release 正文文件，也不从 `docs\releases\版本更新说明.md` 的汇总章节截取正文。

```powershell
.\scripts\package-release.ps1
.\scripts\package-release.ps1 -NotesPath .\docs\releases\v1.4.0.md
```

> 打包不会创建或改写发布 tag。`NotesPath` 与当前项目版本不一致时，脚本不会自动改写说明中的版本标题；发布时请确认说明文件、发布文件和项目 `<Version>` 对应同一 release。

### publish-cnb-release.ps1

由 `.github/workflows/cnb-release-sync.yml` 在 GitHub Release `published`/`edited` 或手动同步时调用，读取 `dist\release` 中从 GitHub Release 下载的资产，校验版本、说明、文件名和 SHA-256 后，在 CNB 创建或更新同名 Release 并上传附件。默认正文使用 `docs\releases\v<version>.md`，工作流会传入 GitHub Release 当前正文与标题（标题为空或等于 tag 时使用 `Tonga-Pilot <version>`）；源仓库为 SHA-256 时脚本不会直接推送 SHA-256 tag，而是等待 `CNB Mirror` 写入 SHA-1 派生 tag（最多等待 10 分钟）；SHA-1 仓库则在缺少 tag 时以 HTTPS 与 `CNB_TOKEN` 推送，不强制覆盖分叉的 tag 历史。附件已存在且 SHA-256 一致时跳过，否则请求覆盖上传；上传后回读 Release，校验附件名称、大小以及接口提供的 SHA-256。`-Backfill` 用于从 GitHub Release 回填/同步资产：允许旧的 framework-dependent/self-contained ZIP 名称，不要求 tag 与当前项目版本或 HEAD 一致；工作流只在 tag 是 GitHub 当前 latest Release 时标记 CNB latest，其他版本传入 `-NotLatest`。

| 参数 | 说明 |
| --- | --- |
| `-Tag` | 必填，`vMAJOR.MINOR.PATCH` 形式的发布 tag，必须与项目 `<Version>` 及说明文件一致 |
| `-Repository` | CNB 仓库 slug，默认 `OldCat-CN/Tonga-Pilot` |
| `-ApiEndpoint` | CNB OpenAPI 地址，默认 `https://api.cnb.cool` |
| `-RepositoryUrl` | CNB Git 仓库地址，默认 `https://cnb.cool/OldCat-CN/Tonga-Pilot` |
| `-ValidateOnly` | 只校验 tag、说明文件和本地资产，不访问 CNB，也不需要 `CNB_TOKEN` |
| `-Backfill` | 回填已有 GitHub Release 的资产；接受当前 lite/full 或旧 framework-dependent/self-contained ZIP 名称，不要求 tag 与当前项目版本或 HEAD 一致 |
| `-NotLatest` | 不把 CNB Release 标记为最新版本；回填历史版本时使用 |
| `-NotesPath` | 可选正文文件，覆盖默认的 `docs\releases\v<version>.md`；Release Sync 使用 GitHub Release 当前正文 |
| `-ReleaseName` | 可选 CNB Release 标题，默认 `Tonga-Pilot <version>`；Release Sync 使用 GitHub Release 当前标题 |
| `-Prerelease` | 将 CNB Release 标记为预发布版本 |

运行前需要在环境中设置 `CNB_TOKEN`（GitHub Actions 中来自仓库 Secret `CNB`）；令牌需要 `repo-code:rw` 与 `repo-release:rw`。脚本不会输出令牌。

### reset-cnb-releases.ps1

由 `.github/workflows/cnb-release-reset.yml` 在手动 `workflow_dispatch` 并输入 `RESET` 后调用，读取 `CNB_TOKEN`，列出并删除 `OldCat-CN/Tonga-Pilot` 的全部 CNB Release，再确认列表为空；不删除 Git 分支或 tag，也不影响 GitHub Release。用于清理后按版本从低到高逐个重新回填 CNB Release；CNB 页面按发布时间倒序展示。

| 参数 | 说明 |
| --- | --- |
| `-Repository` | CNB 仓库 slug，默认 `OldCat-CN/Tonga-Pilot` |
| `-ApiEndpoint` | CNB OpenAPI 地址，默认 `https://api.cnb.cool` |

运行前需要在环境中设置 `CNB_TOKEN`（GitHub Actions 中来自仓库 Secret `CNB`）；令牌需要 `repo-release:rw`。脚本不会输出令牌。

### verify.ps1

完整验证流程（默认 Debug 和 Release；可用 `-Configuration Release` 只验证实际交付配置），依次执行：

1. 校验 `runtime/Tonga.dll` 与固定大小、SHA-256 一致；
2. 构建所选配置（默认 Debug 和 Release）；
3. 在所选配置下运行离线自动化测试；
4. 在所选配置下各运行一次 UI 冒烟（隔离数据目录，检查 HUD 外壳、启动页/设置页/帮助页、语言、全部功能页 XAML 构造与关闭）；
5. 清理并发布 lite 与 full；lite 同时编译原生启动壳；
6. 校验两个发布目录的启动器版本、lite 原生与托管入口、关键 WinUI 文件/布局和 `Tonga.dll` 大小、固定哈希、文件数与展开大小；
7. 对两个发布版各运行一次同样的 UI 冒烟；
8. 清理发布版冒烟可能残留的根 `settings.json`、`launcher.log`（新冒烟自身使用临时隔离目录）。

| 参数 | 说明 |
| --- | --- |
| `-Configuration` | `Debug`、`Release` 或两者，默认两者；GitHub Actions 的 `verify` job 使用 `Release` |
| `-SkipTests` | 跳过离线自动化测试 |
| `-SkipUiSmoke` | 跳过所选配置和发布版的 UI 冒烟测试 |
| `-SkipPublish` | 跳过发布及发布产物校验 |
| `-DotNetPath` | dotnet 可执行文件或命令名 |

```powershell
.\scripts\verify.ps1
.\scripts\verify.ps1 -Configuration Release
.\scripts\verify.ps1 -SkipPublish
```

该脚本用于本地和 CI 的离线验证，不执行真实 BFV、EAAC、RCON 或双机局域网验证。GitHub Actions 的 `CI` 工作流使用 `verify.ps1 -Configuration Release` 作为 `verify` 必需检查，避免在每次 PR 中重复整套 Debug 构建、测试和 UI 冒烟；手动执行默认参数仍会完整验证 Debug 与 Release。分支保护和工作流说明见 [CI 与合并验证](../docs/CI与合并验证.md)。

### clean.ps1

默认只对 Debug、Release 执行 `dotnet clean`。`-IncludeDist` 会额外删除 `dist\Tonga-Pilot` 和 `dist\Tonga-Pilot-selfcontained` 两个发布输出目录；不会删除 `runtime\Tonga.dll`、源码或其他目录。

| 参数 | 说明 |
| --- | --- |
| `-Configuration` | `All`（默认）、`Debug`、`Release` |
| `-IncludeDist` | 同时清理两个已知发布输出目录 |
| `-DotNetPath` | dotnet 可执行文件或命令名 |

```powershell
.\scripts\clean.ps1
.\scripts\clean.ps1 -Configuration Debug
.\scripts\clean.ps1 -IncludeDist
```

### check-environment.ps1

只读检查脚本：输出操作系统/x64、PowerShell 版本、dotnet 路径与版本、可用的 .NET 8+ SDK、.NET Runtime 状态、项目版本、`runtime/Tonga.dll` 的大小与 SHA-256，并对照固定记录校验；还会报告是否检测到 SHA-256 Git 对象格式和 Visual Studio/MSVC x64 工具链。缺少 Microsoft.NETCore.App 8+、Git 或 MSVC 时给出警告而不是错误，因为仍可构建或发布 full；Windows App SDK 1.8 / WinUI 3 运行时在两版中均为 app-local 自包含。运行时文件大小或哈希不符则直接失败。

```powershell
.\scripts\check-environment.ps1
```

### common.ps1

公共函数集合，供其他脚本点源引用。它集中处理仓库根目录定位、`dotnet` 解析、`<Version>` 读取、`Tonga.dll` 固定大小/哈希校验、Git 对象格式兼容参数、进程执行、构建、测试、UI 冒烟、发布、产物校验和受限的发布目录清理。请勿直接执行该文件。

## 退出码与构建产物

- 成功时退出码为 0；任一构建、测试、UI 冒烟、发布或校验步骤失败时脚本立即停止，并以非零退出码退出。
- 版本号始终从 `src\TongaPilot.App\TongaPilot.App.csproj` 的 `<Version>` 读取，脚本不重复硬编码版本号。
- Debug/Release 输出仍位于各项目的 `bin\` 目录；脚本不会手工修改 `bin\`、`obj\` 或 `dist\` 中的文件，只通过 `dotnet` 命令生成，或清理上述已知输出目录。
- 在启动器目录或发布目录中运行过启动器后，可能生成 `settings.json`、`launcher.log` 等运行期文件。打包或提交前应确认这些文件不在发布物中；`verify.ps1` 会在发布版 UI 冒烟后清理它们。
- 详细手动命令、项目配置、自动化范围和常见排错仍见 [编译与构建](../docs/编译与构建.md)。


## Bot 源码离线核对

启动器安装或更新人机插件时，从配置的上游仓库解析 `main` 提交并将固定提交归档下载到临时目录，校验后直接安装到游戏实例。临时源码在操作完成后删除，不保存本地基线，也不在发布物中携带 Bot 源码。Lua 核对和模拟测试仍位于 `tests/TongaBots`，需要用户显式提供测试插件目录后运行。
