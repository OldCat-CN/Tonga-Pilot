# Tonga-Pilot — TONGA 启动器独立重写（路线 B）

这是对 TONGA Battlefield V 启动器的独立 C#/.NET 8 WinForms 重写。它不再依赖原 `TongaLauncher.exe` 运行，继续使用本机 `Tonga.dll`、Battlefield V 以及 TONGA 官方公共目录和本地控制协议。

> 项目已更名为 **Tonga-Pilot**（原名 Tonga-Lan），并已将解决方案、项目、命名空间、可执行文件和启动器数据目录统一为 `TongaPilot` 命名：`TongaPilot.sln`、`TongaPilot.*`、`TongaPilot.Core`/`TongaPilot` 命名空间、`TongaPilotLauncher.exe` 与 `%LOCALAPPDATA%\TongaPilot`。旧数据目录 `%LOCALAPPDATA%\TongaLan` 仅作为一次性迁移来源保留。

> 版本：0.8.1（PR/开发版本，尚未发布为稳定版；最新稳定版：0.8.0）  
> 0.8.1 PR/开发版本说明：新增版本号、PR 与稳定版发布协同规则（见 [架构与协同开发](doc/架构与协同开发.md) 第 9 节）；版本号唯一来源为 App 项目 `<Version>`，启动页、状态栏、`User-Agent` 和启动日志统一由程序集版本派生。本轮 Debug/Release 构建均为 0 警告、0 错误，26 项离线测试在 Debug 与 Release 下通过，Debug、Release、框架依赖版和自包含版的 `--ui-smoke-test`（默认启动页与 `--ui-smoke-tab=1` 设置页）均退出码 0，两个发布目录已重新生成（0.8.1，`dist/` 不入库）；未修改启动、注入、RCON 或游戏行为，未执行真实 BFV/EAAC/RCON 验证。详细记录见 [Route-B 实现说明](doc/development/Route-B-实现说明.md) 8.3。
> 0.8.0 稳定版状态：26 项自动化测试在 Debug 与 Release 下均通过；Debug/Release 构建均为 0 警告、0 错误；Debug、Release、框架依赖版和自包含版的 `--ui-smoke-test`（默认启动页与 `--ui-smoke-tab=1` 设置页）均退出码 0；两个发布目录已重新生成并附带启动器目录优先的 `Tonga.dll`。0.8.0 完成页面/功能模块化：功能页拆为独立 `AppPage` 模块，`MainForm` 只保留外壳/启动/运行时/设置；在线与局域网页面之间没有直接引用，地图/模式建议通过中立事件中心传递；英文词典拆分为基础 + `en-US.lan.json` / `en-US.online.json`；`ServerSettings.txt` 文件读写和地图轮换文本解析下沉 `Core` 并补充离线测试。本轮未重新执行真实 BFV 启动链。启动页标题右侧和底部状态栏的“游戏/控制”右侧已补充启动器版本号显示（`v0.8.0`，取自程序集元数据）。
> 0.8.0 稳定版补充：新增“房间控制台”页面（仅创建房间并开服后可进入；房主可编辑设置、重发 `server`、更新设置、重启回合和禁用准备阶段，右侧显示房间日志）；顶部在房间控制台显示“关闭房间”、在控制台显示“返回房间控制台”，返回启动页会提示结束当前房主控制；地图/模式下拉框在页面激活时清理默认全选；将“票数”改为“兵力值”，兵力值和回合时间改为 0–300% 整十吸附滑块（兵力值 0 显示无限制）；修正 `Tonga.cfg` 中 `preround` 的语义映射（`1` = 禁用准备阶段）。当前“关闭房间”只结束启动器侧房主会话并返回主菜单，不关闭 BFV；这些修复的真实 BFV 游戏内效果未在本轮重新验证。  
> 0.7.1 将启动器重构为 HUD / Sci-Fi FUI：黑底霓虹青蓝、1px 切角卡片与角标、全局背景叠加网格/扫描线/刻度、移除传统标题栏和品牌标题区、启动页改为居中的单张 HUD 启动卡并移除占位遥测图表、主菜单改为命令甲板与右侧工具栏；同时移除“启动游戏”确认弹窗，所有提示/确认/输入弹窗改用 HUD 风格并精简为用户动作导向的短文案。0.7.0 隐藏顶层页签并改用按钮导航、内部标题栏窗口控制和统一圆角按钮，补齐 BFV 官方地图/模式中文名，并修复语言切换卡顿。0.6.1 起启动器不再读写系统的 `tonga://` 关联。  
> 界面语言：支持简体中文（默认）和 English；可在底部状态栏最右侧或“设置与诊断”中切换，立即生效并保存到启动器设置。房间目录状态只显示在“在线房间列表”页工具栏，不再占用全局状态栏。  
> 已验证：0.3.2 框架依赖发布版在本机真实 BFV 上端到端通过（运行于 .NET 10.0.8）：按原版隐藏 `ShellExecuteA` 请求 → Steam/EASteamLauncher 官方链 → 最终 BFV → 等待 `Extension.Twinkle.Codec.dll` → 注入 `Tonga.dll` → 恢复 EAAC → RCON 认证 → 功能页解锁。0.4.0 的主菜单、在线入口、局域网发现/广播和主题改动，0.5.0 的界面统一和启动器数据位置迁移，0.6.0 的静态运行时文件分布调整，0.7.0 的无页签导航、内部标题栏、地图/模式显示名和语言切换性能改动，0.7.1 的 HUD 视觉重构和布局调整，以及 0.8.0 的页面模块化重构均未重新执行真实 BFV 双机或游戏内验证；局域网目录握手仅在协议测试与本机回环 mock 中通过。  
> 仍未在本轮确认：Join 成功入房、Host、updateserver、restartround、consolecmd 等真实游戏内效果；局域网直接加入和真实局域网进图效果。详见 [整体设计与实现](doc/整体设计与实现.md) 和 [UI 设计与实现](doc/UI设计与实现.md)。

