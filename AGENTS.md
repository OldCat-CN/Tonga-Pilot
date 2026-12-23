# AGENTS.md

本文件供在本仓库工作的 AI/人类协作者使用。开始修改前请先读 `README.md`、`doc/整体设计与实现.md`、`doc/UI设计与实现.md`、`doc/架构与协同开发.md` 和 `doc/TONGA运行时接口与行为约束.md`（LAN 运行时相关改动还须读 `doc/局域网运行时模式.md` 与 `tools/TongaLanPatch/README.md`）；历史的过程记录、版本记录和验证日志在 `doc/development/`。

## 项目定位

Tonga-Pilot 是 TONGA Battlefield V 启动器的独立 C#/.NET 8 WinForms 重写（当前代码版本 1.1.2，开发版本，尚未发布为稳定版；最新稳定版 1.0.1；原名 Tonga-Lan）。它只是启动器外壳，必须依赖本机的 `bfv.exe`、`Tonga.dll`、Steam/EA 官方启动链以及 TONGA 官方公共目录。启动器自动更新功能正在开发中，当前版本尚未提供。

- 仅支持 Windows 10/11 x64；所有项目目标框架为 `net8.0-windows`。
- App 设置了 `RollForward=LatestMajor`；发布分为框架依赖版和自包含单文件版，两者都发布 win-x64 单文件。
- 项目当前没有第三方 NuGet 依赖。优先使用 BCL；确需新增依赖时说明原因，并确认不会破坏两种发布方式。
- 面向用户的产品名称统一为 **Tonga-Pilot**（窗口标题、界面标题、消息框标题、程序集 Title/Product/Company、User-Agent、启动日志与 README/AGENTS）；内部标识统一使用 `TongaPilot`：解决方案 `TongaPilot.sln`、项目 `TongaPilot.*`、命名空间 `TongaPilot.Core`/`TongaPilot`、可执行文件 `TongaPilotLauncher.exe` 与数据目录 `%LOCALAPPDATA%\TongaPilot`。旧的 `TongaLauncher.*`/`TongaLan` 标识不再使用；`TongaLauncher.exe` 仅指原版上游启动器，`%LOCALAPPDATA%\TongaLan` 仅作为一次性迁移来源保留。
- 不要把这当成 TONGA 运行时的替代品：`Tonga.dll`、BFV 和官方服务仍是必需的。0.6.0 起 `runtime/Tonga.dll` 作为静态运行时伴随文件随启动器发布，构建时复制到 exe 同目录。0.10.0 起的随附副本是 Tonga-Admin-V9 加 `tools/TongaLanPatch` LAN 补丁的维护者构建，0.25.3 按游戏发出的专长重置请求定位装备；不要手工修改或自行替换其内容。升级运行时必须以验证过的基线通过补丁工具生成，说明基线、验证结果并同步记录哈希与文档。

## 仓库结构

| 路径 | 职责 |
| --- | --- |
| `src/TongaPilot.Core/` | 与 UI 无关的配置、公共目录 API、RCON 协议、URI、EAAC 临时改名、DLL 注入、进程/端口发现、单实例和日志，以及 BFV 官方地图路径/中文名目录、官方 6 类服务器设置目录（47 个官方项、26 个已对接项、21 个灰显占位项和 5 个 Tonga 扩展项）/文档/profile、运行时结构化设置解析、`ServerSettingsStore`、`RotationText` 等纯逻辑。 |
| `src/TongaPilot.App/` | WinForms 入口和外壳；功能页按 `Pages/Online/`、`Pages/Lan/`、`Pages/Tools/` 拆分，页面逻辑通过 `AppPage` / `ILauncherHost` 与外壳协作。 |
| `runtime/` | 随启动器发布的静态运行时文件（`Tonga.dll`，Tonga-Admin-V9 + LAN 补丁 + 专长重置修复）及来源/哈希说明；构建时复制到 exe 同目录。 |
| `tools/TongaLanPatch/` | 运行时 LAN 补丁、专长重置修复的 C 源码、PE 构建脚本、C 桩测试与基线/哈希说明；修改补丁或基线时使用。 |
| `tests/TongaPilot.Tests/` | 自包含控制台测试运行器，只引用 Core；另有显式的本机诊断/注入探针。 |
| `scripts/` | PowerShell 构建、测试、UI 冒烟、发布和完整验证脚本；CI 直接调用 `verify.ps1`，说明见 `scripts/README.md`。 |
| `.github/workflows/` | GitHub Actions 的离线验证和 `vX.Y.Z` 发布构建；分支保护与验证边界见 `doc/CI与合并验证.md`。 |
| `doc/` | 当前整体设计与实现文档；历史过程记录、版本实施记录和验证日志在 `doc/development/`。 |
| `dist/` | 已发布程序文件；每次修改源码后都要重新生成，不要手工改动。 |

### 代码组织

