# Tonga-Pilot 界面设计与实现

当前版本：`1.4.0`。本文描述当前实现；历史 HUD/WinForms 设计只保留在开发记录中，不再代表现行界面。

## 1. 技术基线

- 正式前端为 **WinUI 3 / XAML**，基于 `Microsoft.WindowsAppSDK 1.8.260921001`、`Microsoft.Windows.SDK.BuildTools 10.0.26100.6584`（见项目文件固定版本）与 .NET 8。
- App 项目目标框架为 `net8.0-windows10.0.19041.0`、`win-x64`，最低系统版本 `10.0.17763.0`（Windows 10 1809）；Core、Application 与测试保持 `net8.0-windows`。
- 只使用微软官方 WinUI / Windows App SDK 依赖；没有 WebView 主界面、WPF 第二套 UI、第三方皮肤库或旧 WinForms 控件运行路径。
- 版本号只从 App 程序集元数据读取（`LauncherVersion`）。

## 2. 分层与目录

| 层 | 位置 | 职责 |
| --- | --- | --- |
| Core | `src/TongaPilot.Core/` | 配置、协议、地图/模式目录、进程/文件、注入、局域网、Bot 插件、更新、本地化与设置存储；不引用任何 UI 框架 |
| Application | `src/TongaPilot.Application/` | `LauncherContext`、`LauncherRuntimeService`、`LauncherAccessPolicy`、`NavigationHistory`、更新/Bot 插件/加入流程服务、会话与展示模型、MVVM 基类；不依赖 WinUI/WinForms/WPF、页面或 DispatcherQueue |
| App ViewModel | `src/TongaPilot.App/ViewModels/` | 页面状态、输入草稿、校验、命令、列表分页与显示文本；不持有页面实例、不直接操作协议或用户目录 |
| App View | `src/TongaPilot.App/Views/`、`Controls/` | XAML 布局、样式、键盘焦点、选择与原生控件；代码后置只处理纯 UI 行为和平台事件转发 |
| Platform | `src/TongaPilot.App/Platform/` | `WinUiDispatcher`、`WinUiDialogService`（串行 ContentDialog / 文件与文件夹选择器 / 剪贴板 / 打开链接）、`ThemeService`、`MapImageCache`、原生消息框回退 |

`MainWindow.xaml.cs` 负责窗口、标题栏、`NavigationView`、页面视图缓存、上下文命令栏、状态栏、关闭协调与单实例参数转发；不承担启动、RCON 或页面业务编排。业务编排在 Application 的运行时服务与各 ViewModel/协调服务中。

## 3. 窗口与标题栏

- 初始窗口按系统 DPI 使用约 1320×880 逻辑像素并在主显示器工作区内居中、限制最大尺寸；最小逻辑客户区 1080×700，通过 `SetWindowSubclass` 拦截 `WM_GETMINMAXINFO` 按当前 DPI 换算最小 `ptMinTrackSize`。
- 使用 `Window.ExtendsContentIntoTitleBar = true` + `SetTitleBar(AppTitleBar)`：标题栏第一行显示应用图标、Tonga-Pilot 与当前页名；最小化/最大化/还原/关闭为系统标题栏按钮，不手绘图标，保留 Snap Layouts、双击、任务栏与多显示器放大行为。右侧按 `AppWindow.TitleBar.RightInset / RasterizationScale` 留出系统按钮区域。
- 窗口标题与标题栏、导航项、命令栏标签随语言即时更新；主题切换只更新 `RequestedTheme` 与标题栏按钮颜色，不重建窗口或页面。
- 关闭由 `AppWindow.Closing` 协调（详见第 8 节）。

## 4. 外壳导航与状态栏