## 它会做什么，不会做什么

- 是一个新的启动器外壳：启动页与功能解锁、EAAC 临时重命名、BFV 启动、Tonga.dll 注入、本地 RCON、服务器目录、配置、`tonga://` 房间链接解析、本地 Host/Join 控制、在线房间控制台、基础主机更新与重启、控制台、基础管理员命令、地图轮换与服务器设置文本编辑。
- 0.4.0 起在解锁后进入主菜单，提供“创建在线对战”“创建局域网对战”“加入在线对战”“浏览局域网对战”四个入口；0.7.0 起主菜单还提供“更多工具”入口进入地图轮换、服务器设置、控制台、管理和设置与诊断；房间控制台仅在房主会话存在时提供入口，主窗口不再绘制页签。0.7.1 把四个主入口改为主菜单左侧 2×2 命令甲板，“更多工具”移到右侧 HUD 工具栏。底部状态栏最右侧和设置页都可以切换语言。
- 0.6.0 起静态运行时 `Tonga.dll` 作为伴随文件随启动器发布，默认优先使用启动器目录中的版本；`%APPDATA%\TONGA\Tonga.dll` 仅作为旧安装兼容回退。
- 局域网模式提供同私有 IPv4 子网内的房间广播、LL1 目录发现、房间列表、查房码复制和本地 RCON 加入；它是实验性路径，不是完整离线模式。
- 0.8.0 起功能页按页面模块拆分并注册到页面目录；在线与局域网页面不直接互相引用，多团队可分别在 `Pages/Online/`、`Pages/Lan/`、`Pages/Tools/` 及其英文叠加词典中协作。详见 [架构与协同开发说明](doc/架构与协同开发.md)。
- 不是 TONGA 运行时的替代实现：`Tonga.dll`、BFV 游戏和官方服务仍是必需的，且各自受其原有许可约束。
- EAAC 处理按原版 TONGA 的行为实现：启动游戏时临时把 `EAAntiCheat.GameServiceLauncher.exe` 改名为 `.exe.bak`，注入成功后恢复；返回启动页或退出启动器也会恢复。它不包含通用反作弊绕过、禁用服务或替换任意外部文件的功能，也不保证在所有 EA/Steam 环境下都能绕过 EAAC。
- 界面支持简体中文与 English，默认简体中文；不改变 TONGA 运行时自身的语言配置。
- 不包含自动更新、DLL 下载或插件安装器。

## 启动器流程（与 TONGA 对齐）

原版 TONGA 的界面不是“打开即进入服务器浏览器”：

1. 首页提供 `START TONGA` 和 `HOST SERVER`；点击前者会先设置欢迎页状态并调用 EAAC 临时禁用逻辑，并不会立即启动游戏。
2. 欢迎/启动页提供 `START GAME`、`SERVER BROWSER` 和 `BACK`；`START GAME` 才真正启动 BFV。
3. 点击 `START GAME` 后执行 `ShellExecuteA(0, "open", bfv.exe, "", "", SW_HIDE)`：空参数、空工作目录、隐藏窗口。这个隐藏的 `bfv.exe` 只是触发 Steam/EA 的官方启动链，最终的 BFV 窗口由平台创建（本机观察到 Steam 收到 `steam://run/1238810//`，再由 `EASteamLauncher` 启动游戏）。
4. 原版注入监视逻辑扫描 BFV 进程，等待 `Extension.Twinkle.Codec.dll` 加载后注入 `Tonga.dll`；注入成功后立即恢复 EAAC。
5. 服务器浏览/主机按钮只有在 `DLL Injected`、`Connected` 等条件同时满足时才解锁。

本启动器按你的要求，把启动流程合并成一个“启动游戏”按钮，但保留了同样的解锁门槛：