- Core 命名空间为 `TongaPilot.Core`，UI 命名空间为 `TongaPilot`。启用 nullable 和 implicit usings，使用文件范围命名空间、4 空格缩进。
- 新的可测试协议、文件或进程逻辑放在 Core；不要为测试而给 App 增加 WinForms 依赖到测试项目。
- 0.8.0 起 `MainForm` 只保留外壳职责：`MainForm.cs` 负责窗口/服务组装/`ILauncherHost`，`MainForm.Start.cs` 负责启动页与门禁，`MainForm.Runtime.cs` 负责启动/注入/RCON 会话，`MainForm.Settings.cs` 负责设置与诊断，`MainForm.Chrome.cs` 负责 HUD 指令轨/窗口导航。不要把功能页逻辑塞回这些文件。
- 功能页继承 `AppPage`（页面契约见 `src/TongaPilot.App/AppPage.cs`），拥有自己的控件/字段/状态，通过 `ILauncherHost` 使用共享服务和导航，并通过 `AppPageRegistry` / `PageCatalog` 注册。在线页面在 `Pages/Online/`，局域网页面在 `Pages/Lan/`，工具页在 `Pages/Tools/`。**在线与局域网页面不得直接互相引用或访问对方字段**；需要共享时新增中立的接口/服务（如 `MapModeOptions`、`DirectoryStatus`、`ILauncherHost` 的小方法、`RoomPlayerControl`）。页面之间只通过 `Host.Navigate(PageIds.Xxx)` 跳转。
- 页面生命周期方法按需实现：`OnActivated` / `OnDeactivated` 处理页面切换（如 LAN 发现启停），`OnFeatureAccessChanged` 处理门禁/RCON 断开清理，`RefreshLanguage` / `CaptureLanguageState` / `RestoreLanguageState` 处理语言切换，`BindFromSettings` / `SaveToSettings` 处理设置读写，`ConfirmClose` 处理关闭窗口前的未保存确认，`Dispose` 释放定时器/目录浏览器并解除订阅。加载页面时不要依赖其他页面的实例状态。
- `MainForm` 的 `ApplyLanguage`、`SetFeatureUi`、设置保存和配置重载必须通过 `AppPageRegistry` 遍历页面，不枚举具体页面控件，也不要恢复页面级 switch/硬编码列表。
- 新增页面时优先只修改：新页面文件、`PageIds.cs`、`PageCatalog.cs`、菜单/导航入口以及对应 `en-US*.json`；如需要修改中心外壳代码，PR 中明确说明原因。
- 文件路径统一通过 `AppPaths` 和现有 Core 方法解析，不要在 UI 里硬编码 `%APPDATA%`、`%LOCALAPPDATA%` 或本机绝对路径。
- 新增的 UI 文案和用户可见错误以简体中文作为源文案，并同步补充英文；代码标识符使用英文。日志不记录密码、完整认证帧或完整 RCON JSON 负载。
- 本地化（0.3.3 起）：当前支持简体中文（默认）和 English，不要求与 TONGA 的语言实现路径相同。语言状态与英文字典位于 `src/TongaPilot.Core/LauncherLocalization.cs` 和 `src/TongaPilot.Core/Localization/en-US*.json`；`en-US.json` 是共享基础，`en-US.lan.json` / `en-US.online.json` 是功能叠加词典，启动时合并加载。语言选择保存在启动器 `%LOCALAPPDATA%\TongaPilot\settings.json` 的 `language` 字段（`zh-CN` / `en-US`），不修改 `Tonga.cfg`。`en-US.tools.json` 用于工具页叠加文案；新增纯 LAN/在线/工具文案优先写入各自叠加词典。
- 静态控件文案可由 `UiLocalization.Apply` 根据源文案自动翻译；**动态生成的文案必须使用 `Loc.T` / `Loc.F`**，不要在插值字符串里硬编码中文。任何新增或修改的 UI 中文源文案都必须有对应英文条目，并保持 `Control.Tag` 源文案机制不破坏用户输入框/ComboBox 的内容。
- 界面语言切换应立即生效，不能重建整窗或丢失运行时连接/未保存输入；`MainForm.ApplyLanguage` 统一暂停布局并驱动页面生命周期，动态标签、列标题、列表和状态文本由各页面自己的 `RefreshLanguage` / `CaptureLanguageState` / `RestoreLanguageState` 负责。底部状态栏最右侧保留语言选择器（与设置页下拉框同步）；房间目录状态只显示在“在线房间列表”页的工具栏，不再放在全局状态栏。切换语言时必须保留主机/LAN/轮换下拉框中已选中的内部值，并在布局完成后恢复对应的本地化显示名。
- 0.7.0 起主窗口不再显示页签：启动页只用按钮进入“设置与诊断”，解锁后由主菜单按钮和右侧工具栏进入各功能页；帮助与语言固定放在底部状态栏，保留的自绘标签页容器只负责页面切换和门禁，不绘制标签栏。不要恢复页签或将高级页隐藏为不可访问。0.7.1 移除传统标题栏和品牌标题区，顶部只保留透明 HUD 指令轨及内部最小化/最大化/还原/关闭按钮；保留拖动、边缘缩放、工作区约束和 DPI 行为。
- 语言切换不能重新扫描 BFV、重算 Tonga.dll 哈希或同步重排所有隐藏页面。`MainForm.ApplyLanguage` 使用 `UiLocalization.SuspendLayoutTree`/`ResumeLayoutTree` 批量暂停布局，只立即布局当前页和窗口框架；隐藏页再次可见时必须补做布局（`_deferredLanguagePages` / `UiLocalization.PerformLayoutTree`）。底部状态文本缓存源文案，服务器列表在语言切换时优先原地更新行，只有筛选结果结构变化或仍隐藏时才重建/延迟。
- 地图与游戏模式下拉框显示 BFV 官方中文名和对应英文名，只允许从固定下拉列表选择，不再支持文本输入；内部仍保存并发送原 TONGA 值。映射集中在 `MapCatalog`，默认值、未知值、目录建议值、语言切换后的显示名和轮换文本解析必须保持互通；轮换文本解析在 `TongaPilot.Core.RotationText`。新增或修改映射时同步补充对应的 `en-US*.json`。固定列表在语言切换后必须用选中项的内部值重新选择并按新语言重绘；不要靠解析已本地化的显示文本反查内部值。
- 0.17.0 起在线/局域网房间设置页采用左右布局；0.17.1 起调整为左侧约 54%、右侧约 46%，右侧分类按钮使用紧凑宽度：左侧房间参数与操作，右侧嵌入可复用的 `ServerSettingsPanel`（服务器规则，分类切换、保存/应用/重载/恢复默认，未保存保护与运行时回读）。独立“服务器设置”页复用同一面板；面板通过 `ILauncherHost` 读写共享规则 profile，不得绕过规则 profile 写 `Tonga.cfg`。服务器设置页面不再提供“原始文本”分类、原始文本编辑或旧 `ServerSettings.txt` 导入按钮；Core 中的文档/导入 API 可继续用于兼容与测试。
- 0.18.0 起服务器规则按《战地 5》官方社区游戏分为兵种、配备、其他、规则、载具、武器 6 类，展示 47 个官方项；当前随附 `Tonga.dll` 已对接 26 项，其余 21 项保留灰色不可点击占位。0.18.2 起右侧面板只显示官方项，不再显示 Tonga 扩展区；5 个扩展/主机字段仍保留在目录和 profile 中用于兼容，其中 `Game.DisablePreRound` 由房间设置左侧的“禁用准备阶段”复选框维护。`ServerSettingsCatalog.All` 是包含占位的展示目录，`Supported` 才是可持久化/发送的 31 项；灰显项不得写入 profile、格式化文本、恢复默认或运行时差异统计。`ById` 供 UI 查所有定义，`ByKey`/`ByRuntimeKey` 只保留已对接项。
- 0.18.1 起主菜单右侧“更多工具”不包含“房间控制台”“地图轮换”“服务器设置”“管理”：房间控制台由在线房间流程进入，地图轮换和服务器设置仍从在线/局域网房间控制页进入，管理页实现保留但不再显示主菜单入口。当前工具栏提供“Bot 行为”“控制台”“设置与诊断”。不要恢复这四项的主菜单按钮。
- 0.21.0 起底部状态栏在语言左侧提供“帮助”链接，在启动器版本右侧提供仅图标的 GitHub 仓库链接（两者之间不加分隔线）；帮助页用左侧四个等宽、文字左对齐的按钮切换在线联机、局域网联机、游戏房间设置、人机控制，并按页面按钮与功能展开说明，人机控制列出 20 项行为参数。启动页不再提供帮助按钮或 GitHub 图标。不要恢复可见的“GitHub 仓库”文字、不要给版本和 GitHub 图标加竖线，也不要把帮助页纳入 RCON 门禁。
- 0.18.2 起服务器规则面板不显示无主机提示、无未保存修改提示和官方对接计数等冗余文案；房间设置左侧保留“禁用准备阶段”，`m_IsSpectator` 的中文标签统一为“主持者观战”（主持者以旁观者身份加入），不要改回含 `(IsSpectator)` 的标签或误写成“允许观战”。
- 房间名称默认值为 `TongaPilot` 加四位随机十进制数字；只在房间 profile 缺少名称时生成并持久化，之后保持稳定。房间设置中的刷新率默认值为 60，使用固定下拉选项 30 / 60 / 144 Hz（单位 Hz），不能手动输入；加载旧 schema 1 房间 profile 时，只有仍为旧默认值 1 的刷新率会一次性迁移为 60，其他不支持的值按旧 0/1/2 索引或最接近的允许值在界面中选择，读取并保存时写回允许值；schema 2 中用户保存的值（包括 1）在文件中保留。局域网 LL1 Offer 的 tickRate 上限同步为 0–144。`Game.DisablePreRound` 的默认值为启用；兵力值/回合时间等百分比滑块按 10% 吸附（服务器规则页保留精确数字输入/微调）。
- 0.5.0 起 UI 字号、按钮规格、页标题和输入高度集中在 `UiTheme`（`BodyFont`、`PageTitleFont`、`SectionFont`、`TechFont`、`StyleStandardButton`、`StyleLargePrimaryButton` 等）。0.7.1 起统一为 HUD / Sci-Fi FUI 主题：近黑蓝底、霓虹青蓝、1px 切角边框和角标；普通按钮使用自绘切角 `UiButton`，窗口控制使用 `UiWindowButton`，切角/角标/刻度/分隔线集中在 `HudWidgets.cs` 与 `LauncherCardPanel.cs`。行内混合控件通过 `UiTheme.CenterFlowChildren` 或 `UiTheme.CenterRowControl` 垂直居中，普通按钮高度 32 并保留上下 margin；不要恢复“按钮与行同高”或附加占位图表。新增页面/按钮应复用这些 token，不要在各页面随意写新的字号、硬编码颜色或按钮内边距。带提示的空输入框统一使用 `UiTextBox` 的 `HintText`（原生 cue banner），不要使用 WinForms `TextBox.PlaceholderText`（会在 `WM_PAINT` 中持续自我失效并导致整页闪烁）；所有输入框统一使用自绘切角 HUD 边框的 `UiTextBox`（内部为无边框原生 EDIT，聚焦不默认全选、保留 Ctrl+A，启用文本为白色），数字输入统一使用自绘微调按钮的 `UiNumericUpDown`，不要新建裸 `TextBox`/`NumericUpDown`；所有下拉选择器（固定列表与可编辑输入）统一使用 `HudComboBox`，其切角透明区域由窗口区域裁出，字段和下拉列表文字保留左右内边距，下拉列表滚动条使用深色系统主题；列表统一使用启用原生双缓冲的 `HudListView`，不要直接新建 `ListView`；在线/局域网服务器列表使用其富行子类 `HudRichListView` 与 `ServerListPainter`，不要给普通 ListView 叠自定义 `DrawItem`。地图缩略图以 `Assets/maps` 内嵌资源提供，来源/转码/许可说明记录在 `Assets/maps/SOURCE.md`，地图别名统一走 `MapCatalog.ThumbnailKey`；不要运行时抓取或热链官网图片，缺失地图使用占位牌。可滚动文本框、页面/卡片和列表的滚动条在系统支持时使用深色主题。
- 0.16.0 起在线/局域网房间列表在原有列之外显示刷新率与本地测量延迟；在线列表额外显示由公共目录 `natType` 驱动的 NAT 信号列，局域网 LL1 Offer 不携带 NAT 字段。在线延迟为可见行主机的近似 ICMP 往返（1 秒超时、30 秒缓存），局域网延迟为现有 LL1 Query→Offer 往返；无结果显示 `—`，不显示额外的“可能被防火墙/代理屏蔽”提示。
- 0.25.8 起耗时页面采用“显示页面后再加载”：在线房间目录不再在功能页解锁时或页面隐藏时拉取和重建，首次进入在线房间列表时懒加载并在列表区域显示 `HudLoadingView` 动画；局域网房间列表和房间设置的网卡枚举改为首次显示后在后台线程执行，列表首次发现期间也显示加载动画。重活期间不要让 UI 线程同步枚举网卡或重建整表导致加载动画卡住；新增耗时页面优先复用此模式。
- 0.26.0 起在线/局域网房间列表共用 `RoomListPager` 分页：每页数量只允许 10/20/50，默认 20，保存在 `settings.json` 的 `roomListPageSize`（无效值回退 20）；筛选变化或切换每页数量回到第 1 页，目录/发现刷新保留当前页并钳制页码范围。列表只渲染当前页行，在线延迟探测、详情和选择只针对当前页；在线计数显示筛选命中数/目录总数，分页条显示当前页及筛选命中或发现总数。分页控件由页面通过 `SetState` 提供数量，不要在页面间互相引用或复制分页状态。
- 0.26.1 起启动器先显示带图标的真实任务栏窗口，并由独立加载窗口（0.28.2）显示初始化过程，再在 `Shown` 后构建可见 HUD 外壳（启动页、设置页和帮助页）：`MainForm` 构造函数只做轻量配置并设置 `AutoScaleMode=None`，可见外壳的 96 DPI 控件树构建完成后执行一次 `AutoScaleMode.Dpi` + `PerformAutoScale()` 并居中。不要恢复在构造/显示前同步构建可见外壳、查找 BFV、计算 `Tonga.dll` SHA-256 或解码背景；人机插件本地检查、`Tonga.dll` 哈希和主窗口背景渲染必须在完整窗口显示后执行（加载窗口的紧凑背景在独立 STA 线程准备，不受此限），且不要移除延迟 DPI 缩放步骤。
- 0.27.0 起在线房间列表筛选为结构化条件：名称/房间号文本框，地区/地图/模式/状态下拉框，以及“搜索”按钮；只有点击搜索或回车时才把控件值保存为已应用条件并重置到第 1 页，目录刷新、分页和每页数量变化继续使用已应用条件（不读取未提交的控件草稿）。地图/模式/地区选项从当前目录生成并在重建时保留选中值，地区代码经 `ServerRegionCatalog` 本地化显示（未知值保留原样）。功能页在加入页面容器前已按 96 DPI 构造、不参与窗体一次性 `PerformAutoScale`，因此分页每页下拉框和筛选输入/下拉框的固定宽度必须按 `DeviceDpi` 重新调整，避免 125%/150% DPI 下“20”被裁成一位。
- 0.27.2 起顶部导航规则调整：仅“主菜单”顶部显示“返回启动页”；除主菜单和房间控制页外的页面在“返回主菜单”左侧显示“返回”，按访问顺序返回上一页（上一页不可进入时跳过并继续回退）；上一页是主菜单时隐藏“返回主菜单”；房间控制页（在线房间控制台、局域网房间控制，以及显示“关闭房间”的局域网房间设置）以“关闭房间”承担返回上一页，不显示“返回”。导航历史在功能页锁定/解锁和回到主菜单或启动页时清空。
- 0.27.4 起启动加载界面是紧凑的无边框 HUD 自绘窗口（`LauncherLoadingView`，默认 560×300 逻辑尺寸，按 `DeviceDpi` 缩放）：显示启动器图标、导出的紧凑 BFV 背景、旋转圆弧和扫描进度条；加载期间不显示系统标题栏、不参与缩放，外壳完成后一次性切换到主窗口尺寸和既有一次性 DPI 自动缩放。可见外壳在 `Shown` 后由 UI 线程定时器分步构建（`PrepareShellBuildSteps`/`BuildShell*`/`CompleteShellBuild`，由 `InitializeShellAsync` 等待完成），外壳根在完成前保持未挂接；加载动画由独立 STA 线程运行（0.28.2），不受这些步骤阻塞；关闭时取消构建并安全关闭加载线程。背景使用从现有 `launcher-background.png` 派生的 `Assets/launcher-loading-background.png`，不得在构造/显示前同步解码原 1920×1080 大图；不要恢复全尺寸 Label 加载界面、不要在后台线程创建外壳或功能页的 WinForms 控件（加载窗口的独立 STA 线程是唯一例外，见 0.28.2），也不要移除 `ShellClientSize`/`ShellMinimumSize`/`ShellPadding` 的最终恢复与 `PerformAutoScale()` 步骤。
- 0.28.0 起启动页在“启动游戏”右侧提供齿轮按钮，打开 HUD 模态框选择启动方式：Steam（默认，`steam://run/1238810`）或 EA（`origin://launchgame/196216`）；默认值保存在 `settings.json` 的 `launchMethod`（`steam`/`ea`）。对话框中的 URI 字段为只读并随选择更新，确认启动后保存设置并立即进入启动流程，关闭对话框不修改设置；不实现“加速后自动启动”或任意 URI 手动模式，不使用原始 `ShellExecuteA(bfv.exe)` 启动。`BfvLocator.DetectInstallKind` 按 Steam 清单/库路径与 EA 注册表安装路径识别渠道：检测到 EA 安装时禁用 Steam 选项并将实际启动回退为 EA（不覆盖已保存默认值），未知渠道保留两个选项。复用窗口按启动方式匹配；不同方式在窗口内不能复用旧请求。启动方式选择按钮随“启动游戏”按钮一起禁用。启动方式/URI/安装渠道逻辑放在 `BfvLaunchOptions` 与 `BfvLocator`，并需要离线测试覆盖。
- 0.28.2 起加载窗口改由独立 STA UI 线程承载：`MainForm` 启动时保持 `Opacity=0` 但仍是带图标的任务栏入口；`Shown` 时创建 `LauncherLoadingThread`，在其专用 STA 线程和消息循环中运行 `LauncherLoadingWindow`（内含 `LauncherLoadingView`）。加载窗口使用主窗口紧凑客户区 bounds、原生 owner 关联主窗口、不激活、不显示在任务栏（WinForms 显示时会暂时把加载线程的 parking window 设为原生 owner，必须在加载窗口 `OnShown` 重新断言主窗口 owner，否则最小化主窗口时加载窗口不会跟随隐藏）；加载动画用原有 40ms/25fps 定时器在加载线程独立运行，不再受主 UI 线程外壳构建阻塞。`CompleteShellBuild` 在主窗口仍不可见时完成布局/缩放/绑定/绘制，再恢复 `Opacity=1` 并关闭加载线程；加载线程启动失败或 2 秒超时时关闭加载窗口后继续构建，外壳初始化失败时关闭加载线程并恢复主窗口可见，关闭窗口时必须关闭加载线程。不要在加载线程上创建主窗口/功能页控件；不要把加载窗口重新放回主窗口，也不要恢复 0.27.5 的覆盖快照/`LauncherLoadingOverlay` 或 0.28.1 的 padding 规避。原 `LauncherLoadingOverlay`/`LauncherLoadingView.CreateSnapshot`/`_loadingView` 已移除。
- 0.28.3 起启动方式选择交互改为启动页分裂按钮（`HudSplitButton`）：左侧直接按已保存方式启动，右侧箭头打开 HUD 下拉（`LaunchMethodMenu`），不再使用 0.28.0 的齿轮按钮、`LaunchMethodDialog` 模态框和 `UiRadioButton`。菜单是无边框 owned 弹出窗，使用真实可获得焦点的菜单项；点击菜单外由应用消息过滤器关闭并吞掉点击，不能把用于关闭菜单的点击落到启动按钮；Esc、上下方向键和回车可用，关闭后焦点回到分裂按钮。菜单项显示“通过 Steam 启动/通过 EA 启动”和 URI，选择后保存 `launchMethod`（0.30.0 起不再自动启动，需再点击“启动游戏”）；Steam 不可用、安装渠道回退、复用方式不匹配和禁用规则保持 0.28.0 行为。分裂按钮按 `UiTheme` 的大按钮规格与 `SplitArrowWidth` 绘制，左区文案随“启动游戏/继续等待”切换，按 `DeviceDpi` 缩放，保留一个可聚焦控件（Alt+向下/F4 或点击右侧箭头展开）并提供无障碍名称/描述；菜单项不要改成完全自绘且无法聚焦的控件。0.28.0 条中的齿轮对话框描述仅作为历史行为。
- 0.29.0 起在线房间列表单击行（或选中后 Enter）进入“在线房间详情”，列表底部不再保留内联详情和加入按钮；详情页只读展示公共目录参数、规则和玩家姓名/队伍，不显示公共接口未提供的击杀、阵亡或延迟，也不改写本地 room/server-settings profile。在线加入使用独立的 `JoinedRoomSession`（不得复用 `HostRoomSession`）；加入后停留在详情页，状态为“正在加入/游戏中/观战中/正在退出”，底部按钮变为“退出房间”。加入房间后顶部“控制台”按钮位于“返回主菜单”右侧，当前页为控制台时隐藏；从详情页点“返回”或任意加入状态点“返回主菜单”须先确认退出，取消时不得先改动导航历史；控制台返回详情页不算离开房间。退出复用本地 `consolecmd` 的 `disconnect`/`disconnect 1` 回退；真实客户端模式的入房确认和退房效果仍需实机验证。`JoinedRoomSession` 只存内存且由功能页锁定、RCON 断线和窗口关闭清理；不得写入设置、密码或日志。
- 0.30.0 起启动方式菜单的选择只切换并保存启动方式，关闭菜单后必须再点击分裂按钮左侧“启动游戏”才会启动；不得在选择菜单项、输入 URI 或校验 URI 后自动调用 `StartGameAsync`。菜单固定含第三项“自定义”：名称固定为“自定义”，前面使用与 Steam/EA 相同的单选/选中圆点，标题下方内嵌 `UiTextBox` 直接输入启动 URI，不再提供单独的“自定义…”编辑项或自定义编辑对话框；选中“自定义”时该圆点显示为已选，输入内容不改变方法名。`settings.json` 用 `launchMethod`=`custom` 和 `customLaunchUri` 保存单个自定义 URI；自定义 URI 必须是 ASCII、含 `://` 协议头、无空白，拒绝 `file://`，最长 2048 字符，无效时不能选择（聚焦输入框）并按安装渠道回退 Steam/EA。有效的已改 URI 在菜单关闭时保存；选择自定义仍需点击“启动游戏”。`BfvLaunchMethod.Custom`、`BfvLaunchOptions.GetUri/GetDisplayName/ResolveForSettings`、安装渠道回退与复用方式匹配沿用；自定义 URI 仍只交给现有 `ShellExecuteA(open, <URI>, ...)`，不得拆出参数或执行可执行文件。输入框聚焦时方向键、Esc、Enter 不得被菜单导航错误劫持；菜单项必须是真实可聚焦 Button，自定义输入框延续 HUD 切角样式。
- 0.27.1 起 13 个 RCON 功能页改为延迟创建：启动时只创建启动页、设置页、帮助页和外壳，点击“开始游戏”后在 Steam/EA/BFV 启动等待期间由 UI 线程定时器逐页构建；`SetFeatureUi(true)` 前同步补齐全部功能页，初始/转发的 `tonga://` 链接处理需要时也补齐。`PageCatalog.CreateShellPages` 负责外壳/帮助页，`PageCatalog.CreateFeatureFactories` 按原显示顺序登记功能页工厂；`AppPageRegistry` 只保存已创建实例和待建工厂队列。新页面创建时必须完成当前语言本地化、主题/卡片包装、双缓冲和 `BindFromSettings`；不要用后台线程创建功能页 WinForms 控件，也不要在启动时同步构造全部功能页。功能页仍不参与窗体一次性 `PerformAutoScale`，固定尺寸继续按 `DeviceDpi` 调整。
- 0.17.0 起地图轮换页使用内嵌地图缩略图绘制“下一张地图”和轮转队列预览；解析仍以 `RotationText` 为准，格式无效时只显示错误提示。LAN 房间设置不再有独立“局域网显示名称”，服务器名称同时作为 TONGA 服务器名和局域网目录标签（1–32 字符）。
- 0.13.1 起窗口渲染约束：不要恢复 `WS_EX_COMPOSITED` 整窗离屏合成；主窗口与页面/容器使用 `UiTheme.EnableDoubleBuffering` 开启逐控件双缓冲。全局背景只使用 `LauncherBackdrop` 的尺寸缓存/可复用预览缓存，实时拉伸期间不得在每个 `WM_SIZE` 上同步重建整窗背景，最终缓存由 `MainForm.Chrome` 节流并在后台生成；背景最终合成不要使用 `CompositingQuality.HighQuality`（会造成数百毫秒级整窗渐变）。`UiTextBox`/`UiNumericUpDown` 通过绘制透明父级背景实现切角，不要恢复随尺寸重建的 Win32 窗口区域；`HudComboBox` 的窗口区域只在尺寸/DPI 切角变化时更新，并保持非同步重绘。0.25.4 起 `LauncherTabPage`、`LauncherTabControl`、`LauncherCardPanel` 的背景由 `LauncherBackdrop` 和 `CardOverlayCache` 缓存直接绘制，`CachedSurfacePainter` 负责贴背景和外层卡片外观，不要再让整页透明父级链在每次子控件重绘时逐级回溯到主窗体；切页通过 `MainForm.SelectTab` 批量暂停整棵页面布局树，恢复并布局后再激活页面；不要在整页布局暂停期间调用 `OnActivated` 后只依赖外层一次 `PerformLayout`，否则 `OnActivated` 中切换控件可见性或修改 AutoSize 文案会保留空状态尺寸（在线房间控制台左侧设置区曾因此空白）。0.25.6 起由 `PagePrewarmer` 在窗口显示、功能页解锁、DPI 或尺寸稳定后空闲预热隐藏页（布局、可见子树句柄、卡片外观、旋转预览和列表缩略图），页面选中时取消对应预热项，不要在首次点击路径上恢复同步创建句柄或逐页重绘。玩家面板列宽、局域网房间列表列宽和主菜单工具栏按钮尺寸必须按 DPI/可用宽度适配。