- 左侧 `NavigationView` 使用 `PaneDisplayMode="Auto"`，窄窗口自动折叠；启动前菜单只有「启动」「帮助」「设置与诊断」。
- 本地 RCON 认证成功后解锁功能页：主菜单、在线房间列表 / 在线房间设置 / 房间控制台、局域网房间列表 / 局域网房间设置 / 局域网房间控制、地图轮换、服务器设置、Bot 行为、控制台。`NavigateAsync` 在每次导航时再次经 `LauncherAccessPolicy.CanEnterPage` 校验认证与上下文（例如房间控制台需房主会话，独立服务器设置仅房主可进）；未解锁时功能菜单隐藏，房间相关入口禁用并给出原因。
- 页面先由 `ShellViewModel` 创建轻量 ViewModel；XAML 视图在首次显示时创建并缓存在 `PageHost` 中，通过 `Visibility` 切换。页面切换调用旧页 `OnDeactivated` 与新页 `OnActivated`；ViewModel 的状态、草稿、选择、分页与连接不随视图隐藏或语言切换丢失。
- 上下文命令栏位于页面内容上方，按状态显示「返回」「返回主菜单」「关闭房间」「返回房间控制台」「控制台」「返回启动页」；命令关联到 `ShellViewModel` 与 `LauncherContext` 的门禁/清理流程，不直接改 RCON 状态。
- 底部状态栏显示游戏状态（`游戏: 未运行 / 运行中 PID … / Tonga.dll / 模块不可读`）、RCON 状态（`未连接 / 已连接 host:port / 已断开`）、程序集版本、GitHub 仓库链接、帮助入口，以及全局主题与语言选择器（简体中文 / English）。
- 主题：`ThemeService` 将设置 `system` / `light` / `dark` 映射为 `ElementTheme.Default` / `Light` / `Dark`；在 SDK 报告支持、系统未开启高对比度且「透明效果」开启时设置 `MicaBackdrop`，否则隐藏 Mica 并显示不透明纯色 `ApplicationPageBackgroundThemeBrush`。高对比度下使用系统资源与系统标题栏颜色。系统主题/高对比度变化通过 `ActualThemeChanged` / `AccessibilitySettings.HighContrastChanged` 响应，不采样桌面或使用未公开 API。

## 5. 主题、排版与视觉

- 以 Windows 11 设置/文件资源管理器为基准：原生 Fluent 控件、系统圆角、`CardBackgroundFillColorDefaultBrush`/`CardStrokeColorDefaultBrush` 卡片、`ThemeResource` 文字与分隔线、系统强调色按钮（`AccentButtonStyle`）。共享样式集中在 `App.xaml`：`TongaCard`、`TongaPageTitle`、`TongaPageSubtitle`、`TongaSectionTitle`、`TongaBody`、`TongaSecondary`、`TongaCaption`。
- 正文使用系统 UI 字体并回退中文；等宽字体（Consolas）只用于控制台日志与轮换编辑等技术文本。页面在 `ScrollViewer` 中自然换行；在线/局域网列表使用虚拟化 `ListView`，不放入无限高度滚动容器。
- 页面代码全部为 XAML 控件（SplitButton/MenuFlyout、ComboBox、NumberBox、Slider、CheckBox、ListView、ItemsControl、ProgressBar/ProgressRing、ContentDialog 等），不再使用 GDI 自绘画布、隐藏 WinForms 控件树或 HUD 绘制缓存。
- 应用图标在窗口标题栏、启动页与 `AppWindow` 图标中使用 `Assets/launcher-icon*.svg` 与 `launcher-icon.ico`；地图缩略图从嵌入资源按需解码并由 `MapImageCache` 缓存。

## 6. 页面与功能对应

