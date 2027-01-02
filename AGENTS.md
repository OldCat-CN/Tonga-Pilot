# AGENTS.md

本文件供在本仓库工作的 AI/人类协作者使用。开始修改前，请先阅读 `README.md` 和 `docs/` 下与改动相关的设计文档；历史开发资料与最新开发版本的摘要记录在 `docs/development/`，玩家向发布说明在 `docs/releases/`。

## 项目定位

Tonga-Pilot 是 TONGA Battlefield V 启动器的独立 C#/.NET 8 WinUI 3 重写（当前代码版本 1.6.1，最新 release 版本为 1.6.0，原名 Tonga-Lan）。它只是启动器外壳，不能替代本机的 `bfv.exe`、`Tonga.dll`、Steam/EA 启动链和 TONGA 官方服务。启动器自动更新已实现，自 1.1.7 release 起提供。

- 仅支持 Windows 10 1809 及以上 / 11 x64。Core、Application、测试目标框架为 `net8.0-windows`；App 为 `net8.0-windows10.0.19041.0` + `win-x64`，最低系统版本 `10.0.17763.0`。
- Windows App SDK 1.8 固定使用组件包 `Microsoft.WindowsAppSDK.WinUI 1.8.260803003`、`Microsoft.WindowsAppSDK.DWrite 1.8.25122902`（传递带入 Base、Foundation、InteractiveExperiences），Windows SDK BuildTools 固定为 `10.0.26100.6584`、BuildTools.MSIX 固定为 `1.7.20250829.1`（两版均 app-local 自包含 Windows App SDK，不引用会带入 AI/ML/Widgets 的元包或恢复完整运行时 MSIX 的 Runtime 包）。lite 为 .NET 框架依赖的多文件目录（需 .NET Runtime 8 x64），根目录只放不依赖 .NET 的原生引导器 `TongaPilotLauncher.exe`、受保护的 `bots\` 与 `runtime\`；随附运行时位于 `runtime\Tonga.dll`，WinUI 托管主体位于 `runtime\app\`，MOD 安装组件位于 `runtime\app\Frosty\`。full 仍以 .NET 与 Windows App SDK 自包含单文件为主程序，但同目录还需 `Tonga.dll`、`bots\` 与 `Frosty\`。Release ZIP 分别以 `-win-x64-lite.zip` / `-win-x64-full.zip` 结尾，清单 flavor 仍为 `framework-dependent` / `self-contained`。
- 优先使用 BCL，不新增无必要的第三方依赖；新增 NuGet 依赖必须说明范围与兼容性，并确认不影响两种发布方式。
- 面向用户的产品名称统一为 **Tonga-Pilot**；内部标识统一使用 `TongaPilot`（解决方案、项目、命名空间、`TongaPilotLauncher.exe` 与数据目录 `%LOCALAPPDATA%\TongaPilot`）。旧的 `TongaLauncher.*` / `TongaLan` 标识不再新增使用。
- 随附 `runtime/Tonga.dll` 只能通过 `tools/TongaLanPatch` 从验证过的基线构建；不要手工修改或普通改动中替换，升级时必须同步哈希和文档。
- 当前随附运行时由第十阶段 `build_auto_offline.py` 生成，大小 9,452,032 字节，SHA-256 为 `33667F7693F0064DF1E92E738039AA10475A362AD641B31F97921F86FDA6FB19`。士兵配装和载具外观在同一目录独立保存；启动或连接前会校验所选运行时的强制离线标记，不支持时拒绝继续；连接成功后始终通过 `keepalive` 请求切离线，不提供开关；禁止用于官方及官方社区服务器。规则库未收录的 `UnlockAssetBase` 解锁资产不产生 49 项装备规则的规则禁用，原版已收录装备的规则保持不变。构建与离线回归见 [补丁说明](tools/TongaLanPatch/README.md#启动后自动离线)。

## 仓库结构

| 路径 | 职责 |
| --- | --- |
| `src/TongaPilot.Core/` | 与 UI 无关的核心逻辑：配置、协议、进程/文件、目录、设置与本地化等 |
| `src/TongaPilot.Application/` | 与 UI 框架无关的应用服务：会话/门禁、启动与 RCON 运行时服务、更新与 Bot 插件协调、展示模型、MVVM 基类 |
| `src/TongaPilot.App/` | WinUI 3 入口、`MainWindow` 外壳、平台适配（`Platform/`）、ViewModel（`ViewModels/`）与 XAML 页面/共享控件（`Views/`、`Controls/`） |
| `src/TongaPilot.Startup/` | 原生 Win32 lite 引导器：启动前检查可用 .NET、显示系统任务对话框，启动 `runtime\app\TongaPilotLauncher.exe` 并透传参数；普通启动交接后退出，`--ui-smoke-test` 与 `--apply-update` 等待子进程并回传退出码；仅由 lite 发布构建 |
| `runtime/` | 随启动器发布的静态运行时 `Tonga.dll` 及说明；`runtime/Frosty` 保存固定版本 Frosty 组件（`FrostyModSupport.dll` 含禁用自动启动、游戏目录写入与符号链接二次提权的最小补丁） |
| `tools/TongaLanPatch/` | LAN 运行时补丁、专长重置修复、GameSettings 写入与官方分类回读钩子的源码、构建和基线说明 |
| `tools/TongaPilot.FrostyBuilder/` | 独立 .NET Framework 4.7.2 MOD 安装组件、Frosty 自动启动/游戏目录写入防护、取消/清理与持久资源索引缓存协议 |
| `tests/TongaPilot.Tests/` | 引用 Core 与 Application 的离线控制台测试运行器（Core 与 Application 回归，共 125 项） |
| `scripts/` | 构建、测试、UI 冒烟、发布和完整验证脚本；CI 直接调用 `scripts/verify.ps1` |
| `.github/workflows/` | GitHub Actions 离线验证和 `vX.Y.Z` 发布构建 |
| `docs/` | 当前设计文档；`docs/releases/` 为玩家向版本更新说明，`docs/development/` 为开发参考与其他历史过程资料 |
| `dist/` | 本地发布产物，不入库，不要手工修改 |
| `artifacts/` | 本地临时产物与示意图目录，不入库；开发过程中的示意图、原型图、对比图及其生成脚本统一生成到此目录 |

## 通用开发规则

- 新的可测试协议、文件或进程逻辑放在 Core；跨页面业务编排与服务放 Application；Application 不得依赖 WinUI/WinForms/WPF、页面、控件或 DispatcherQueue。ViewModel 不持有页面实例，不直接操作游戏/用户配置目录或拼接协议负载。
- `MainWindow` 只保留窗口、标题栏、导航呈现、关闭协调与平台事件接入；功能页面是 XAML `UserControl` + ViewModel，通过 `ShellViewModel.NavigateAsync` 与共享服务协作，页面之间不直接引用。
- 在线页面与局域网页面不得直接互相引用或访问对方字段；需要共享时新增中立的接口、Application 服务或 Core 服务。
- 新增页面时优先只修改页面 XAML、对应 ViewModel、`PageIds.cs`（Application）、`ShellViewModel` 注册/`MainWindow` 视图映射、导航入口和英文字典；如需修改中心外壳，在提交说明中写明原因。
- 使用文件范围命名空间、4 空格缩进，启用 nullable 和 implicit usings；代码标识符使用英文。
- 文件路径统一通过 `AppPaths` 和现有 Core 方法解析，不要在 UI 中硬编码 `%APPDATA%`、`%LOCALAPPDATA%` 或本机绝对路径。
- 新增或修改的 UI 中文文案以简体中文为源文案，并同步补充英文；动态文本必须使用本地化 API，不要把中文硬编码在插值字符串中。界面语言切换必须即时生效，不能丢失运行时连接或未保存输入。
- 正式外壳保持原 Tonga-Pilot 深色 HUD / Sci-Fi FUI 风格：透明顶部指令轨和窗口控制、底部状态行、BFV 背景图与 HUD 叠加层、半透明青色描边卡片、Bahnschrift/YaHei/Consolas 字体层级、已确认的「双战区」主菜单（在线 / 局域网两栏，窄窗纵向堆叠）与启动页两栏。WinUI 3 是渲染/输入框架；除已确认的双战区主菜单外，不改变主题、导航结构或页面布局；共享 HUD 颜色、文本、按钮与卡片样式集中在 `App.xaml`，共享控件在 `Controls/`。不新增第三方皮肤库、WebView 主界面或第二套 WPF UI；具体界面与控件规范见 `docs/UI设计与实现.md`。
- 版本号只从程序集元数据读取，不要在界面、User-Agent 或日志中硬编码。
- 日志和错误中不得出现密码、令牌、完整认证帧、完整 RCON 负载或用户目录内容；`rcon_pass` 等秘密不得写入日志、异常、提交或文档。
- 不提交 `dist/`、`artifacts/`、`bin/`、`obj/`、`settings.json`、`launcher.log` 等构建或运行时产物。
- 开发过程中的示意图、原型图、界面对比图等图稿及其生成脚本统一生成到 `artifacts/` 目录下（可按主题建子目录），该目录不入库；不要在仓库其他目录留下示意图产物。
- 后台高频进度必须先在下载/更新器按时间节流（相邻上报至少间隔约 100ms，并保留首尾值），再通过共享的 `CoalescingUiProgress<T>` 合并为最多一个待处理 UI 回调；服务只通知进度、状态文本和详情等展示属性，页面与外壳不得因此类进度变化调用 `RaiseAllPropertiesChanged`、重建页面或重算整套命令状态。不要把 `Progress<T>` 与额外的 `Dispatcher.Post` 叠加使用，造成重复派发。
- 行为、协议、配置、UI 流程或测试范围改变时，同步更新 `docs/` 下对应的设计文档；最新开发版本的变更要点与已完成验证摘要写入 `docs/development/开发版本更新说明.md`，具体写法见“文档与 README”。

## 行为与安全底线

- 启动器只是外壳，不能绕过启动流程、功能页门禁或本地 RCON 认证；不要在提交代码中保留绕过门禁的调试入口。
- 功能页只有在“启动游戏”完成流程且本地控制连接认证成功后才可解锁；断开、返回启动页或退出时重新锁定并清理会话。
- 启动器仅允许用于 TONGA 服务器和已授权的私有局域网服务器，禁止用于《战地 5》官方服务器和官方社区服务器。每次启动或连接游戏前必须校验所选 `Tonga.dll` 包含 `TongaPilot-AutoOffline-v1`，不支持时拒绝继续并提示选择随附运行时；连接认证成功后始终通过现有 `keepalive` 请求 TONGA 切离线，不提供用户开关或跳过该门禁的调试入口。
- EAAC 处理只限启动器运行所需的最小临时改名，必须及时恢复；不修改文件内容、不结束保护服务、不实现反作弊绕过。MOD 安装组件绝不能自行启动 BFV；所有 MOD 启动都必须继续经过现有 `LauncherRuntimeService.EnsureRuntimeAsync` 启动链。
- 不自动关闭 BFV；返回启动页与退出启动器一样，必须先经用户明确确认，才可关闭本次启动器跟踪的 BFV；清理后台进程必须由用户明确确认，并严格遵守允许名单，不得结束 Steam 或 EAAC 服务。
- 不修改或覆盖用户原有的游戏文件、`%APPDATA%\TONGA\Tonga.dll` 及 `%APPDATA%\TONGA` 下的运行时状态。MOD 功能的显式例外仅限以下两类操作：（1）用户在 MOD 管理页点击「保存修改」后，独立的管理员权限 `TongaPilot.FrostyBuilder.exe` 可在 `<BFV>\ModData\TongaPilot-<安装标识>` 下生成启动器自有的 MOD 数据；（2）同一次显式提权安装流程及其停用/卸载恢复可管理游戏侧启动加载器布局：`<BFV>\CryptBase.dll` 必须与随包 `ThirdParty\CryptBase.dll` 哈希一致，不存在时由安装组件复制并校验，已存在且哈希一致时只复用、记录为非启动器创建且停用/卸载时不得删除，存在其他内容时必须拒绝覆盖；`<BFV>\bcrypt.dll` 存在时必须先备份到 `%LOCALAPPDATA%\TongaPilot\game-loader-backup\` 并校验后再移走，停用全部 MOD 或卸载使活动安装清除后校验备份并恢复原文件。上述写入只能由安装组件在显式保存修改或启动器停用/卸载恢复时执行；主启动器在启动游戏时只读校验加载器布局，不得复制、删除或改写游戏目录文件，不得在启动流程中调用安装组件或重新安装，也不自动提权。安装组件由用户在 MOD 管理页的显式保存修改操作触发并经过 UAC，不能在自动更新或后台静默提权；除该安装组件外，主启动器仍不自动提权。只允许随附运行时在本地士兵存档均缺失时从 `Profiles` 只读导入有效的 `LoadoutV6-A.bin` 和 `LoadoutV6-B.bin`，保留原文件，不迁移其他 TONGA 运行时数据。启动器数据放在 `%LOCALAPPDATA%\TongaPilot`。启动器自动更新只替换安装目录中的发布程序、随附运行时和 Frosty 组件，不修改用户数据、游戏目录、`%APPDATA%\TONGA`、MOD 库或人机插件目录；禁止自动提权或单独下载运行时。
- MOD 管理页左列为「本地插件目录」，直接平铺保存用户导入或拖入的原始 `.fbmod` 文件（不再使用哈希子目录）；左列提供按标题、作者、分类或文件名即时筛选的搜索框、「导入」（仅 `.fbmod`）、「打开插件目录」、「刷新」、本地插件选择和逐项删除；搜索只改变左侧显示，保留已勾选插件和队列顺序，保存修改仍处理完整队列，左列顺序不随右侧管理顺序变化。左列勾选尚未安装的本地插件时，该插件立即默认追加到右侧统一安装顺序列表末尾并显示“等待安装”，可与已安装插件一起拖动、使用箭头移到任意位置或点击「移除」，无需单独安装；待安装项和右侧会话顺序仅保存在当前启动器会话。右侧统一列表同时包含已安装插件与待安装插件；已安装项支持启用/禁用、应用更新和卸载；右侧管理修改仍通过「保存修改」应用并显示未保存项数量，右列表为空时该按钮仍显示但禁用且列表区域显示静态几何图形与“暂未安装插件”，未保存的启用/排序修改只在当前启动器会话保留，关闭启动器后丢弃并恢复活动安装配置；点击「浏览模组库」进入模组库不触发离开确认，且必须保留当前会话草稿、待安装队列和页面实例，从模组库返回后继续显示当前会话状态；离开 MOD 管理页选择「丢弃修改并返回」时必须立即清空待安装队列、丢弃未保存的启用/排序草稿并恢复活动安装配置，没有有效活动安装时只清除未保存草稿，已经生效的卸载或应用更新不会撤销；仅待安装队列存在时不触发离开确认；没有启用或待安装插件时保存会清除活动安装记录但保留缓存；未启用卡片灰显。最终安装顺序严格采用右侧列表实际顺序（筛出全部已启用已安装项和待安装项，支持待安装项位于已安装项之间或之前）；「保存修改」是唯一安装入口，在存在待安装项、启用/排序改动或需重建状态且不存在技术性硬错误时可用，会合并提交当前右侧启用/排序草稿和全部待安装项，并按右侧实际顺序安装。安装前必须基于精确目录来源快照检测冲突（`incompatible`）、依赖（`requires` 及版本范围）和加载先后约束（`loadAfter`/`loadBefore`），并检查重复文件和同一插件多版本；依赖版本校验优先使用目录标准化版本并兼容 `v1`/`1`/`1.0.0` 等旧式版本号，模组库校验导入的插件保存目录标准化版本；声明的不兼容、依赖缺失、依赖版本不符和加载顺序违规作为需要确认的风险项，在右列醒目提示并在点击「保存修改」时弹窗列出详情，用户可「了解风险并安装」或「取消」，取消不启动安装、不提交草稿；重复文件名、同插件多版本以及文件完整性和安装条件错误仍是硬错误并阻止保存；手动导入或拖入、没有插件库依赖资料的插件必须保持可安装，仅提示无法完成该项检测，不得将其当作有冲突阻止安装。原始文件始终保留，右列卸载只删除已安装数据/缓存清单，左列删除才删除原始文件并在已安装时同步卸载。用户可见文案统一使用“安装/启用”，不出现“构建”；待安装队列行显示“等待安装”，已安装卡片不得出现“已启用 · 待安装”。启用、排序、待安装队列和安装后的列表变化必须复用现有列表项（`ObservableCollectionReconciler`），不得重建整个列表。安装步骤/取消/缓存规则保持：固定步骤、数字百分比、自动滚动高亮；提权父进程结束工作进程并清理本次未完成的 ModData/暂存、回退缓存，已有活动安装和持久资源索引缓存不得被删除。MOD 右侧排序必须走局部更新：上下移动或拖动只调整右侧受影响列表项、上移/下移命令边界和安装状态，不得为排序调用完整列表或左侧目录刷新；拖动完成后复用 `ListView` 已换好的集合顺序，只向服务层提交顺序，不得再次重排；ViewModel 自身提交引起的 Mods/ModBuilder Changed 不得再排队第二次刷新。右侧状态与检查区必须保持固定高度（内容超出时内部滚动），其文本、显隐或行数变化不得推动下方列表；行 ViewModel 只能在启用状态、语言或显示值实际变化时通知相关属性和命令，不得在每次刷新时无条件通知所有行的启用状态、透明度或标签。相关回归必须验证上下移动只产生单次 Move 通知、不出现 Reset/Remove/Add，且列表项对象被复用。
- 不注册 `tonga://` 协议处理程序；它只作为房间链接解析。
- 真实 BFV、EAAC、RCON 或双机局域网验证只能在用户明确要求后使用其本机环境进行；常规自动化必须保持离线、可重复。细节与不变量见 `docs/TONGA运行时接口与行为约束.md`、`docs/局域网运行时模式.md` 等文档。