## 修改提交与远端同步

- **每次修改完成后都必须提交并推送到远端。** 不能只留在本地工作区，也不能只做本地提交。代码、文档、测试、脚本、项目配置和本文件（`AGENTS.md`）的修改均适用；只有用户明确要求本次不提交或不推送时才例外。
- **每个提交都必须带已验证签名（GitHub 显示 `Verified`）。** 当前远程 `main` 分支规则要求 PR、线性历史和已验证签名（`Commits must have verified signatures`）。当前工作区采用 SSH 签名（`gpg.format=ssh`、`commit.gpgsign=true`）；换环境或新克隆后需重新配置签名，并把签名公钥登记为 GitHub 的 Signing Key。推送后要核对 GitHub 显示 `Verified`；未签名或未显示 `Verified` 的提交不能视为完成。
- 如当前环境无法生成已验证签名，先停止并报告需要用户完成的步骤，不要用未签名提交、关闭规则、绕过 PR 或管理员权限规避；需要改写已推送历史时，必须先取得用户明确同意并使用 `--force-with-lease`。
- 提交前完成与改动相关的构建、测试和差异检查，确认只包含预期修改，不夹带无关文件、本机配置、密钥、`dist/`、`bin/`、`obj/`、`settings.json`、`launcher.log` 等构建或运行时产物。
- 推送到当前分支已配置的上游分支（`git push`）；当前分支没有上游时，按现有分支命名约定推送到 `origin/<当前分支>`。推送前检查远端状态，远端已更新时先同步或变基并解决冲突；推送失败（权限、网络、冲突等）必须处理或明确报告，不能把未推送的本地提交说成已同步。未经用户明确要求，不要推送到 `main` 或其他分支，也不要使用 `--force` 或 `--force-with-lease` 改写远端历史。
- 提交信息应准确说明本次改动。**提交并推送远端不等于创建 PR**：PR 仍只在用户或项目负责人明确要求时创建，遵循“版本号与发布协同”一节的规则。
- 合入 `main` 前必须通过 GitHub Actions 的必需检查 `verify`。CI 直接执行 `scripts/verify.ps1`，只做离线构建、测试、UI 冒烟、发布和产物校验；不要用跳过测试的方式规避，也不要把真实 BFV/EAAC/RCON 或双机局域网验证改成常规 CI 步骤。工作流、分支保护和发布构建说明见 `doc/CI与合并验证.md`。