| 页面 / PageId | View / ViewModel | 主要能力 |
| --- | --- | --- |
| 启动 `start` | `StartPage` / `StartPageViewModel` | 启动方式单选（Steam / EA / 自定义 URI）并即时保存；启动、继续等待、取消等待；90 秒慢启动提示与清理后台进程入口（危险确认、默认取消）；Bot 插件卡（本地/最新提交、检查、安装/更新、卸载、进度/详情）；启动器更新卡（自动/手动检查、版本、说明、立即更新/取消、打开 Release）；设置与诊断入口 |
| 设置与诊断 `settings` | `SettingsPage` / `SettingsViewModel` | 更新仓库与自动检查；bfv.exe 路径自动查找/浏览；Tonga.dll 路径/默认/浏览/SHA-256 与来源；人机仓库；控制主机/端口/RCON 认证超时；RCON 密码显示与保存（写 Tonga.cfg，需重启生效）；自动复制诊断信息（不含秘密）；导入 Tonga.cfg 非秘密主机默认值；重新加载配置；断开 RCON；打开 TONGA 数据目录/启动器目录/日志；协议边界说明 |
| 帮助 `help` | `HelpPage` / `HelpViewModel` | 在线联机、局域网联机、游戏房间设置、人机控制四模块；人机控制列出 20 项参数说明 |
| 主菜单 `main-menu` | `MainMenuPage` / `MainMenuViewModel` | 在线创建/加入、局域网创建/浏览；更多工具（Bot 行为、控制台、设置与诊断） |
| 在线房间列表 `online-list` | `OnlineServersPage` / `OnlineServersViewModel` | 目录刷新、自动刷新（30 秒、仅页面可见时）、筛选草稿与搜索/Enter 应用、分页（10/20/50，默认 20）、地图缩略图、状态徽标、玩家、延迟（可见行 ICMP 近似）、NAT；单击行或 Enter 进入详情 |
| 房间详情 `online-room-detail` | `OnlineRoomDetailPage` / `OnlineRoomDetailViewModel` | 公共目录只读参数、六类公共规则、两队玩家名单；30 秒刷新、404 下线、失败保留上次数据；参战/观战（密码提示与确认）、退出房间、复制 `tonga://` 链接；仅表示加入请求已发送 |
| 在线房间设置 `online-setup` | `OnlineHostPage` / `OnlineHostViewModel` | 全部房主参数（服务器名/密码、模式与兼容地图、最大玩家、兵力值、回合时间、刷新率、禁用准备阶段、主持者观战、UseProxy）；47 项开房内嵌服务器规则；保存为默认；创建确认→确保运行时→发送并只在门禁仍通过时建立房主会话→进入房间控制台；规则未确认时明确警告 |
| 房间控制台 `room-console` | `OnlineRoomPage` / `OnlineRoomViewModel` | 房主会话专属；开始下一回合、保存为房间默认、地图轮换/服务器设置/Bot 行为/控制台入口；共用玩家面板（换边、踢出、按数量与队伍新增/移除 Bot） |
| 局域网房间设置 `lan-setup` | `LanHostPage` / `LanHostViewModel` | 房主参数（隐藏 UseProxy）、47 项内嵌规则、局域网网卡枚举/刷新；名称校验；运行时 LAN 模式校验；创建确认→确保运行时→启动 LAN 广播、写入 `lan-mode.bin`、发送规则→进入局域网房间控制页；广播期间每 2 秒检查 BFV 是否仍运行 |
| 局域网房间控制 `lan-room` | `LanRoomPage` / `LanRoomViewModel` | 查房码（复制）、网卡与端点摘要；开始下一回合（重新写 host 会话文件并清空名单缓存）、保存默认、地图轮换/服务器设置/Bot 行为/控制台入口；共用玩家面板；关闭房间停止广播、清除会话并返回大厅 |
| 局域网房间列表 `lan-list` | `LanBrowsePage` / `LanBrowseViewModel` | 网卡选择/刷新、开始/停止发现、手动 IP 或完整查房码定向查询、分页、暂停/停止发现；房间列表含地图模式、状态徽标、人数/未知、首次发现/首次延迟；查看详情/复制查房码 |
| 局域网房间详情 `lan-room-detail` | `LanRoomDetailPage` / `LanRoomDetailViewModel` | LL1 v2 广播字段与房间参数；500ms 定向刷新、5 秒未发现/下线后禁用加入；密码可选提示、加入确认、请求状态、退出；仅支持直连的房间 |
| 地图轮换 `rotation` | `RotationPage` / `RotationViewModel` | 模式/兼容地图下拉、回合数 1–50、添加行、多行文本编辑、180ms 防抖预览、逐行校验/第 N 行报错、确认后发送、清空编辑框 |
| 服务器设置 `server-settings` | `ServerSettingsPage` / `ServerSettingsViewModel` + `ServerRulesPanel` | 仅房主可进的 49 项规则独立页；六分类、布尔复选、百分比滑块 + 数字输入、草稿/未保存提示、保存/载入/恢复默认、关闭前保存/丢弃/取消；运行时已读取计数、差异项与时间；未知字段不臆测 |
| Bot 行为 `bot-behavior` | `BotBehaviorPage` / `BotBehaviorViewModel` | 实例目录选择；20 项参数按四组切换、双方/同盟/轴心三范围；滑块与秒数精确输入；待应用计数；读取当前值、确认并应用（只提交已改项）、恢复默认；自动读取保留草稿；等待插件确认/超时/取消反馈；未应用草稿在关闭前确认 |
| 控制台 `console` | `ConsolePage` / `ConsoleViewModel` | 只读有界日志（显示上限 120,000 字符、隐藏期间积压上限 250,000）、批量刷新、清空显示、Enter 发送 RCON 控制台命令、敏感命令摘要脱敏、发送结果只写日志不弹窗 |