## 构建与测试

在仓库根目录（`TongaPilot.sln` 所在目录）运行：

```powershell
dotnet build TongaPilot.sln -c Debug
dotnet build TongaPilot.sln -c Release
tests\TongaPilot.Tests\bin\Debug\net8.0-windows\TongaPilot.Tests.exe
src\TongaPilot.App\bin\Debug\net8.0-windows10.0.19041.0\win-x64\TongaPilotLauncher.exe --ui-smoke-test
.\scripts\verify.ps1
```

- 完整验证与发布入口是 `scripts/verify.ps1`，覆盖构建、离线测试、UI 冒烟、发布和产物校验；它会在一个构建输出上运行全量细节回归，仅用于发布前或项目负责人明确要求完整验证时，日常修复不默认运行。
- 发布 lite 需要 Visual Studio 2022 的 MSVC x64 生成工具；普通 .NET 构建和 full 发布不要求，CI 的 `windows-latest` 已提供。
- 每次修改源码后都必须重新构建 Debug/Release，并重新生成 `dist\Tonga-Pilot` 与 `dist\Tonga-Pilot-selfcontained`；`dist/` 不入库。
- 仅修改文档、README、注释等文本且不改变代码、测试或脚本行为时，不需要重新构建、运行验证或重新生成 `dist/`。
- 新增测试在 `tests/TongaPilot.Tests/Program.cs` 的 `Main` 中注册，并用 `Check(...)` 断言；测试必须离线、可重复，临时文件放在唯一临时目录并在 `finally` 中清理。
- `--ui-smoke-test` 默认 `core` 档，在加载任何配置/迁移之前隔离临时数据目录，验证真实 WinUI 窗口、启动/设置/帮助/MOD 管理/模组库页面、未解锁时的返回流程、语言即时生效与草稿保持、全部 15 个功能页视图的 XAML 构造（不导航、不解锁）、固定深色 HUD 与正常关闭。HUD 样式/底栏几何、设置页等宽按钮布局、更新日志样张、语言下拉弹层闭环、主菜单双战区命名元素、游戏模式占位和 Bot 行为双栏对账、单行只读上下文栏及双方/单队一致性状态等细节回归只在 `--ui-smoke-profile=full` 时全部执行，也可用 `--ui-smoke-detail=popup,styles,settings-layout,release-notes,main-menu,lan-mode,bot-layout,server-rules` 按组追加。`verify.ps1` 每次验证只在所选构建配置中的一个（有 Release 时用 Release，否则用首个配置）运行 `full`，其余构建输出与两个发布目录只跑 `core`；`ui-smoke-test.ps1` 默认 `core`，可显式 `-Profile Full` 或 `-Detail ...`。冒烟不得在正式程序中加入解锁或假装连接的测试参数。UI 冒烟以行为和结构断言为主，不要依赖宿主屏幕尺寸，也不要加入固定像素尺寸、亚像素级行列对齐或默认窗口无滚动等脆弱断言。冒烟首帧等待为 20 秒（常规启动交接保持 5 秒），单个冒烟进程的脚本超时默认 90 秒。
- **UI 冒烟只跑与修改对应的分组，不默认跑全量**：日常修改/修复在 `core` 上按改动范围追加 `--ui-smoke-detail=<组>`，或运行 `.\scripts\ui-smoke-test.ps1 -Configuration Release -NoBuild -Detail <组>`（已有构建时；需要时先去构建），不要为了省事或“已修好”就跑 `--ui-smoke-profile=full`。分组对应：`HudComboBox`/语言下拉/状态栏语言选择 → `popup`；`App.xaml`/共享控件/窗口外壳/底栏/标题栏/页面边距/在线列表视觉控件 → `styles`；设置页操作区 → `settings-layout`；`ReleaseNotesView`/启动页更新日志 → `release-notes`；`MainMenuPage.xaml`/双战区 → `main-menu`；`LanHostViewModel`/模式目录/游戏模式占位 → `lan-mode`；`BotBehaviorPage`/`BotBehaviorViewModel`/Bot 行为目录与文案 → `bot-layout`；独立服务器设置页的三列分栏、滑块双向同步与值通知 → `server-rules`；只改其他页面或 ViewModel 且不涉及细节组时只跑默认 `core`。一次改动跨多个组时用逗号只列出涉及的组；只有发布前或项目负责人明确要求完整验证时才运行 `full` 或 `scripts\verify.ps1`。
- `--live-env`、`--rcon-probe`、`--inject-selftest` 等本机探针默认不要运行，除非用户明确要求。MOD 安装组件的真实 BFV 资源安装验证属于本机探针，不应加入日常离线测试；日常测试只使用临时文件、合成 .fbmod 和伪运行组件。
- 详细构建、发布与排错说明见 `docs/编译与构建.md` 和 `scripts/README.md`。