## 构建与测试

在仓库根目录（`TongaPilot.sln` 所在目录）执行：

```powershell
# 构建
dotnet build TongaPilot.sln -c Debug
dotnet build TongaPilot.sln -c Release

# 离线自动化测试（先完成 Debug 构建）
tests\TongaPilot.Tests\bin\Debug\net8.0-windows\TongaPilot.Tests.exe

# 发布两个交付目录（如本机 dotnet 不在 PATH，请使用 dotnet.exe 的绝对路径）
dotnet publish src\TongaPilot.App\TongaPilot.App.csproj -c Release -r win-x64 `
  --self-contained false -p:PublishSingleFile=true -o dist\Tonga-Pilot
dotnet publish src\TongaPilot.App\TongaPilot.App.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -o dist\Tonga-Pilot-selfcontained
```

**强制要求：每次修改源码后都要重新编译并生成产物。** 至少重新构建 Debug/Release；交付前还必须重新发布 `dist\Tonga-Pilot` 和 `dist\Tonga-Pilot-selfcontained`。完成后检查生成时间、版本和测试/文档中的数量与哈希是否需要同步。

构建、测试入口、发布和 CI 会对照 `scripts/common.ps1` 中固定记录的大小与 SHA-256 校验 `runtime/Tonga.dll`。不要用普通改动手工替换该文件；确需升级时，必须从验证过的 Tonga-Admin-V9 基线通过 `tools/TongaLanPatch` 可复现构建，并在同一个明确说明来源和验证结果的改动中同步更新脚本、文档和所有哈希记录。

随附运行时的专长重置另有独立离线测试，复现基线、构建及运行方式见 `tools/TongaLanPatch/README.md`。

测试运行器不是 xUnit/NUnit。它在 `tests/TongaPilot.Tests/Program.cs` 的 `Main` 中依次调用 `RunAsync("名称", 测试方法)`；失败时输出 `FAIL ...` 并返回非零退出码。当前基线是 49 项测试通过（含语言规范化、默认 `zh-CN`、英文字典/叠加词典、`settings.json` 语言字段、启动器数据目录与旧位置迁移、房间默认值/规则 profile 与密码排除、Tonga.dll 解析优先级、服务器列表刷新率映射与延迟主机解析、BFV 地图目录与内部路径/译名、LL1 局域网房间协议/查房码和本机回环目录握手、LAN 运行时会话文件与运行时标记、房间玩家推送解析、认证阶段 RCON greeting 处理器、`PendingLaunchRequest` 启动请求复用窗口、启动方式选项、自定义启动 URI 校验与安装渠道识别、后台进程清理白名单/会话过滤和服务停止接缝、`preround` 语义映射、官方 6 类/47 项与 31 项可编辑目录/单位/极性/格式往返、灰显占位和扩展项、运行时结构化设置解析、Bot 插件提交发现/固定提交下载/进度/身份清单与仓库选择、插件卸载的备份和 modlist 清理、`ServerSettingsStore` 文件读写以及 `RotationText` 轮换文本解析）。新增测试必须：

1. 在 `Main` 中注册，并在同一个类中实现一个 `Task` 测试方法；
2. 用 `Check(...)` 断言，保持离线、可重复，不访问真实公共 API、BFV、EAAC、RCON 或本机用户配置；
3. 临时文件放在唯一临时目录下并在 `finally` 中清理；HTTP 测试使用现有 `StubHandler`，RCON 测试使用本机回环 mock 服务器。

验证 UI 初始化可用（会创建窗口，约 3.5 秒后自动退出，不连接 RCON）：

```powershell
src\TongaPilot.App\bin\Debug\net8.0-windows\TongaPilotLauncher.exe --ui-smoke-test
# 设置页布局冒烟必须同时传入两个参数；只传 --ui-smoke-tab=1 不会自动退出。
src\TongaPilot.App\bin\Debug\net8.0-windows\TongaPilotLauncher.exe --ui-smoke-test --ui-smoke-tab=1
# 帮助页布局冒烟。
src\TongaPilot.App\bin\Debug\net8.0-windows\TongaPilotLauncher.exe --ui-smoke-test --ui-smoke-tab=2
```

以下显式探针会接触真实本机环境，默认不要运行，除非用户明确要求：

- `--live-env`：只读检查本机进程、端口、日志和配置。
- `--rcon-probe`：仅在 BFV 与 `Tonga.dll` 已运行时使用；会读取真实配置并认证本地 RCON。
- `--inject-selftest <dll>`：向测试用 `cmd.exe` 注入一个自行编译的无害测试 DLL。不要把真实 BFV 或其他非测试进程作为目标。

不要把“启动真实 BFV”“测试真实 EAAC 改名”“修改系统 `tonga://` 关联”“连接真实 RCON 并发送 Host/Join 命令”作为常规自动化步骤。涉及这些操作必须由用户明确要求并使用其本机环境。