- 打开时只有“启动”和“设置与诊断”两个页；“启动”页只有“启动游戏”等启动相关控件。
- 点击“启动游戏”后直接进入启动流程，不再弹出启动确认框：临时禁用 EAAC → 用与原版相同的隐藏 `ShellExecuteA` 请求（无参数、空工作目录）→ 等待 Steam/EA 官方链启动最终 BFV → 每 200 ms 扫描**所有** `bfv.exe`，等待 `Extension.Twinkle.Codec.dll` → 注入 `Tonga.dll` → 恢复 EAAC → 连接本地 RCON。EAAC 处理、路径和边界说明仍在“设置与诊断”的“协议与边界说明”弹窗中可查看。
- 等待期间会显示“取消等待”按钮；取消或关闭启动器会恢复 EAAC。启动等待不设置固定总超时，避免错过 Steam/EA 较慢的官方启动链。
- 只有本地 RCON 认证成功后，才会显示“主菜单”和在线/局域网功能页；默认选中“主菜单”，不会直接进入在线房间列表。
- 主菜单的四个按钮分别进入在线房间设置、局域网房间设置、在线房间列表和局域网房间列表；地图轮换、服务器设置、控制台、管理和设置与诊断从主菜单右侧 HUD 工具栏的“更多工具”按钮进入；房间控制台仅在已创建并开服后显示入口。启动页只通过“设置与诊断”按钮进入设置页，不再显示页签。
- 顶部 HUD 指令轨的“返回主菜单”只切换页面；“返回启动页”会断开 RCON、隐藏功能页并恢复 EAAC（若仍处于临时禁用状态），不会关闭 BFV。
- 启动器或 BFV 的连接丢失时，功能页会重新锁定回到启动页。
- 原版首页还有一个独立的 `HOST SERVER` 按钮；本版没有在启动前放主机按钮，主机入口在启动成功并从主菜单进入。

## 界面与背景

- 整个启动器窗口（HUD 指令轨、各页面和底部状态栏）统一使用内嵌的 `src/TongaPilot.App/Assets/launcher-background.png` 作为背景。背景按窗口等比铺满并居中裁剪，再叠加蓝黑暗角、HUD 网格、扫描线、角标、右缘刻度与准星标记；叠加层与背景图一起按窗口尺寸缓存，避免透明控件重绘时重复缩放图片。0.7.1 加深了遮罩并让网格/刻度贯穿整窗，卡片和透明页面之间仍能看到背景图。
- 0.7.1 移除了传统标题栏和品牌标题区：窗口顶部不再有“Tonga-Pilot / Battlefield V 私有服务器启动器”标题块，只保留一条透明 HUD 指令轨（上下文导航按钮和内部最小化/最大化/还原/关闭按钮）。指令轨和空白区域支持拖动、双击最大化，窗口边缘支持缩放，最大化限制在当前屏幕工作区，并保留 PerMonitorV2 DPI 行为。
- 0.7.0 起隐藏页签栏，主窗口由 HUD 指令轨、页面内容和状态栏组成：启动页只通过“设置与诊断”按钮进入设置，解锁后主菜单通过 2×2 命令甲板和右侧“更多工具”进入页面，页面内顶部在房主房间控制台显示“关闭房间”、在控制台显示“返回房间控制台”，其他页面保留“返回主菜单”“返回启动页”；房主返回启动页会先提示结束当前房主控制。当前页面容器只负责门禁和内部切换，不再绘制原生或自绘页签。
- 0.7.1 采用 HUD / Sci-Fi FUI 主题：近黑蓝底、霓虹青 `#00E0F4` 与全息蓝 `#4291FF`、1px 切角卡片/按钮/边框、亮色角标和边缘刻度。普通按钮使用自绘切角 `UiButton`（主/次/危险变体、悬停辉光、按下和键盘焦点态），窗口控制使用 `UiWindowButton`；切角、角标、刻度与分隔线集中在 `HudWidgets.cs`。
- 0.5.0 起用 `UiTheme` 集中定义颜色、字号、按钮尺寸和页标题层级；0.7.1 将标题字体改为具有工业感的 Bahnschrift、技术标记和状态文本使用 Consolas、中文正文保持 Microsoft YaHei UI。输入框、数字框、下拉框的文字固定使用纯白色以保证深色背景上的可读性；复选框、列表、卡片和状态文字继续从统一 token 取色。
- 0.7.1 的启动页为居中的单张 HUD 启动卡，包含启动/设置/取消按钮、启动状态卡和 RCON/LAN/RUNTIME 标记；先前仅作版式占位的柱状/雷达/波形遥测图已移除。`TONGA-PILOT` 标题右侧以较小字号显示启动器版本号（取自程序集元数据，如 `v0.8.0`）。主菜单左侧为四个 2×2 命令甲板，右侧只保留“更多工具”纵向工具栏。实时状态仍以原有文字状态字段为准。
- 底部状态栏左侧显示游戏状态和控制状态，其右侧显示同一启动器版本号（如 `启动器版本: v0.8.0`）；最右侧保留“语言”选择器，并随状态栏始终可见；“设置与诊断”中仍保留同步的语言下拉框。房间目录状态（如“目录: 151 个房间 / 2 页”）仍只显示在“在线房间列表”页工具栏。
- 0.7.0 优化了语言切换：不再为了刷新界面重扫 BFV 进程、重算 Tonga.dll 哈希或重建窗口；批量暂停控件布局，只立即重排当前页，隐藏页在再次显示时补布局，服务器列表优先原地更新行。本机日志中切换耗时约 0.09–0.24 秒（具体取决于当前页和目录数据量）。0.7.1 未改变该流程，新布局只在显示时补做正常重排。
- 主机和局域网房间设置、地图轮换中的地图/模式下拉框显示 BFV 官方中文名称（英文界面显示对应英文名），下方保留“显示名 / 将发送”的内部值提示；切换语言时保留已选中的内部值，发送给 TONGA 的仍是原始地图路径和模式值。
- HUD 中的静态技术标记（如 `STATUS`、`COMMAND // TOOLS`、`RCON // TCP`）作为界面装饰/技术标识保持英文；所有可交互控件、实时状态、错误和提示文案继续通过现有中英文本地化流程显示。
- 0.7.1 统一了行内控件的垂直对齐：`UiTheme.CenterFlowChildren` 为混合行（标签/输入框/按钮）补平衡的上下 margin，`UiTheme.CenterRowControl` 让表格行内的输入框按自身高度居中而不拉伸到按钮高度；普通按钮高度降到 32，保留上下 margin，避免“按钮和行一样高、文字贴着上缘”的错位。语言选择器、设置页路径/RCON 行、服务器工具栏、控制台输入行和局域网查询行均复用这一处理。
- 0.7.1 移除了“启动游戏”确认弹窗，点击后直接进入启动流程；其余确认、提示、错误和输入弹窗统一改由 `UiMessageBox`/`HudDialog` 渲染为与主界面一致的 HUD 深色弹窗（自定义标题区、切角/青色线条、HUD 按钮），不再使用系统白色消息框。弹窗文案只说明用户将要做什么或需要处理什么，异常详情写入 `launcher.log`，不再在界面里堆叠实现细节和路径参数。
- 系统的组合框箭头、数字框微调按钮、文本框原生边框和文本框滚动条仍由 Windows 绘制；ListView 滚动条使用暗色主题，ListView 的网格线改为自绘 1px 青蓝分隔线。启用状态的输入框、下拉框和数字框文字统一为纯白色，避免主题覆盖后出现暗色字。设置页的长篇协议说明仍移入“协议与边界说明”弹窗。
- 背景图作为嵌入资源随程序打包，框架依赖版和自包含单文件版都不需要外部图片文件。
- 启动器使用 HUD 风格 TP + V 图标：`src/TongaPilot.App/Assets/launcher-icon.ico` 通过项目 `ApplicationIcon` 写入可执行文件，并作为内嵌资源供主窗口和 HUD 弹窗设置运行时窗口图标；ICO 包含 16–256 px 多尺寸，同目录保留 `launcher-icon.svg` / `launcher-icon-small.svg` 源文件。