## 版本与发布

- 版本号固定为三位 `MAJOR.MINOR.DEV`，唯一来源是 `src/TongaPilot.App/TongaPilot.App.csproj` 的 `<Version>`。
- 自 1.4.0 起，版本号仅在用户或项目负责人明确指定版本号时更新；不得因代码、测试、脚本、项目配置、文档修改或 release 发布自动递增、回退或推断版本号。未明确指定时保持当前版本号不变。
- 明确指定版本号时，将 `<Version>` 更新为指定版本，并同步本文件开头的当前版本、相关设计文档页首的“当前版本”，以及 `docs/development/开发版本更新说明.md` 的最新开发版本记录。不要改写已发布 tag 和 `docs/releases/` 中的历史发布说明。
- README 不随每次版本号修改；仅在新增功能、现有表述需要修正或发布新的 release 时更新。README 的版本状态只标注最新 release，并区分“已实现 / 部分实现 / 未实现”，不记录待验证、未验证或需要用户进一步验证的事项。
- release 只由项目负责人手动发布：负责人在确认源码与 `dist/` 版本一致后创建对应 `vX.Y.Z` tag 并对外发布；普通修改不得自行打 tag、宣称已发布或改写已发布历史。
- `docs/releases/` 只记录已发布的 release 版本（以正式发布 tag 为准）：每个 release 保留独立的 `docs/releases/v<version>.md`，正文为完整、可直接作为该版本 GitHub Release 说明的中英文 Markdown；`docs/releases/版本更新说明.md` 同时保留顶部索引（链接到各独立说明文件）和下方按版本倒序的完整汇总章节。独立文件与汇总章节必须保持一致。未发布的开发版本不得在 `docs/releases/` 下创建 `v<version>.md` 或写入版本更新说明；开发阶段的变更要点与已完成验证摘要统一写入 `docs/development/开发版本更新说明.md`。
- 单个 `docs/releases/v<version>.md` 即该版本的 GitHub Release 正文：简体中文在前，英文在后，中间用不渲染的 `<!-- English -->` 标记行分隔，上下排列不折叠，标题只在顶部写一次。发布时直接通过 `scripts/package-release.ps1 -NotesPath docs/releases/v<version>.md` 传入，或省略 `-NotesPath` 让脚本默认读取当前版本的独立说明文件；脚本直接从该文件按标记拆出中英文写入清单的 `notesI18n`，并为缺少标题的语言段自动补上 `# Tonga-Pilot <version>`，不从汇总文件中截取，也不再生成单独的 Release 正文文件；需要单独英文文件时仍可传 `-EnglishNotesPath` 覆盖。
- 玩家向发布说明（各版本独立文件及汇总章节）必须面向用户、简洁易读：只写玩家能感知的功能、行为变化、修复和使用注意事项，不写实现方式、内部字段/函数/协议/状态机、代码或测试细节；开发验证、补丁原理和排障记录留在 `docs/development/` 或设计文档中。
- 更新清单当前发布 `schemaVersion` 2：只写入 `notesI18n`，不写旧字段 `notes`。当前启动器仍同时接受 schema 1 和 2，以兼容旧清单与缓存；v1.1.7 及更早的旧启动器不识别 schema 2，需要手动更新。