## 必须保持的行为不变量

### 启动页与功能门禁

- 打开时只存在“启动”“设置与诊断”和“帮助”这类外壳工具页；功能页仍必须等“启动游戏”经过完整流程、直到本地 RCON 认证成功才调用 `SetFeatureUi(true)` 显示。0.7.1 起点击“启动游戏”直接进入启动流程，不再弹出启动确认框。
- 0.7.1 起用户可见的消息/确认/输入弹窗统一使用 `UiMessageBox` + `HudDialog` 的 HUD 深色样式，不再直接调用原生 `MessageBox.Show`；弹窗文案保持动作导向的短句，具体异常和路径细节写入日志，不在界面堆叠实现细节。删除启动确认属明确需求，其他会切换游戏会话、覆盖文件或立即影响服务器的确认仍保留。
- 仅主菜单顶部提供“返回启动页”；返回启动页、手动断开、RCON 断线或关闭启动器时，都要断开/清理 RCON 并隐藏功能页；“返回启动页”和退出还要恢复 EAAC。除用户在启动页确认“清理后台进程”外，启动器不自动关闭 BFV。
- 0.31.0 起启动页状态卡在启动长时间无进展、失败或取消等待后按需显示“清理后台进程”；只有用户明确确认后才执行，清理 BFV、EADesktop、EASteamLauncher、EASteamAuthHelper、EALaunchHelper、EALauncher，并通过 Windows 服务控制管理器停止 EABackgroundService。不得自动触发，不得结束 Steam 或 EAAC 服务，不得使用 `EA*` 通配进程名或修改/删除游戏文件；执行前取消启动等待、恢复 EAAC、关闭 RCON/功能门禁并清除待复用启动请求，执行后不自动重新启动游戏。
- 0.31.2 起底部状态栏右侧“帮助”链接、“语言”标签和语言下拉框放在单行 `TableLayoutPanel` 中，并对每个子控件使用 `CenterRowControl` 垂直居中；不要改回 `FlowLayoutPanel` + `CenterFlowChildren` 的自动边距，短文本会因组合框高度与 PreferredSize 的差异比左侧状态文字偏高。状态栏左侧的游戏、控制、版本文本仍使用与右侧同一中线的状态栏行。
- 0.31.1 起加载界面（`LauncherLoadingView`）的窗口尺寸、几何和文字必须共用同一个有效缩放比（由 `DeviceDpi` 计算并在放不进屏幕工作区时按工作区等比钳制），该缩放比由 `MainForm` 经 `LauncherLoadingThread`/`LauncherLoadingWindow` 显式传入；文字不得直接把 `UiTheme` 的点字体交给 `Graphics.DrawString`，必须按该缩放比把 96-DPI 设计字号换算成像素单位字体后再绘制和测量，否则 GDI+ 会按系统/主显示器 DPI 解析点字体，在混合 DPI 的 100% 显示器上出现字体按 150% 放大的比例错位。加载界面仍使用原 560×300 逻辑尺寸和原设计字号/排版。
- 不要在启动前显示主菜单、在线/局域网房间页、控制台、管理等功能入口，也不要绕过解锁条件。不要为了页面截图或调试在提交代码中保留绕过启动/RCON 门禁的常驻入口；临时预览代码必须在验证后移除。