## 已实现功能

| 模块 | 状态 |
| --- | --- |
| 原版 `Tonga.cfg` 读取与保留未知字段 | 已实现 |
| TONGA 公共服务器目录（分页、`hasNext`/`totalPages`、去重、部分失败提示） | 已实现，当前 API 实测可加载 |
| 房间搜索、筛选、双击加入/旁观、复制或打开 `tonga://` 链接 | 已实现 |
| BFV 路径发现（运行进程 / Steam / EA 注册表 / Epic 清单 / 常见目录）与手动选择 | 已实现 |
| `Tonga.dll` 路径发现、显示 SHA-256、路径校验 | 已实现；优先启动器目录随附版本，其次 `%APPDATA%\TONGA` 回退，支持手动覆盖 |
| BFV/Tonga.dll 进程状态三态检测（已加载 / 未加载 / 无法读取）、EAAC 进程检测 | 已实现 |
| 启动页 + 功能页门禁 | 已实现；初始只可访问启动和设置，RCON 认证通过后显示主菜单和功能页；默认主菜单，不显示页签 |
| 主菜单与四个在线/局域网入口 | 已实现；四个主入口只切换页面，不会隐式启动游戏或重复注入；0.7.1 主入口为左侧 2×2 命令甲板，右侧 HUD 工具栏的“更多工具”提供地图轮换、服务器设置、控制台、管理和设置与诊断，房主会话存在时才显示房间控制台 |
| 页面/功能模块解耦 | 已实现（0.8.0）；功能页为独立 `AppPage` 类，`AppPageRegistry` 管理生命周期/语言/设置；在线与局域网页面无直接引用，地图/模式建议经 `MapModeOptions` 中立通道发布；新增测试覆盖 `ServerSettingsStore` 与 `RotationText` |
| HUD / Sci-Fi FUI 主题、切角按钮与卡片、透明 HUD 指令轨、无页签按钮导航、状态栏语言选择、协议说明弹窗 | 已实现；0.7.1 移除传统标题栏/品牌区并改为全局背景 + HUD 网格/角标，移除占位遥测图表；行内标签/输入/按钮统一垂直居中并保留按钮 margin；移除“启动游戏”确认弹窗，其余消息框改为 HUD 弹窗并精简文案；窗口最小化/最大化/还原/关闭、边缘缩放和启动页/设置页按钮导航沿用已通过的 UI 自动化；Debug/Release/发布版 UI 冒烟测试退出码 0 |
| 地图/模式官方显示名 | 已实现；主机设置、局域网设置和地图轮换按 BFV 官方中文/英文名显示，内部发送值保持原样；切语言保留选中值 |
| 局域网广播与 LL1 目录发现 | 已实现；UDP 42618 目录、游戏端口 25200、查房码/手动地址；协议与本机回环测试通过，真实局域网双机未验证 |
| 局域网创建与加入 | 实验性；使用本地 RCON `server` / `client`，需要同私有 IPv4 子网和匹配 BFV/TONGA 版本；未完成真实双机实测 |
| EAAC 临时禁用/恢复（活动 `.exe` ↔ `.exe.bak`） | 已实现；临时文件单元测试通过；本机改名/退出恢复实测通过 |
| 启动 BFV + 注入 | 已实现并完成本机真实 BFV 端到端验证：隐藏 `ShellExecuteA` 请求 → Steam/EA 官方链 → BFV → 等待 Twinkle → 注入 `Tonga.dll` → 恢复 EAAC → 连接 RCON → 功能页解锁 |
| 本地 RCON：认证、greeting、keepalive、控制台命令、Host/Join 命令 | 已实现；本机真实 `Tonga.dll` 环境认证成功并解锁功能页；Host/Join 等游戏状态命令仅完成协议/mock 测试 |
| 本地控制端口发现（`lanip` 端口 + 最近日志 + BFV TCP listener） | 已实现 |
| 主机启动 `server`、运行中更新 `updateserver`、重启回合 `restartround` | 已实现；禁用准备阶段按原版 `preround` 语义（1 表示禁用）读取和发送；真实主机效果待验证 |
| 在线房间控制台 | 已实现；仅创建房间并开服后可进入（可编辑设置并发送 `server` / `updateserver` / `restartround` / 禁用准备阶段命令），右侧显示房间日志；没有房主会话时禁止进入；真实游戏内效果待验证 |
| 兵力值/回合时间滑块 | 已实现；0–300%，整十吸附，兵力值 0 显示“无限制”；写入配置前会规范为整十值；真实主机效果待验证 |
| `tonga://` 链接解析与单实例参数转发 | 已实现；0.6.1 起不再提供处理程序注册，不读写系统关联 |
| 启动器自己的设置、日志、诊断信息复制 | 已实现；`settings.json` 与 `launcher.log` 默认位于启动器目录，目录不可写时回退 `%LOCALAPPDATA%\TongaPilot`；旧 `%LOCALAPPDATA%\TongaLan` 文件首次启动自动导入 |
| 界面语言 | 已实现简体中文（默认）和 English；底部状态栏最右侧与设置页两个下拉框同步，切换后立即生效并保存到 `settings.json`；切换时不再重扫 BFV、重算 DLL 哈希或重建整窗 |
| 管理员类命令 | 部分实现：`switchteam`、`banplayer`、`kickplayer`（需输入玩家名称）；`banlist` 和完整玩家列表 UI 未实现 |
| 地图轮换 | 部分实现：文本编辑器按 `地图路径;模式;回合数` 构造 `maprotation` 的 `m_Value`；未在真实 TONGA 环境验证 |
| 服务器设置 | 部分实现：编辑 `ServerSettings.txt` 并用 `serversettings` 的 `m_Value` 发送；未在真实 TONGA 环境验证 |
| 插件/Mod 部署 | 未实现 |