在线/局域网详情与设置共享 `HostSettingsViewModel`+`HostSettingsEditor`、`ServerRulesViewModel`+`ServerRulesPanel`、`PlayerRosterViewModel`+`PlayerRosterPanel`。共享控件只依赖同一 ViewModel 状态与 Core 目录；没有页面互相引用。

## 7. 交互、反馈与无障碍

- 主要动作使用 `AccentButtonStyle`；危险确认（清理后台进程、关闭被跟踪游戏、关闭房间、踢出/卸载等）使用 `ContentDialog.DefaultButton = Close`，Enter/Esc/标题栏关闭默认落在取消；对话框由 `WinUiDialogService` 的单一信号量串行化，同一 `XamlRoot` 下不会并发打开。
- 非阻断状态在页面内以文字/ProgressBar/ProgressRing/状态卡表达；异步命令使用 `AsyncRelayCommand`，运行中自我禁用，异常经命令的错误处理转为日志与提示，不出现未处理 `async void` 崩溃。
- 图标按钮均有文本标签、工具提示或无障碍名称（导航项、命令栏按钮、复制/刷新等均为原生按钮语义）；重要状态同时以文字给出（游戏/控制、连接/断开、Bot 待应用/确认结果、规则差异/未知等），不只依赖颜色。相同内容的进度、说明与错误均本地化。
- 键盘：原生控件提供 Tab 顺序、可见焦点、方向键与 Enter/Space；在线/局域网列表支持 Enter 打开详情；启动方式和操作按钮可用键盘展开菜单；对话框默认安全焦点。筛选 Enter 仅应用筛选草稿；文本输入保留 IME、选择、复制、粘贴与滚动。
- 跟随系统减少动画：`ThemeResource` 与系统动画设置由 WinUI 原生控件处理；应用不自建自绘动画循环、不持续截图或整窗重绘。

## 8. 生命周期、线程与关闭