### EAAC 临时改名

- 只处理 BFV 可执行文件同目录下的 `EAAntiCheat.GameServiceLauncher.exe` 和 `EAAntiCheat.GameServiceLauncher.exe.bak`；只改名，不修改文件内容、不杀 EAAC 服务、不删除文件、不实现通用反作弊绕过。
- 只有 BFV 尚未运行时才在启动前调用 `EaacBypass.Disable`。BFV 已在 EAAC 保护下运行时必须提示用户先退出，不能对运行中进程补做改名。
- 注入成功（或发现 `Tonga.dll` 已加载/已有控制 listener）后立即恢复；取消等待、启动失败、返回启动页、断开以及关闭时也要恢复。新增失败分支时必须检查是否需要恢复 EAAC。
- 保留原版语义：`Disable` 可用活动文件覆盖旧 `.bak`；`Restore` 不覆盖已存在的活动文件，若 `.exe` 与 `.bak` 同时存在则报告 `Conflict` 并保留两者。修改这些语义需同步更新测试和文档。

### 启动、注入与控制端口

- 启动 BFV 默认通过 Steam 官方协议 `steam://run/1238810`，可在启动页切换到 EA 的 `origin://launchgame/196216`，或在下拉菜单的“自定义”项输入一个 ASCII 协议 URI（`customLaunchUri`，保存为 `launchMethod=custom`）；通过 `ShellExecuteA(open, <协议 URI>, SW_SHOWNORMAL, 空参数, 空工作目录)` 请求对应协议处理程序，不直接启动或向用户展示中间 `bfv.exe`。启动方式默认 `steam`，保存在 `settings.json` 的 `launchMethod`；菜单选择只保存启动方式，不会自动启动，真正启动仍要点击“启动游戏”。检测到 EA 安装且保存为 Steam 时实际使用 EA 启动，不静默改写已保存的 Steam 默认值；检测不到安装渠道时保留两个选项；自定义 URI 无效时按安装渠道回退 Steam/EA。启动方式选择不替代 EAAC 临时改名、注入和控制连接门禁。
- 启动后每 200 ms 扫描所有 `bfv.exe`，等待 `Extension.Twinkle.Codec.dll` 后注入 `Tonga.dll`；注入失败每 500 ms 重试。等待流程没有固定总超时，只能由取消或关闭结束。不要把它改回只看单个初始进程或加短超时。
- 启动等待进度只显示三个阶段：`等待 Steam/EA 拉起 BFV`、`等待 BFV 初始化`、`等待控制端口/RCON 认证`；不显示已等待秒数，仍需写低频心跳日志，超过 90 秒只做非阻塞提示，不得自动取消或变成固定总超时。
- 取消等待会立即恢复 EAAC，但不会撤销已经发出的启动请求。同一进程内 3 分钟复用窗口内再次点击时必须先重新临时处理 EAAC，再继续等待原请求，不重复发起启动方式请求；复用请求同时记录启动方式，切换启动方式后只能继续等待原请求（切回原方式）或等待窗口过期，不能把旧请求当成新方式的结果。超出窗口后才允许重新发起。复用窗口不是等待超时。
- 不再提供“连接游戏”按钮或“关闭启动器后可直接重新连接”的承诺。BFV 已运行、`Tonga.dll` 已加载时，启动页只用“启动游戏”尝试附加并认证 RCON；真实测试确认 TONGA 在最后一个控制连接断开后可能停止接受新的控制连接（即使 11790 仍在监听）。没有 listener 时必须立即提示完全退出 BFV 后重新启动；有 listener 但认证失败时按连接失败处理并建议重启 BFV。除用户明确要求并确认关闭语义外，不要擅自增加后台常驻 RCON 连接/托盘进程来实现复连。
- 模块状态区分已加载、未加载、无法读取。`Unknown` 不能当作“未加载”；已有本地控制 listener 时应跳过注入直接尝试 RCON，找不到 listener 时提示用户先退出 BFV。
- 启动器当前版本运行时不修改、替换或下载 `Tonga.dll`。后续启动器自动更新功能实现后，仅允许在完整发布包更新流程中，于 BFV 已退出且更新清单哈希校验通过后替换启动器目录中的随附 `Tonga.dll`；随附运行时仍必须由维护者通过 `tools/TongaLanPatch` 从验证基线构建并同步哈希/文档。不得借此单独下载运行时，也不得修改 `%APPDATA%\TONGA\Tonga.dll`、用户显式选择的运行时路径或 BFV 游戏目录中的文件。启动器默认优先使用启动器目录随附的静态 `Tonga.dll`，其次回退 `%APPDATA%\TONGA\Tonga.dll`，用户显式选择的路径优先；路径和哈希用于展示/校验，注入目标必须来自启动器目录、回退位置或用户确认的本机文件。

### 本地控制协议

- RCON 帧为 4 字节小端长度前缀加 JSON 字节，长度包含结尾 NUL；解析时兼容带/不带 NUL 的回复。
- 认证字段是 `m_Password`，值为 `rcon_pass + "w1@f._KDSFXV"` 的 UTF-8 SHA-256 小写十六进制。公开 MARNE 文档写的是旧字段 `password`；以当前实现和测试为准。
- 所有标量值必须是 JSON 字符串，布尔标志用 `"0"`/`"1"`（例如 `m_Port`、`m_MaxClientCount`、`m_IsSpectator`、`m_UseProxy`、`m_Tickrate` 等）。不要“顺手”改成 JSON 数字或布尔值。
- 主机加入密码字段是 `server` 命令的 `m_Password`，不是 `m_ServerPassword`。
- 本地控制端口优先取最近日志的 `Remote control is listening on port N`，再取 `lanip` 的末尾端口，最后回退到 BFV 的唯一 LISTEN 端口。不要把 `rcon_port` 当作本地控制端口。
- 认证失败不要自动重试；认证首响应等待超时默认 10 秒，可在“设置与诊断”中配置为 1–60 秒；keepalive 为 10 秒。认证成功后若连接丢失，要重新锁定功能页。

### 局域网运行时模式

- 随附 `Tonga.dll` 的 LAN 模式由 `tools/TongaLanPatch` 构建；更新补丁或基线时必须重新确认 `.tglan`、worker 指针修复点和会话布局，并同步 `runtime/Tonga.dll`、`scripts/common.ps1`、C 桩测试与所有哈希文档。
- LAN host/client 操作在写入 `lan-mode.bin` 前必须确认所选运行时含 `TongaPilot-LAN-runtime-v1` 标记；缺失时显示明确错误，不能静默发送私有端点的 `client` 命令。
- `lan-mode.bin` 的 host/client 角色、目标匹配和过期语义必须与 `tools/TongaLanPatch/lan_runtime.c` 保持一致；在线模式在文件缺失/无效/角色或目标不匹配时必须调用原始 worker。0.14.0 起 LL1 房间 Offer 为 v2 格式（地图/模式/玩家/状态元数据），只接受当前格式，不兼容旧版 Offer；格式和边界见 `doc/局域网运行时模式.md`。
- 会话 key/IV 由房间 ID 与游戏端口确定性派生，不是秘密密钥交换；LAN 模式仍依赖 EA/Steam、仅支持同一私有 IPv4 子网。没有真实双机验证时不得写成已验证。