## 快速开始

环境要求：

- Windows 10/11 x64
- Battlefield V（路径可在设置中选择）
- 随发布包附带的 `Tonga.dll`（默认位于启动器同目录）；若该文件缺失，启动器回退到 `%APPDATA%\TONGA\Tonga.dll`，也支持在设置中手动选择
- 使用目录中的框架依赖版时：**.NET 8 或更高主版本的 .NET Desktop Runtime（x64）**。目标框架仍是 `net8.0-windows`，0.3.2 起会使用本机已安装的最新 .NET Desktop Runtime 主版本；实测 .NET 10.0.8 和 8.0.29 均可运行
- 界面语言默认为简体中文，可在底部状态栏最右侧或“设置与诊断”中切换为 English；该设置只影响启动器界面，不修改 `Tonga.cfg`
- 已有 `%APPDATA%\TONGA\Tonga.cfg` 中的 `rcon_pass`，或让启动器在首次启动时生成
- 能够重命名 BFV 目录中的 `EAAntiCheat.GameServiceLauncher.exe`；若权限不足，需要以管理员身份运行本启动器

构建产物（`dist\` 每次修改源码后重新生成，`dist\` 不入库；稳定版由项目负责人发布）：

- 框架依赖单文件：`dist\Tonga-Pilot\TongaPilotLauncher.exe`（需要 .NET 8+ Desktop Runtime，会使用最新已安装的主版本）
- 自包含单文件：`dist\Tonga-Pilot-selfcontained\TongaPilotLauncher.exe`（内置 .NET 8.0.29，不依赖本机 .NET 运行时）

建议流程：

1. **先完全退出 BFV 和 EAAC 进程**。如果已经有受 EAAC 保护的 BFV 在运行，启动器无法对已经启动的进程补做 EAAC 禁用，会提示先退出游戏。
2. 打开“设置与诊断”，确认 `bfv.exe` 和 `Tonga.dll` 路径。此页在启动前可用，但连接/断开按钮要等功能解锁后才启用。
3. 回到“启动”页，点击“启动游戏”。不再显示启动确认框，启动器会直接准备并启动 BFV；如需查看 EAAC 处理说明，可在“设置与诊断”的“协议与边界说明”中查看。
4. 等待启动器请求 BFV、等待 Steam/EA 完成官方启动、检测到 `Extension.Twinkle.Codec.dll` 后注入 `Tonga.dll`。Steam/EA 启动链可能需要 1–2 分钟；等待期间可点“取消等待”。注入成功后 EAAC 文件恢复原名，随后连接本地 RCON。
5. RCON 认证成功后进入“主菜单”，目录随后自动刷新。选择“创建在线对战”“加入在线对战”“创建局域网对战”或“浏览局域网对战”进入对应页面；创建成功后进入“房间控制台”，加入成功后进入“控制台”；地图轮换、服务器设置、控制台、管理和设置与诊断从主菜单的“更多工具”进入，房间控制台仅在房主会话存在时进入。启动页和主菜单均不显示页签。
6. 局域网模式要求同一私有 IPv4 子网。房主选择网卡和显示名称后创建局域网对战，并分享查房码；加入方在同一子网内浏览或手动查询该地址/查房码。Windows 防火墙首次提示时需允许专用网络。局域网直连仍是实验性路径，未完成真实双机 BFV 验证。
7. 需要退出当前 TONGA 环境时使用顶部“返回启动页”，或关闭启动器。两者都会尝试恢复 EAAC；启动器不会自动关闭 BFV。

## 构建与测试

完整的环境要求、项目配置、测试/发布步骤和常见排错见 [编译与构建](doc/编译与构建.md)。

```powershell
# 构建
dotnet build TongaPilot.sln -c Debug
dotnet build TongaPilot.sln -c Release