## 提交、推送与 PR

- 每次修改完成后都必须提交并推送到远端（用户明确要求不提交或不推送时除外）；代码、文档、测试、脚本、项目配置和本文件的修改均适用。
- 推送到当前分支的上游；推送前检查远端状态，必要时同步或变基。不要未经用户明确要求推送到 `main` 或其他分支，也不要使用 `--force` 或 `--force-with-lease` 改写远端历史。
- 每个提交都必须带已验证签名（GitHub 显示 `Verified`）。无法签名时先停止并报告用户需要完成的步骤，不要用未签名提交或绕过规则。
- PR 只在用户或项目负责人明确要求时创建；提交并推送不等于创建 PR。
- 提交前检查 diff，确认只包含预期修改；常规修复的提交信息不写版本号，涉及代码、测试、脚本或项目配置时仍须写明实际验证结果；其他涉及代码、测试、脚本或项目配置的修改写明当前版本号和实际验证结果；仅文本修改无需版本号和验证结果。
- 合入 `main` 前必须通过 GitHub Actions 必需检查 `verify`；工作流和分支保护见 `docs/CI与合并验证.md`。

## 文档与 README

- `README.md` 面向玩家，说明能做什么、怎么用、当前 release 有什么以及如何从源码生成产物；不写实现细节、内部协议、测试桩或 CI 配置，并保持现有章节结构。
- 当前设计、协议、页面与运行时约束放在 `docs/`；供后续开发参考的版本摘要与其他历史过程资料放在 `docs/development/`，不要写进 README。
- `docs/development/开发版本更新说明.md` 是后续开发参考，不是完整开发日志：只保留最新开发版本一节，按主题简要概括做了什么、仍影响后续开发的约束或兼容性及最近一次已完成验证；不写实现或调试过程，已废弃或被重构取代的方案直接删除。历史只保留正式 release 的索引并链接 `docs/releases/` 中的发布记录，不重复发布说明，也不为未发布的中间版本单列记录；当前开发版本正式发布后，将其内容归入对应发布说明，本文件移除该版本详情并补入历史索引。
- 新增或修改玩家可见功能时，同步更新 `README.md`、`README.en.md` 和 `docs/development/开发版本更新说明.md`；仅文档或内部改动不更新 README。`docs/releases/` 下的独立版本说明和 `版本更新说明.md` 只在对应版本正式发布为 release 时更新，开发阶段不创建、不预写。
- 文档中的代码路径使用相对链接，不写本机绝对路径、密码、令牌或个人目录内容。
- 文档不记录待验证、未验证、待实测、需用户进一步验证等遗留验证事项，也不保留“未验证项/待验证项”清单。文档只描述已实现行为、已确认约束和已完成的验证结论。
- 修改代码后如存在需要用户进行的端到端验证或进一步验证内容，只在修改完成后的回复中说明，由用户验证并反馈；不要写入 README、`docs/`、`runtime/`、`tools/`、`scripts/`、`docs/development/` 或任何其他 `*.md` 文档。