## 配置与数据安全

- 原 `%APPDATA%\TONGA\Tonga.cfg` 由 `TongaConfig` 作为兼容视图读取；保存时必须保留未知字段和原 JSON 类型，只更新明确修改的键。`Tonga.cfg`、`logs\*-TONGA.log`、`ServerSettings.txt`、`Profiles`、`api-identity.pem` 属于 TONGA 运行时，位置固定为 `%APPDATA%\TONGA`，不要迁移到启动器目录。启动器不再用 `Tonga.cfg` 保存主机默认值或回写兵力/回合/准备阶段/刷新率/旁观等字段；`Tonga.cfg` 只保留 RCON 凭据窄写入（保留其余字段）和设置页的显式主机默认值导入（不导入密码）。
- 独立“服务器设置”页是房主页：必须存在在线或局域网房主会话，`ServerSettingsPage.CanEnter` 在导航前校验，入口仅位于在线/局域网房间控制页；非房主不能进入，但仍可在在线/局域网房间设置页右侧的嵌入式面板中编辑本地规则 profile。服务器设置页保存到启动器规则 profile；`应用到主机` 仅在检测到在线/LAN 房主会话且 RCON 已认证时可用，先保存再发送 `serversettings`，发送成功只能表述为“已发送”，不能写成游戏内已生效。主机页/房间页的兵力值、回合时间和禁用准备阶段与规则 profile 通过 `HostSettingsRuleSync` 共用值；不能重新建立独立的 `Tonga.cfg` 持久化来源。服务器规则页只展示 BFV 官方 6 类结构化设置（战地一遗留项已移除）；Tonga 扩展字段保留在规则 profile 中但右侧面板不再显示，其中 `Game.DisablePreRound` 由房间设置左侧复选框维护。官方未实现项保留灰显占位且不参与持久化/发送，原始文本和旧 `ServerSettings.txt` 兼容 API 保留在 Core，但界面不再提供原始文本编辑或导入入口，未知/自定义行仍需在 profile 和发送文本中保留。
- `%APPDATA%\TONGA\lan-mode.bin` 是启动器为 LAN 运行时模式写入的 312 字节、15 分钟过期会话文件（由 `LanRuntimeMode` 生成，随附运行时只读）。房主停止/断线/退出时清理；不得将其内容写入日志或迁移到启动器数据目录。
- 启动器自己的数据默认保存在 `%LOCALAPPDATA%\TongaPilot`：`settings.json`、`profiles\room.json`、`profiles\server-settings.json` 和 `logs\launcher.log`；不再探测程序目录写权限，显式便携数据目录仅作为 API/调用方选项保留。首次启动由 `LauncherDataMigration` 从旧程序目录和 `%LOCALAPPDATA%\TongaLan` 导入缺失的启动器文件，保留旧文件；旧 `settings.json` 的地图/模式/UseProxy 迁移到房间 profile。不迁移 TONGA 运行时文件、不复制 `Tonga.cfg`/`ServerSettings.txt`。写入使用临时文件后原子替换，UTF-8 无 BOM，保持现有 JSON 格式。
- 静态运行时 `Tonga.dll` 保存在 `runtime/Tonga.dll`，由 App 项目复制到输出/发布目录；当前为 Tonga-Admin-V9 + LAN 补丁 + 专长重置修复构建，记录哈希为 `03A2996CAF6ADB45C3CD32B16E76E47505CB35CB0FC6283C1FA62E017D580817`（9,430,528 字节）。启动器默认使用启动器目录副本，`%APPDATA%\TONGA\Tonga.dll` 仅作回退；除后续启动器自动更新在完整发布包更新中替换启动器目录随附副本外，不要自动删除或覆盖旧副本。`api-identity.pem`、`Profiles`、`Tonga.bk` 等运行时身份/状态文件仍留在 AppData，不打包。
- `rcon_pass` 视为秘密：不要打印到日志、控制台或异常消息，也不要提交任何真实密码、令牌、用户目录内容或本机路径。
- 不要覆盖原始 `TongaLauncher.exe` 或 `%APPDATA%\TONGA\Tonga.dll` 等用户运行时文件；随附副本的常规升级来源仍按 `tools/TongaLanPatch` 的基线/哈希流程生成，后续自动更新功能只能在完整发布包更新中替换启动器目录随附副本，不得改动用户副本或游戏目录。0.6.1 起启动器不提供 `tonga://` 处理程序注册，也不得自动或手动写入 `HKCU\Software\Classes\tonga`；`tonga://` 只作为房间链接由界面或启动参数解析。

## 版本号与发布协同

- 版本号固定为三位 `MAJOR.MINOR.DEV`，从 `1.0.1` 起按以下规则递增：
  - `MAJOR`（大版本）：仅在存在不兼容变更（配置格式、数据目录、协议或需要不同 TONGA 运行时等）时升级；不同大版本之间不兼容。
  - `MINOR`（小版本）：每个 release 版本发布后的第一次修改升级 `MINOR`，并将 `DEV` 归零；该次修改若同时包含不兼容变更，则升级 `MAJOR` 并归零后两位。同一 release 周期内的后续修改不再升级 `MINOR`。
  - `DEV`（开发版本）：每次代码或仓库修改都递增；`MAJOR`/`MINOR` 升级时从 0 重新开始。
  - 示例：已发布 release `1.0.1`，下一次修改为 `1.1.0`，之后每次修改依次为 `1.1.1`、`1.1.2`……；发布下一次 release 后的第一次修改再升为 `1.2.0`。
- **每次修改都必须更新版本号**：修改 `src/TongaPilot.App/TongaPilot.App.csproj` 的 `<Version>X.Y.Z</Version>`（三位数字，不带 `v`）。纯文档、测试或脚本修改也按上述规则递增。
- 版本号以当前分支和最新远端版本为基准计算；修改前先同步远端，禁止重复版本号或把同一版本号用于两份不同内容。
- **PR 只在明确要求时创建**：不要每次修改后自动创建、主动建议创建或默认把修改转成 PR。只有用户或项目负责人明确要求创建 PR 时才创建 PR；没有 PR 要求的日常修改仍须按“修改提交与远端同步”一节提交并推送，但不创建 PR。创建 PR 时仍须按本节规则更新版本号和相关文档。
- **release 版本只由项目负责人手动发布**：负责人在选定的已合并提交上创建 `vX.Y.Z` tag（必须对应 `<Version>` 为 `X.Y.Z` 的提交）并对外发布。普通作者和合并不得自行打发布 tag、声称版本已发布或改写已发布历史；不是每个版本都会发布为 release。
- 版本号的唯一来源是 `TongaPilot.App.csproj` 的 `<Version>`。`LauncherVersion` 从程序集元数据读取，界面、`User-Agent` 和启动日志都必须使用它或从它派生，不要在代码中硬编码版本号。
- 更新版本号时同步：本文件开头的当前版本、相关设计文档页首的“当前版本”、`doc/development/版本更新说明.md` 的本次记录。README 不要求随每次版本号修改，只在新增功能、现有表述需要修正或发布新的 release 版本时更新（见“README 书写规则”）。不要改写历史版本记录和已发布 tag。
- 版本号变化后按“构建与测试”重新构建 Debug/Release、运行离线测试、在改动影响 UI 启动路径时运行 `--ui-smoke-test`，并重新生成两个 `dist/` 目录（`dist/` 不入库，release 版本由负责人分发）。提交说明中写明本次版本号、变更级别和实际验证结果。
- release 版本发布时，负责人确认源码与 `dist/` 版本一致、验证记录完整，更新正式发布信息并打 `vX.Y.Z` tag；发布后发现问题按新版本号规则递增并在新提交中修复，不在已发布版本上修改内容。

## README 书写规则