# 无网络测试：26 项（含 LAN 房间协议/查房码、本机回环目录握手、启动器数据迁移与 Tonga.dll 解析优先级、preround 语义映射、ServerSettingsStore 与 RotationText）
tests\TongaPilot.Tests\bin\Debug\net8.0-windows\TongaPilot.Tests.exe

# 可选：向一个无害的 cmd.exe 进程注入自测 DLL，验证注入代码本身
# 先用 w64devkit gcc 编译 tests\TongaPilotInjectTest.c 得到 DLL
tests\TongaPilot.Tests\bin\Debug\net8.0-windows\TongaPilot.Tests.exe --inject-selftest C:\path\to\TongaPilotInjectTest.dll

# 只读环境检查：读取进程、端口、日志和配置存在性，不连接 RCON
tests\TongaPilot.Tests\bin\Debug\net8.0-windows\TongaPilot.Tests.exe --live-env

# 显式 RCON 探测：仅在 BFV + Tonga.dll 已运行时使用
# 只发送 authenticate 和客户端保持连接，不发送 client/server/consolecmd
tests\TongaPilot.Tests\bin\Debug\net8.0-windows\TongaPilot.Tests.exe --rcon-probe

# 发布框架依赖单文件
dotnet publish src\TongaPilot.App\TongaPilot.App.csproj -c Release -r win-x64 `
  --self-contained false -p:PublishSingleFile=true -o dist\Tonga-Pilot

# 发布自包含单文件
dotnet publish src\TongaPilot.App\TongaPilot.App.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -o dist\Tonga-Pilot-selfcontained
```

> 修改源码后必须重新编译并生成产物；发布时按上面的命令同时更新 `dist\Tonga-Pilot` 和 `dist\Tonga-Pilot-selfcontained`。
>
> 版本号规则见 [架构与协同开发](doc/架构与协同开发.md) 第 9 节：每个 PR 都必须更新 `TongaPilot.App.csproj` 的 `<Version>`；PR 只在明确要求时创建；`vX.Y.Z` tag 和稳定版只由项目负责人手动发布。

UI 冒烟测试（开发用）：

```powershell
TongaPilotLauncher.exe --ui-smoke-test
```

> 0.3.0 起，启动器初始界面只有“启动 / 设置与诊断”，且初始屏幕不会自动刷新服务器目录；服务器目录会在功能解锁后刷新。0.4.0 的初始界面包含语言下拉框和统一主题；0.5.0 统一了字号与按钮规格；0.7.0 起隐藏页签、改为按钮导航和内部标题栏窗口控制，并把语言选择器固定在状态栏最右侧、目录状态移到在线房间列表页；0.7.1 改为 HUD / Sci-Fi FUI 配色与布局，移除标题栏品牌区和占位遥测图表，并统一行内控件的垂直对齐。`--ui-smoke-test`（设置页冒烟需同时传入 `--ui-smoke-test --ui-smoke-tab=1`）只验证界面能启动、渲染并正常退出，不连接 RCON、不注入。

> 0.3.2 起，框架依赖版设置了 `RollForward=LatestMajor`：最低要求是 .NET 8 Desktop Runtime；如果本机装了更高主版本的 Desktop Runtime（例如 .NET 10），会使用已安装的最新主版本。自包含版内置 .NET 8 运行时，不读取本机安装的 .NET 版本。启动器日志会记录实际运行时（`Runtime: .NET x.y.z`）。

## 配置文件