- UI 对象只在 UI 线程创建/访问。`WinUiDispatcher` 以 `DispatcherQueue` 实现 Application 的 `IUiDispatcher`；RCON 消息、日志、局域网轮询、规则运行时轮询、延迟探测与更新/Bot 进度都经集中调度接口回到 UI。
- 页面 ViewModel 以 `OnActivated`/`OnDeactivated` 启停自身轮询（在线列表 30 秒自动刷新、延迟探测；详情的 30 秒/500ms 刷新；规则与玩家面板的 1 秒/750ms 刷新；Bot 行为 500ms 门禁轮询与自动读取；启动等待进度）；离开页面或锁定权限时取消令牌，旧请求回调以会话版本/令牌忽略，不覆盖新目标。
- `LauncherRuntimeService` 持有启动/注入/EAAC/RCON 的唯一状态机；成功认证才发出 `AccessChanged(true)`，功能菜单解锁并导航主菜单；RCON 断开、被跟踪 BFV 退出、返回启动页或手动断开时立即撤销访问、清空在线/LAN 加入会话、房主会话、名单缓存与运行时快照，并恢复 EAAC、停止 LAN 广播/清理临时会话文件（按各自清理流程）。
- 关闭：`AppWindow.Closing` 先取消本次关闭并进入单次协调，拒绝重入；非更新自关时，如本次启动器跟踪的 BFV 仍在运行，先显示危险确认（默认取消），随后执行所有功能页的 `ConfirmCloseAsync`（未保存规则：保存并退出/丢弃并退出/取消；Bot 行为：仍有未应用修改则确认；取消关闭时页面、草稿、焦点与会话保持原状）。确认关闭游戏时使用不可关闭的进度对话框调用 `BfvGameShutdown` 仅关闭被跟踪 BFV；失败则保留启动器并提示。所有确认通过后保存偏好、清空会话、恢复 EAAC、释放运行时/RCON、取消生命周期并只关闭窗口一次；自动更新关闭时跳过用户确认但仍执行安全清理。
- 单实例由 Core `SingleInstanceGuard`（互斥量 + 当前用户命名管道）负责主机制；第二实例转发全部参数到主实例后退出。初始参数与转发参数在同一 UI 队列中排队，`TongaUri` 链接只经正常门禁/加入流程处理；不注册 `tonga://` 系统协议。
- 更新助手 `--apply-update` 在 `Program.Main` 中、WinUI 初始化与单实例守卫之前分流到无界面的 `LauncherUpdateApplyHost`；不依赖创建 WinUI 窗口。更新计划/包校验、路径保护、替换回滚与重启行为沿用 Core。

## 9. 本地化

- 简体中文为源文案；Core 的 `en-US.json` 基础词典与 `.lan/.online/.tools/.bots/.help/.update` 叠加词典继续使用，并新增 `en-US.ui.json` 覆盖 WinUI 新文案。
- `LocalizationService` 是语言切换的唯一事件源；切换时更新设置并即时触发所有 ViewModel 的 `PropertyChanged`（空属性名刷新全部绑定），页面、选择、筛选、分页、编辑草稿、连接与会话不重建、不丢失。动态文本由 `LauncherLocalization.T/F` 或 ViewModel 属性计算，业务标识（地图路径、模式 id、房间 id、网卡、Bot 范围键）不翻译。
- 新增界面文案必须同时补英文；对话框、命令栏、导航、工具提示、校验、状态与无障碍文本使用同一来源。

## 10. 验证入口

- 离线测试运行器 `tests/TongaPilot.Tests` 引用 Core 与 Application；现有 81 项业务/协议/更新测试保留，并新增 8 项应用层回归（门禁、游客隔离、重复命令、过期回调、导航取消、主题/语言/设置兼容、模式/地图内部值、更新路径保护、LAN 关闭清理），当前共 89 项通过。
- `--ui-smoke-test` 在读取任何配置/执行迁移之前把 `AppPaths` 全部指向临时根目录，启动真实 WinUI 3 `MainWindow`；验证窗口/资源、启动/设置/帮助页面与 XAML 根、语言即时切换（状态保留）、system/light/dark 主题切换（含 Mica/回退日志）、正常关闭与退出码；并以不导航、不解锁的方式构造全部功能页视图以发现 XAML/资源错误。`--ui-smoke-page=start,settings,help` 与 `--ui-smoke-dpi-transition` 保持兼容；未知页返回失败。测试路径不连接游戏/RCON/局域网/更新源，不读取真实用户游戏或数据目录。
- 发布目录、Release/Debug 输出与 CI `scripts/verify.ps1` 都会执行相同的 UI 冒烟与离线测试；真实 BFV/RCON/双机 LAN 端到端验证不在自动测试内。