`README.md` 面向使用启动器的玩家，不是内部设计文档；内容以“能做什么、怎么用、当前版本有什么、如何从源码生成产物”为主。

- 保持现有章节结构（项目简介与版本状态、使用限制、核心特性、功能支持与验证状态、快速开始、文件布局与数据位置、重要边界、开发者指南、文档索引、开源许可），不要随意增删或重排大章节；优化时以修改文字和必要的条目为主。
- 核心特性、版本说明和功能表格用玩家能理解的功能与结果描述，突出启动器支持的能力以及版本新增或变化。不要写实现方式、内部协议字段与端口、缓冲区/防抖/双缓冲、测试桩、CI 或代码组织等实现细节；这些放在 `doc/` 或本文件。表述要简洁明了，概述玩家可见的功能和结果，避免冗长。
- **README 不随每次代码提交修改。** 只有新增功能、README 中已有表述需要修正，或发布新的 release 版本时才更新；分页、样式、内部重构、测试和构建脚本等小细节不要写入 README。
- 版本状态只标注最新 release 版本及状态，不要求随每个开发版本号修改；不得把开发版或未发布版本写成 release 版本，不得把仅离线验证的功能写成真实游戏已验证。验证状态区分「已实现 / 部分实现 / 未实现」和「真实环境已验证 / 仅离线测试 / 待验证」。
- 快速开始按玩家操作顺序写清前置条件、点击入口、等待/取消/重连限制和退出行为；语言切换、路径设置和数据位置等只说明玩家能看到或需要操作的部分。
- 文件布局只保留玩家需要知道的程序、配置、日志和随附运行时位置；哈希、基线和补丁实现细节链接到 `runtime/README.md` 等文档，不在 README 展开。
- 开发者指南保留“从源码编译生成产物”的可执行步骤（环境要求、Debug/Release 构建、测试、两种发布命令及产物位置），具体构建和验证细节链接到 `doc/编译与构建.md`；不要罗列只有维护者使用的诊断探针和 CI 实现细节。
- 仅当新增功能、README 现有表述需要修正或发布新的 release 版本时更新 README；更新时检查其中的名称、路径、命令和数量是否仍然一致，不确定的内容先查源码或脚本，不臆造功能。不要因版本号、分页等小改动每次提交都修改 README。
- README 使用简体中文，产品名、程序名、数据目录和命令必须与实际仓库一致（如 `Tonga-Pilot`、`TongaPilotLauncher.exe`、`Tonga.dll`）。

## 改动与文档同步

- 协议、UA/配置格式、UI 流程、EAAC/注入时序或测试范围改变时，更新 `README.md` 和 `doc/整体设计与实现.md`，涉及 UI 时同时更新 `doc/UI设计与实现.md`，页面/模块边界变化时更新 `doc/架构与协同开发.md`；运行时接口或行为结论变化时更新 `doc/TONGA运行时接口与行为约束.md`。版本过程记录和验证日志放在 `doc/development/`。
- 文档必须区分“已自动化测试”“已在真实 BFV/TONGA 验证”和“仅离线测试/待验证”。不要把仅经过 mock 或离线协议测试验证的 Join、Host、`updateserver`、`restartround`、管理命令、地图轮换或服务器设置写成真实环境已验证。
- 每次修改按“版本号与发布协同”更新 `TongaPilot.App.csproj` 的 `<Version>` 和相关版本说明；界面版本、`User-Agent` 和启动日志从程序集版本派生，不得各自写死。release tag 和对外发布由项目负责人手动完成。
- 发布命令见 README；每次修改源码后都必须重新构建并生成 `dist/` 产物（见“构建与测试”）。发布后应说明实际构建配置、验证范围和未验证项。
- 完成前运行与改动相关的 Debug 构建、Release 构建和默认离线测试；改动 UI 启动路径时再运行 `--ui-smoke-test`，并报告确切的通过/失败结果。完成修改后按“修改提交与远端同步”提交并推送远端。

## Bot 行为模块

0.20.0 在房间玩家操作旁提供 Bot 新增和单体移除，通过当前插件局内文件桥接按队伍管理，复用已认证本地房主门禁。启动页的“更新 Tonga-Bots”从 MarneBF/Tonga-Bots main 获取源码，三方合并后保留行为命令和启动器桥接，并在同一操作中部署到用户选择的游戏目录。无法安全合并时拒绝替换，安装时保留配置、data 和其他 modlist 条目。首次安装或更新插件代码需重新创建对局。上游快照和许可边界见 bots/SOURCE.md，操作说明见 doc/Bot行为控制.md。

0.20.1 修复 Bot 行为页把上游源码下载错误地绑定到房主会话状态，避免更新操作被定时检查立即取消。网络超时和中断会显示独立提示。

0.20.2 将 Tonga-Bots 更新移至启动页。0.20.3 将按钮命名为“安装或更新人机插件”，自动定位目标实例并检测 plugins、modlist.txt 与 Tonga-Bots 结构，首次安装时补建目录和注册条目。0.20.4 直接下载 main 分支源码 ZIP，依次尝试 GitHub 和 CNB 镜像，以源码 SHA-256 快照追踪上游基线，不请求 GitHub REST API。一次操作完成上游合并与游戏实例部署，并保留配置、data 和其他 modlist 条目。Bot 行为页不再提供单独安装按钮。0.20.5 修复 Bot 数量管理对话框的自绘下拉列表空白问题。0.20.6 修复移除 Bot 后自动人数目标重新平分造成的跨队变化，并限制新增后每队总人数不超过 32。0.20.7 将 Bot 移除改为数量与目标队伍，并将新增和移除的队伍名称统一为同盟国、轴心国。

0.22.0 起启动页显示本机安装清单中的上游提交和远端最新提交，窗口显示后静默检查更新，并提供“检查更新”手动入口；未安装或插件不完整时按钮显示“安装人机插件”，有效已安装时显示“更新人机插件”。联网下载在插件状态卡内显示真实字节进度，随后显示校验、合并和安装阶段；使用 GitHub/CNB 的 Git 引用发现解析提交并下载固定提交归档，不请求 GitHub REST API，提交不可解析时可回退分支归档但必须显示“提交未知”。安装清单写入插件目录，保留旧安装兼容；不要在启动页加入长段解释文本，只保留状态和指导操作的短句。

0.23.0 起“设置与诊断”的“人机仓库”可替换更新源，接受 GitHub/CNB HTTPS 仓库地址和 GitHub `owner/repo` 简写，固定 `main`，保存到 `settings.json` 的 `botPluginRepositoryUrl`。默认官方仓库保留 GitHub/CNB 镜像回退，自定义仓库只使用填写的来源；保存新仓库后清空旧检查结果并立即重新检查，更新进行中禁止更换仓库。地址无效时显示短错误，不保留无效配置。

0.23.1 起缺少 `TongaPilot-install.json` 的旧安装如果源码与随附插件一致，显示随附 `upstream-base.json` 中的提交号；比较忽略 `Shared/Config.lua`、`data`、测试、安装清单和文本换行差异，且只用于显示、不写游戏目录。安装清单存在时优先使用；源码不一致时仍显示“提交未知”。

0.24.0 起状态卡提供危险样式的“卸载”，存在插件目录或 `Tonga-Bots` 登记即可用，检查和插件操作期间禁用。卸载需完全退出 BFV 并确认；把活动插件目录和原始 `modlist.txt` 备份到 `.Tonga-Bots-backups`，移除活动插件目录并删除 `modlist.txt` 中全部 `Tonga-Bots` 行，其他条目和注释不变。备份不自动删除；失败时尝试回滚，回滚也失败时保留备份并报告错误。安装、更新和卸载共享插件操作互斥状态，操作期间禁止启动游戏和更换仓库。

0.25.0 起点击“安装人机插件”或“更新人机插件”仍进入确认框，但确认框对所有状态提供“联网安装/联网更新”与“使用随附版”两个动作；随附版不联网，直接部署启动器随附的集成插件，并明确提示可能落后于最新提交。已是最新时仍可进入确认框重装或修复。随附包与纯上游目录 `Tonga-Bots-base` 均须保留在发布物中；后者是三方合并基线，`upstream-base.json` 哈希不能替代基线文件。