| 文件 | 说明 |
| --- | --- |
| 启动器目录下的 `Tonga.dll` | 随启动器分发的静态 TONGA 运行时（9,426,944 字节，SHA-256 `B0B155E1554CAB009686973AEA4D479A4BF5E4B1A21AABB69D99AA421F935DC8`）；启动器默认优先使用此文件，不修改其内容。 |
| `%APPDATA%\TONGA\Tonga.dll` | 旧版 TONGA 安装中的运行时副本。仅当启动器目录没有 `Tonga.dll` 且用户未手动指定路径时作为回退；不自动删除或覆盖。 |
| `%APPDATA%\TONGA\Tonga.cfg` | 原 TONGA 配置。启动器读取未知字段并保留；仅在保存主机设置、保存 RCON 密码或首次生成 RCON 密码时写入。 |
| `%APPDATA%\TONGA\logs\*-TONGA.log` | 原运行时日志。用于查找控制端口和缺失时读取生成的 RCON 密码。 |
| `%APPDATA%\TONGA\ServerSettings.txt` | “服务器设置”页可载入、编辑并保存；发送时读取当前编辑框内容。 |
| 启动器目录下的 `settings.json` | 启动器自己的路径、端口、自动刷新、主机地图/模式、UseProxy 默认值、界面语言（`language`）与 Tonga.dll 显式选择标记（`tongaDllPathExplicit`）。 |
| `src/TongaPilot.Core/Localization/en-US*.json` | 内嵌英文词典：`en-US.json` 为共享基础，`en-US.online.json` 与 `en-US.lan.json` 为功能区叠加词典，启动时合并加载。 |
| 启动器目录下的 `launcher.log` | 包含时间戳的启动器诊断日志（不记录密码、原始认证帧或完整 RCON 负载）。 |
| `bfv.exe` 同目录的 `EAAntiCheat.GameServiceLauncher.exe` | 启动游戏时临时重命名为 `.exe.bak`；注入成功、返回启动页或退出时恢复。 |

**启动器数据位置与迁移（0.5.0）**

- 启动器自己拥有的 `settings.json` 和 `launcher.log` 默认放在 `TongaPilotLauncher.exe` 所在目录；如果该目录不可写（例如安装在 `Program Files` 下），自动回退到 `%LOCALAPPDATA%\TongaPilot`。设置页会分别显示 “TONGA 配置 / 启动器设置 / 启动器日志” 的实际路径。
- 新版本首次启动时会从旧数据目录 `%LOCALAPPDATA%\TongaLan` 导入缺失的 `settings.json`、`launcher.log`（及 `launcher.log.old`）到当前启动器数据目录（启动器目录或新的 `%LOCALAPPDATA%\TongaPilot` 回退目录）；已存在的文件不会被覆盖，旧位置文件保留作为备份，之后不再读取。
- `Tonga.cfg`、`logs\*-TONGA.log` 和 `ServerSettings.txt` 属于 TONGA 运行时自身的数据，`Tonga.dll`/TONGA 仍固定从 `%APPDATA%\TONGA` 读取它们。移动这些文件会破坏运行时配置、RCON 密码和日志发现，因此启动器只迁移自己拥有的设置与日志，不移动或改写这些 TONGA 文件。
- `Tonga.dll` 是静态运行时资产（0.6.0 起由启动器目录携带）；`api-identity.pem`、`Tonga.bk` 属于运行时身份/备份状态，不随启动器打包。

**发布文件布局（0.6.0）**

```text
dist\Tonga-Pilot\  （框架依赖版）或 dist\Tonga-Pilot-selfcontained\  （自包含版）
  TongaPilotLauncher.exe   启动器
  Tonga.dll              静态运行时（默认优先；缺失时回退 %APPDATA%\TONGA\Tonga.dll）
  *.pdb                  发布调试符号（可选，运行不需要）
  settings.json          启动器设置（首次保存时生成，位于启动器目录）
  launcher.log           启动器日志（首次写入时生成，位于启动器目录）

%APPDATA%\TONGA\         TONGA 运行时数据（不随启动器迁移）
  Tonga.cfg, ServerSettings.txt, logs\, Profiles\, api-identity.pem, crashdumps\
```

- 启动器数据目录为只读时（例如安装在 `Program Files`），`settings.json` 与 `launcher.log` 回退到 `%LOCALAPPDATA%\TongaPilot`；`Tonga.dll` 仍从程序目录读取。
- 默认 `Tonga.dll` 查找顺序：用户手动指定路径 > 启动器目录 `Tonga.dll` > `%APPDATA%\TONGA\Tonga.dll`。旧版本自动保存的 `%APPDATA%` 路径会在检测到启动器目录版本时迁移；用户手动选择的路径保留优先权（`settings.json` 的 `tongaDllPathExplicit`）。
- 设置页的 `Tonga.dll` 行会显示来源（启动器目录 / TONGA 数据目录 / 自定义路径）和 SHA-256，并提供“使用默认版本”“浏览...”和“打开启动器目录”。

启动器不会自动覆盖 `TongaLauncher.exe` 或 `Tonga.dll`。启动器也不会写入或修改系统的 `tonga://` 关联。

## 目录结构

```text
TongaPilot.sln
src/TongaPilot.Core/     # API、配置、URI、RCON、EAAC 文件处理、注入、进程/端口发现、ServerSettings/Rotation 纯逻辑
src/TongaPilot.App/      # WinForms 外壳、AppPage 页面模块、启动页/功能门禁、单实例、链接与 UI 流程
src/TongaPilot.App/Pages/Online/  # 在线房间设置/房间控制台/列表（不引用 LAN 页面）
src/TongaPilot.App/Pages/Lan/     # 局域网房间设置/列表（不引用在线页面）
src/TongaPilot.App/Pages/Tools/   # 地图轮换、服务器设置、控制台、管理
runtime/                    # 随启动器发布的静态运行时（Tonga.dll）与来源/哈希说明
tests/TongaPilot.Tests/  # 自包含测试运行器与显式在线诊断探针
doc/                        # 当前项目设计与实现文档；历史过程记录在 doc/development/
dist/                       # 已发布程序文件
```

## 重要边界与兼容性

- **EAAC 处理**：与 TONGA 一致，只做本机 `EAAntiCheat.GameServiceLauncher.exe` 的临时重命名；不改写文件内容、不终止 EAAC 服务。重命名可能因文件占用或权限不足失败，此时会提示退出 BFV/EAAC 并以管理员身份运行。启动器不会对已经在受保护状态下启动的 BFV 追加重命名；必须先退出游戏再通过本启动器启动。
- **EAAC 恢复**：Tonga.dll 注入成功后立即将 `.exe.bak` 改回 `.exe`；点击“返回启动页”、手动断开、RCON 连接断开和关闭启动器时也会尝试恢复。若启动器被强制终止或系统断电，可能留下 `.bak`；下次成功注入时或再次退出时仍会尝试恢复。
- **模块状态与启动监视**：`Tonga.dll` 状态分为已加载、未加载、未知。读取模块列表失败时不会假设“未加载”；如果已有 TONGA 本地控制 listener，会跳过注入直接尝试 RCON。启动等待期间每 200 ms 扫描所有 `bfv.exe`（不再只跟踪单个进程），检测到 `Extension.Twinkle.Codec.dll` 后立即注入；没有固定总超时，可“取消等待”或关闭启动器恢复 EAAC。
- **`tonga://` 关联**：0.6.1 起启动器不再提供“注册 tonga:// 处理程序”入口，也不会读写当前用户的 `HKCU\Software\Classes\tonga`。`tonga://` 房间链接仍可通过“打开 TONGA 链接...”或启动参数交给本启动器解析。
- **局域网模式**：0.4.0 按参考工具公开观察到的 LL1 目录消息（UDP 42618）实现 IPv4 同子网广播、发现、查房码和本地 RCON `server`/`client`；游戏端口使用默认 25200。它不支持 IPv6、跨子网、离线 BFV 或私有 TUN/中继；参考工具仍需 TONGA 官方会合，本启动器的直连路径未完成真实双机进图验证。
- **Longa/LongaLocal/Friends 工具**：本启动器不实现 Longa 的私有 TUN/中继或 Friends 房间交换架构，也不复用这些工具的源码或程序文件。LAN 目录协议参考了 LongaLocal 1.2 的公开消息形态；若系统 `tonga://` 关联另行指向本启动器，Friends 等外部工具可以通过链接启动本启动器，本启动器自身不会修改该关联。
- **本地控制协议**：认证字段、密码盐和小写十六进制哈希按当前运行时接口实现并经过协议测试；`m_IsSpectator` 等标志字段是字符串 `"0"`/`"1"`。不同 TONGA 版本可能改变字段。
- **房间链接解析**：通过 `GET /v2/games/bfv/servers/{id}` 解析。离线、未公开或目录不可用时无法解析房间号。
- **主机与扩展命令**：`server`、`updateserver`、`restartround`、`consolecmd`、`switchteam`、`banplayer`、`kickplayer`、`maprotation`、`serversettings` 的结构按当前运行时接口实现并有命令构建测试，但未在真实 TONGA 会话上执行；地图轮换和服务器设置的 `m_Value` 文本格式尤其需要在测试主机确认。局域网创建和加入复用这些本地命令，因此也属于待真实双机验证范围。
- **Tonga.dll 分发**：0.6.0 起启动器目录随附静态 `Tonga.dll`，启动器默认优先使用这份副本并显示其 SHA-256；缺失时回退 `%APPDATA%\TONGA\Tonga.dll`。启动器不会自动更新、下载或修改它；旧版本自动保存的 `%APPDATA%` 路径会在检测到随附副本时迁移，用户手动选择的路径仍优先。
- **许可**：`Tonga.dll`、BFV、TONGA 官方服务及既有联机工具各有自己的许可；本项目不为其授予额外权利。再分发或修改 `Tonga.dll` 前需确认授权。

完整的项目定位、协议、配置和边界见 [整体设计与实现](doc/整体设计与实现.md)；运行时接口与行为约束见 [TONGA 运行时接口与行为约束](doc/TONGA运行时接口与行为约束.md)；页面交互和 UI 约束见 [UI 设计与实现](doc/UI设计与实现.md)；页面/功能模块边界与多人协作约定见 [架构与协同开发](doc/架构与协同开发.md)。文档目录说明见 [doc/README.md](doc/README.md)；历史过程记录、版本实施记录和验证日志已归档到 [development/README.md](doc/development/README.md)。

- MARNE/TONGA 公开文档（已注明其中部分字段是旧接口说明）：[Launcher API](https://marne.io/wiki/launcher-api)
- 官方公共目录接口（本次实测）：`https://api.marne.io/v2/games/bfv/servers`
