# Tonga-Pilot UI 设计与实现

当前版本为 0.21.0（PR/开发版本，尚未发布为稳定版；最新稳定版 0.8.0）。本文描述启动器当前 UI 的结构、页面设计、交互规则和实现约束。整体架构见 [整体设计与实现](整体设计与实现.md)，模块边界和协作约定见 [架构与协同开发](架构与协同开发.md)。

## 1. UI 架构

- `MainForm` 是 WinForms 外壳，负责窗口、HUD 指令轨、底部状态栏、页面容器、语言布局协调、运行时门禁和关闭清理。
- 功能页是独立的 `AppPage` 模块，拥有自己的控件、集合、定时器和状态。
- `AppPageRegistry` 管理页面生命周期、页面激活/停用、门禁通知、语言刷新、设置读写、DPI 和释放。
- 页面共享能力通过 `ILauncherHost` 提供；页面之间只通过 `Host.Navigate(PageIds.Xxx)` 跳转。
- 页面容器 `LauncherTabControl` 只负责页面切换和门禁，不绘制页签。导航入口由启动页、主菜单和顶部 HUD 指令轨提供。

## 2. 主窗口与导航

### 2.1 窗口结构

主窗口为无边框 HUD 框架，默认大小 1280×820，最小 1040×680，支持 PerMonitorV2 DPI。

从上到下：

1. **透明 HUD 指令轨**：包含按状态出现的上下文导航按钮，以及始终显示的内部最小化/最大化（还原）/关闭按钮。指令轨空白区可拖动、双击最大化；窗口边缘支持调整大小。
2. **页面内容区**：启动前提供“启动”“设置与诊断”“帮助”这类外壳工具页；RCON 认证成功后插入功能页并默认进入“主菜单”。
3. **底部状态栏**：显示游戏状态、RCON 状态、启动器版本号、版本号右侧的 GitHub 图标链接（两者之间不加分隔线）、语言选择器，以及语言左侧的“帮助”链接。语言选择器使用 HUD 自绘下拉框，与左侧状态项使用同一等宽字号并垂直对齐。目录状态只显示在在线房间列表页工具栏。

没有全局快捷键、托盘菜单或独立侧边栏；控制台输入框的 Enter，以及对话框的 Enter/Esc，属于标准控件行为。

### 2.2 顶部导航规则

| 控件 | 显示条件 | 行为 |
| --- | --- | --- |
| `返回主菜单` | 功能页已解锁、当前页不是主菜单，且未显示“关闭房间”或“返回房间控制台” | 只切换页面，不改变 RCON、EAAC 或 BFV 状态 |
| `返回启动页` | 设置页或帮助页，或功能页已解锁且未显示“关闭房间”/“返回房间控制台”，且当前页不是局域网房间设置或局域网房间控制 | 已存在房主会话时先确认结束当前房主控制；确认后断开并清理 RCON、尝试恢复 EAAC、隐藏功能页并选中启动页，不关闭 BFV。局域网房间设置和控制页不显示此按钮 |
| `关闭房间` | 在线房间控制台已开服，或存在活动局域网房主会话且当前页为局域网房间设置/控制 | 确认后先向 BFV 发送 `consolecmd` 的 `disconnect` 请求返回大厅，再结束启动器侧房主状态并返回主菜单，不关闭 BFV；局域网模式同时停止广播并清理 `lan-mode.bin`。返回大厅命令的真实游戏内效果尚未验证 |
| `返回房间控制台` | 当前有在线或局域网房主会话且当前页是控制台、地图轮换或服务器设置 | 返回当前房主会话的房间控制页：有局域网房主会话时返回“局域网房间控制”，否则返回在线“房间控制台”；页面入口会再次校验房主会话 |
| 最小化 / 最大化（还原） / 关闭 | 始终 | 操作系统窗口控制；关闭时清理 RCON、停止局域网活动并尝试恢复 EAAC |

HUD 指令轨始终保留；没有上下文按钮时只显示窗口控制和透明背景。`打开 TONGA 链接...` 和 `刷新目录` 只保留在在线房间列表页的页面内工具栏，不再显示在顶部指令轨，也不在主菜单上方显示。

### 2.3 状态栏

| 状态项 | 显示内容 | 说明 |
| --- | --- | --- |
| 游戏 | `游戏: 未运行` / `游戏: 运行中 PID N` / `游戏: 运行中 PID N Tonga.dll` / `游戏: 运行中 PID N 模块不可读` | 运行中为绿色；模块不可读不等于未加载 |
| 控制 | `控制: 未连接` / `控制: 已连接 host:port` / `控制: 连接已断开` | 已认证为绿色；连接对象存在但未认证时为红色 |
| 版本 | `启动器版本: v0.8.0` | 位于“游戏/控制”右侧；版本号取自程序集元数据，与启动页标题右侧的版本一致 |
| GitHub | 仅图标 | 位于版本号右侧，中间不加竖线；悬停显示 GitHub 提示，点击打开项目仓库 |
| 帮助 | `帮助` | 位于语言选择器左侧；点击打开帮助页，启动前后都可用 |
| 语言 | `语言` + `简体中文` / `English` | 固定在右侧，与设置页语言选择器同步；使用 `HudComboBox` 绘制切角边框和青色箭头 |

## 3. 启动页与功能门禁

### 3.1 启动页

启动页是居中的单张 HUD 启动卡，包含：

- 技术标记 `// TONGA-PILOT // LAUNCH TERMINAL` 和 `TONGA-PILOT` 标题，标题右侧以较小字号显示启动器版本号（如 `v0.8.0`）；
- `Battlefield V 私有服务器启动器` 副标题；
- 简短启动指导；
- 主按钮按状态显示 `启动游戏`（取消等待后启动请求仍在时显示 `继续等待`）、`设置与诊断`、`安装或更新人机插件`，等待期间显示 `取消等待`；
- 启动状态卡；
- `RCON // TCP`、`LAN // UDP 42618`、`RUNTIME // TONGA.DLL` 技术标记。
- 启动页不再单独放置帮助按钮或 GitHub 图标；两者固定位于底部状态栏。

启动页不显示页签、长段协议说明、EAAC 说明块或常驻路径信息。EAAC 和协议边界说明在设置页的“协议与边界说明”弹窗中。

### 3.2 运行时判断

点击“启动游戏”或功能页需要运行时连接时，统一调用 `EnsureRuntimeAsync()`：

| 当前状态 | 行为 |
| --- | --- |
| RCON 已认证 | 保持功能页并返回成功 |
| BFV 未运行 | 路径检查 → 必要时生成 RCON 密码 → 临时禁用 EAAC → 隐藏启动 BFV → 按三阶段进度等待并注入 → 恢复 EAAC → 发现端口并认证 |
| BFV 已运行、Tonga.dll 已加载且本地控制 listener 存在 | 尝试跳过注入；准备密码；尝试恢复 EAAC；使用已有端口认证；启动按钮仍为“启动游戏”，状态提示将尝试连接。认证失败时按连接失败处理，不承诺直接复连 |
| BFV 已运行、Tonga.dll 已加载但本地控制 listener 已关闭 | 启动按钮仍为“启动游戏”；状态提示控制连接已关闭，需要完全退出 BFV 后重新启动游戏 |
| BFV 已运行、模块状态不可读，但存在本地控制 listener | 跳过注入，直接连接已有 listener |
| BFV 已运行、Tonga.dll 未加载且 EAAC 活跃 | 提示用户先完全退出 BFV |
| BFV 已运行、Tonga.dll 未加载且没有 EAAC | 准备密码和 DLL 路径，对已有进程尝试注入 |
| 注入成功 | 立即恢复 EAAC，继续发现端口并连接 RCON |
| 认证失败 | 不自动重试，显示失败提示 |
| 找不到控制端口 | 30 秒自动发现超时；可手动填写端口 |
| BFV 在连接前退出 | 提示游戏已退出 |

启动等待没有固定总超时；取消等待会停止本次监视并恢复 EAAC，但不会撤销已经发出的 Steam/EA 启动请求。取消后 3 分钟复用窗口内再次点击会显示“继续等待”，重新临时处理 EAAC 并继续等待原请求，不重复调用隐藏的 `ShellExecuteA`；超出窗口后才重新发起。启动器不会关闭已启动的 BFV。

启动等待状态只使用以下三个阶段，不显示已等待秒数：

1. `等待 Steam/EA 拉起 BFV`
2. `等待 BFV 初始化`
3. `等待控制端口/RCON 认证`

等待期间每 10 秒写一次进度日志；达到 90 秒后给状态标签追加非阻塞提示并改用警告色，但不能自动取消或变成固定总超时。BFV 已运行并加载 `Tonga.dll` 时，启动页仍显示“启动游戏”，状态提示点击后将尝试连接；真实测试确认 TONGA 在最后一个控制连接断开后可能不再接受新的 RCON 连接，因此启动器不提供“连接游戏”按钮，也不承诺关闭启动器后直接附加。控制 listener 不存在时直接提示完全退出 BFV 后重新启动。

### 3.3 页面门禁

| 界面状态 | 可访问页面 | 默认页面 | 进入条件 |
| --- | --- | --- | --- |
| 启动前 / 已锁定 | 启动、设置与诊断、帮助 | 启动 | 启动器打开、启动失败、返回启动页、手动断开 RCON、RCON 断线 |
| 功能页已解锁 | 主菜单、在线房间设置、房间控制台、在线房间列表、局域网房间设置、局域网房间控制、局域网房间列表、地图轮换、服务器设置、控制台、管理、设置与诊断、帮助 | 主菜单 | 本地 RCON 认证成功 |

功能页对象在启动时创建，但在解锁前不加入页面容器。解锁时插入功能页、选中主菜单并自动刷新在线目录；锁定时移除功能页、停止 LAN 活动并选中启动页。在线房间控制台在解锁后还有额外的在线房主会话校验，局域网房间控制另有局域网房主会话校验；未创建并广播房间时不可进入。独立服务器设置页还要求存在在线或局域网房主会话，无房主会话时导航被拒绝并提示。

## 4. 设置与诊断页

设置页在启动前和功能页解锁后都可访问，分为“环境与连接”“操作”“协议边界与说明”。

### 4.1 环境与连接

| 控件 | 行为 |
| --- | --- |
| `bfv.exe 路径` + `自动查找` + `浏览...` | 自动发现或手动选择游戏可执行文件 |
| `Tonga.dll 路径` + `使用默认版本` + `浏览...` | 按优先级解析 DLL；显示来源和 SHA-256；手动选择记录为显式选择 |
| `来源 / SHA-256` | 显示启动器目录 / TONGA 数据目录 / 自定义路径，以及哈希、缺失或读取错误 |
| `控制主机 / 端口` | 主机通常为 `127.0.0.1`；端口 0–65535，0 表示自动 |
| `RCON 认证超时（秒）` | 1–60，默认 10；连接时等待认证首个响应，超时按连接失败处理且不自动重试 |
| `RCON 密码` + `显示密码` | 默认掩码；显示只影响当前 UI |
| TONGA 配置 / 启动器设置 / 启动器日志 / 房间默认值 / 服务器规则路径 | 只读显示实际路径 |
| `语言` | 与底部状态栏语言选择器同步，立即切换并保存到启动器设置 |

路径、控制端点、认证超时、自动刷新和语言写入 `%LOCALAPPDATA%\TongaPilot\settings.json`；房间默认值写入 `profiles\room.json`，服务器规则写入 `profiles\server-settings.json`。启动器不自动把主机设置写回 `Tonga.cfg`；RCON 密码仍通过独立按钮更新运行时凭据。旧 `Tonga.cfg` 主机字段可通过“导入 Tonga.cfg 主机默认值”显式导入，不导入加入密码或 RCON 密码。

### 4.2 操作

| 按钮 | 可用条件 | 行为 |
| --- | --- | --- |
| `保存 RCON 密码` | 始终 | 空值时询问是否生成 16 位随机密码；与当前值不同时提示重启 BFV/TONGA 后生效并只更新 `Tonga.cfg` 的 RCON 凭据键 |
| `导入 Tonga.cfg 主机默认值` | 始终 | 确认后读取 Tonga.cfg 的房间名称、人数、刷新率、兵力值、回合时间、准备阶段等非秘密字段并写入启动器配置；不修改 Tonga.cfg，不导入密码 |
| `连接 / 重新连接` | 功能页解锁后 | 调用运行时流程；已认证时保持功能页 |
| `断开 RCON` | 功能页解锁后 | 断开控制连接、恢复 EAAC、隐藏功能页并返回启动页 |
| `保存启动器设置` | 始终 | 写入路径、控制端点、认证超时、自动刷新、主机默认值和语言；不弹成功提示 |
| `重新加载 Tonga.cfg` | 始终 | 重新读取原配置并刷新密码框；不再用 Tonga.cfg 覆盖主机默认值 |
| `复制诊断信息` | 始终 | 生成版本、环境、路径、游戏/模块/EAAC、端点、目录数量和链接状态；不包含 RCON 密码值 |
| `打开 TONGA 数据目录` | 始终 | 用系统文件管理器打开目录；不存在时提示 |
| `打开启动器日志` | 始终 | 打开日志；不存在但目录存在时打开目录 |
| `协议与边界说明...` | 始终 | 显示 EAAC、解锁条件、房间目录、LAN 边界和 BFV 退出语义等说明 |

## 5. 功能页

### 5.1 主菜单

- 左侧 2×2 命令甲板：`创建在线对战`、`创建局域网对战`、`加入在线对战`、`浏览局域网对战`。
- 右侧 HUD 工具栏“更多工具”当前提供 `Bot 行为`、`控制台`、`设置与诊断`。0.18.1 起不再显示 `房间控制台`、`地图轮换`、`服务器设置`、`管理`；房间控制台由在线房间流程进入，地图轮换和服务器设置仍可从在线/局域网房间控制页进入。帮助入口固定在底部状态栏，不在主菜单工具栏中。
- 工具按钮高度为 40 逻辑像素，宽度在右侧卡片内按可用宽度缩放（250–320 逻辑像素），使用 `UiTheme` 的按钮规格 token。
- 主入口只切换页面，不隐式启动游戏、连接 RCON 或重复注入。
- 0.13.1 起右侧工具栏按钮的宽度范围与高度随当前 DPI 缩放；DPI 变化后立即重新计算，避免 150% 等缩放下按钮过小或文字拥挤。

### 5.2 在线房间列表

- 工具栏：`刷新目录`、筛选框、`自动刷新（30 秒）`、房间数量、目录状态。
- 列表列：房间（地图缩略图、名称、地区/房间号）、地图 / 模式（模式与刷新率 30/60/144 Hz）、状态（可加入/已满、密码、Mod、需相同Mod、代理等徽标）、玩家（人数及 Bot/旁观）、延迟（可见行主机的近似 ICMP 延迟，无响应显示 `—`）、NAT（目录 `natType` 驱动的信号格）。表头不可排序，保留 API 返回顺序。
- 地图缩略图使用 `Assets/maps` 中内嵌的 BFV 地图图，`MapCatalog.ThumbnailKey` 统一处理 weekly、美军变体和历史内部名；未知/自定义地图显示字母占位牌。地图图、名称和模式仍由 `MapCatalog` 的当前语言解析。
- 筛选按空格分词，所有词都必须命中房间 ID、名称、地图内部值/显示名、模式、地区、国家或主机，不区分大小写。筛选框输入在停止输入约 200 ms 后应用，避免逐键重建列表。
- 支持双击加入、按钮加入、旁观、复制 `tonga://` 链接、打开链接输入框；密码房间先输入密码，再加入确认。
- 目录分页、去重和部分失败由 `TongaApiClient` 处理；手动刷新部分失败时提示，自动刷新只更新状态和日志。
- 新目录的地图和模式通过 `MapModeOptions` 发布，不直接访问主机页控件。
- 目录刷新和自动刷新优先原地更新行：显示顺序和房间 ID 不变时只改写变化的单元格；集合或顺序变化时重建列表，并在非筛选场景尽量保留顶部可见房间，避免 30 秒刷新把列表跳回顶部。
- 列表使用 `HudRichListView`（继承 `HudListView`）和 `ServerListPainter` 自绘富行：行高 64 逻辑像素并随 DPI 缩放，行首 16:9 地图牌，主/次两行文字，状态徽标、玩家计数、延迟文字和 NAT 信号格；缓存 GDI 画刷/画笔、按 DPI 缓存地图牌，只在可见行绘制。自定义绘制覆盖 `OnDrawItem`/`OnDrawSubItem`，避免与 `UiTheme` 通用 OwnerDraw 重复绘制；保留原生 ListView 的选择、键盘、双击、滚动和表头。
- 在线延迟仅异步探测当前可见行，1 秒超时、同一主机 30 秒内复用结果；无结果或无响应显示 `—`，不附加“可能被防火墙/代理屏蔽”的界面提示。NAT 列映射：`0/1` 绿色三格、`2` 橙色两格、`3` 红色一格，其他值显示 `—`；不发起本地 NAT 检测。
- 列表列宽按当前客户区重新计算，房间列占用剩余宽度；宽度不足时保持最小房间列宽而不是压缩数字列。
- 列表语言切换优先原位更新行（重建 `ServerRowPresentation` 并刷新子项文本）；非空筛选时也优先复用同序行，仅筛选结果结构变化时重建；隐藏时延迟到再次显示再刷新。

### 5.3 在线房间设置

- 0.17.0 起页面采用左右布局；0.17.1 起调整为左侧约 54%、右侧约 46%：左侧为房间参数、保存选项和主机操作，右侧直接嵌入可复用的 `ServerSettingsPanel`，在线房间设置页不需要跳转即可调整服务器规则。页面窄于最小宽度时由左侧卡片和规则面板各自滚动；右侧规则面板的分类按钮在窄宽度下使用更紧凑的按钮宽度。
- 参数：服务器名称、加入密码、地图、模式、最大玩家数、兵力值、回合时间、刷新率、禁用准备阶段、主持者观战、UseProxy、创建前保存为房间默认设置。`Tonga.cfg` 的 `preround` 语义仅保留在兼容解析中；启动器实际主机默认值来自 `profiles/room.json`，兵力值/回合时间/禁用准备阶段来自 `profiles/server-settings.json`。缺少房间名称时，启动器生成 `TongaPilot` + 四位随机数字并写回房间 profile；`禁用准备阶段` 默认启用。
- 兵力值与回合时间按原版 TONGA 的 0–300% 范围显示为滑块，拖动/键盘/滚轮按 10% 吸附；兵力值 0 显示“无限制”。滑块带最大范围标签。刷新率标签使用该中文名称。
- 地图/模式改为纯下拉选择（`DropDownList`），显示 BFV 官方中文/英文名，并提示将发送的内部值；不再支持文本输入、自动补全或自定义文本。目录建议经 `MapModeOptions` 追加，内部值始终来自选中项，不从已本地化的显示文本反查。语言切换后按选中项内部值重新选择并重绘显示名；同一处理用于在线房间、局域网房间、房间控制台和地图轮换页。
- 操作：`创建在线对战`、`更新运行中设置`、`重启当前回合`、`保存为房间默认设置`。兵力值、回合时间和禁用准备阶段在主机页修改并保存/应用后同步到规则 profile，不再写入 `Tonga.cfg`。
- 创建/更新前确认；需要时进入运行时流程；创建、更新或重启成功后进入“房间控制台”（若尚无常驻主机会话，重启后退回控制台页）。
- `updateserver` 只发送名称、最大玩家数、兵力值、回合时间、禁用准备阶段和密码；不发送地图、模式、刷新率、旁观或 UseProxy。

### 5.3.1 房间控制台

- 仅房主开服后可进入，复用 `HostSettingsEditor`；加入/旁观成功后进入“控制台”，不写入房主会话，也不能进入房间控制台。
- 主机操作：`开始地图`（重发完整 `server` 命令）、`更新运行中设置`、`重启当前回合`、`立即禁用准备阶段`（`consolecmd` `Game.DisablePreRound 1`）、`保存为房间默认设置`，以及跳转到地图轮换、服务器设置和完整控制台。
- 右侧上方与局域网房间控制页共用 `RoomPlayerControl`，按运行时推送把玩家分成两个队伍左右并列，每个队伍显示“玩家 / 击杀 / 阵亡 / 延迟”，并在队伍标题处显示当前地图/模式对应的队伍标记和名称（如美军/日军、英军/德军或同盟国/轴心国）；支持选中任一队伍的玩家后换边/踢出。房间操作区在这两个按钮右侧显示“移除 Bot”和“新增 Bot”，调用同一已认证房主实例中的集成插件桥接。下方保留固定日志区，显示启动器日志和 RCON 摘要。两页共用同一玩家解析与服务逻辑，区别只在房间由 Tonga 在线主机还是局域网主机建立。0.13.1 起两个队伍列表的“玩家”列占满剩余宽度，三个数字列按 DPI 缩放，避免最小窗口或高 DPI 下出现横向滚动条和列裁切；列表尺寸、滚动条或 DPI 变化时原地重算列宽。
- 右侧“玩家”面板通过 `RconRoomRoster` 读取最新 `clientstate` 的 `m_Level` / `m_Mode` 来确定队伍名称；地图/模式映射未知时使用中性的“同盟国/轴心国”标记，不猜测具体阵营。尚未收到任何玩家推送时显示等待状态；未收到队伍信息的玩家不会出现在两支队伍列表中，面板会提示其数量。`switchteam` 组队信息到达后玩家才归入对应队伍。
- 页面通过中立的 `HostRoomSession` 读取房主设置快照；加入流程不保存加入密码。房间控制台在启动时构造、解锁时插入页面容器，门禁关闭时清空会话。
- 房间控制台入口仅由在线房间流程提供；`AppPage.CanEnter` 在导航前再次校验房主会话。房间控制台顶部显示“关闭房间”；控制台、地图轮换和服务器设置页顶部显示“返回房间控制台”。“关闭房间”会在清理会话前发送 BFV 控制台命令 `disconnect`，若运行时返回 `error` 再重试 `disconnect 1`，然后回到主菜单，不关闭 BFV。返回大厅的真实游戏内效果仍待验证。
- “开始地图”和“立即禁用准备阶段”的命令结构来自原版静态分析；真实游戏内效果仍待验证。
- 开始地图后清空玩家缓存，等待运行时重新推送；创建在线或局域网房间、开始地图、结束房主会话和 RCON 重连时都会清空旧名单，避免跨会话显示残留玩家。

### 5.4 局域网房间设置

- 与在线房间设置共用 `HostSettingsEditor` 控件组，但页面状态独立；UseProxy 选项在此页隐藏，房间默认值来自启动器房间 profile，规则值来自启动器规则 profile。0.17.1 起页面同样采用左侧约 54%、右侧约 46% 的左右布局。
- 额外字段仅有 `局域网网卡`；不再有独立“局域网显示名称”。唯一服务器名称既作为 TONGA 服务器名，也作为 LL1 局域网目录标签，创建前要求 1–32 个字符且不含控制字符或首尾空格。
- 操作：`创建局域网对战`、`停止局域网广播`、`复制查房码`、`返回主菜单`。
- 创建前校验参数、网卡、UseProxy 和运行时 LAN 标记；确认后写入 `lan-mode.bin`（host），启动本地目录广播并发送 RCON `server`。成功后写入中立 `LanRoomSession` 快照并自动进入“局域网房间控制”页；顶部切换为“关闭房间”，不显示“返回启动页”。
- 未创建房间时页面底部“返回主菜单”只切换页面；创建成功后活动房间由控制页管理。`返回启动页`、断开 RCON、RCON 断线、BFV 退出、关闭启动器或门禁锁定会停止广播并清理 LAN 会话文件。
- 查房码复制 `LL1/<房主 IP>/<登记 ID>`，不复制密码。

### 5.4.1 局域网房间控制

- 仅存在活动 `LanRoomSession` 时可进入，是局域网房主的专属控制页；加入方不会进入此页面。
- 左侧显示查房码、网卡与本地端点，并可复制查房码；同时复用在线页的 `HostSettingsEditor` 编辑运行中设置，并提供与在线页基础功能一致的服务器控制按钮。
- 左侧按钮包括“开始地图”（用当前设置重发完整 `server` 命令，并在发送前按房间 ID/游戏端口刷新 `lan-mode.bin` 的过期会话）、“更新运行中设置”（`updateserver`，只发送名称、人数、兵力值、回合时间和准备阶段）、“重启当前回合”（`restartround`）、“立即禁用准备阶段”（`consolecmd` `Game.DisablePreRound 1`）、“保存为房间默认设置”、“地图轮换”和“服务器设置”。这些命令均通过本机 RCON 发送，不依赖 TONGA 在线公共服务器；真实游戏内效果仍待验证。
- “开始地图”“更新运行中设置”“重启当前回合”和“立即禁用准备阶段”前保留确认；地图/模式需用“开始地图”生效。`地图轮换` 和 `服务器设置` 页顶部提供“返回房间控制台”，返回时优先回到局域网房间控制页。
- 右侧使用顶部玩家面板和在线房间控制页共用的 `RoomPlayerControl`：按两个队伍左右并列显示“玩家 / 击杀 / 阵亡 / 延迟”，并显示当前地图/模式对应的队伍标记与名称。数据来自本地控制连接收到的运行时推送：`playerstats`（名称和玩家计数）、`switchteam`（名称和队伍 ID）与 `removeplayer`（名称）；当前没有同步查询完整名单的命令，尚未收到推送时显示等待状态。`clientstate` 的 `m_Level` / `m_Mode` 仅用于确定队伍名称，地图/模式未知时退化为“同盟国/轴心国”。
- 共用面板支持选择玩家后执行“换边”和“踢出玩家”。每次操作先确认，再通过现有 `switchteam` / `kickplayer` 命令发送；踢出原因可留空。推送决定列表何时刷新，启动器不伪造未验证的玩家或队伍变化。
- 顶部“关闭房间”确认后先向 BFV 发送 `consolecmd` 的 `disconnect`，若运行时返回 `error` 再重试 `disconnect 1`；随后停止局域网广播、清理 `lan-mode.bin` 并结束启动器侧房主会话，返回主菜单；BFV 和当前游戏进程不会被关闭。返回大厅命令的真实游戏内效果尚未验证。
- 局域网房间会话在内存中保存 `HostSettings` 快照、房间 ID/端口、查房码、网卡和关闭回调，供控制页重新启动地图与刷新 LAN 会话文件；密码仍只存在于内存，不写入设置或日志。

### 5.5 局域网房间列表

- 网卡选择、`刷新网卡`、`开始发现` / `停止发现`、手动查询输入框和 `查询`。
- 房间列表显示房间（地图缩略图、名称、主机/端口与最后发现秒数）、地图 / 模式（含刷新率）、状态（可直连/不可直连、可加入/已满、密码、可旁观）、玩家（房主端观察到的玩家数/上限；未知时显示 `—/上限` 与“人数未知”）和延迟（房主 LL1 Query→Offer 响应时间，无结果显示 `—`）。查房码通过选中房间后的“复制查房码”按钮复制。
- 地图、模式、玩家数和 Tickrate 为新版 LL1 Offer 中由房主启动器广播的元数据；地图缩略图复用在线列表的地图牌，玩家数是房主从 RCON 玩家推送中观察到的值，不等同于权威实时人数。LL1 Offer 没有 NAT 字段，本页不显示 NAT 列；延迟来自既有查房握手，不增加额外探测包。
- 列表只在房间集合或顺序变化时重建行；地图/模式/人数、最后发现秒数等显示字段在原地更新，不因周期性握手整表重建。行高、列宽和地图牌按当前 DPI / 可用宽度适配。
- 手动查询输入框等空输入框使用 `UiTextBox` 的原生 cue banner（`EM_SETCUEBANNER`）显示提示文案，不使用 WinForms `TextBox.PlaceholderText`。后者在 .NET 的 `WM_PAINT` 处理里会反复使自身失效，即使没有房间、发现已停止，也会让整页透明卡片持续重绘并产生明显闪烁。
- 进入页面时自动发现，离开页面或门禁锁定时停止发现并清空当前结果。
- 手动查询支持主机 IPv4 或完整查房码，并校验是否在所选网卡子网内。
- 加入前校验运行时 LAN 标记并输入密码；密码确认后不再弹出额外的版本/登录确认框，直接启动或连接运行时、写入 `lan-mode.bin`（client，目标为 `主机IP:端口`）并发送 RCON `client`。运行时补丁跳过 Rendezvous，直接连接私有端点。

### 5.6 地图轮换

- 页面采用左右布局：左侧地图/模式纯下拉框（显示官方名称并保存内部值）、回合数、添加一行、多行编辑框和发送/清空按钮；右侧为内嵌缩略图的“轮转可视化”预览。
- 地图/模式为固定下拉列表，不再支持文本输入；目录建议经 `MapModeOptions` 加入。初始值来自当前房主会话，其次启动器房间 profile。
- 回合数 1–50；`添加一行` 追加 `地图;模式;回合数`；多行编辑框支持直接编辑。
- 预览使用与服务器列表相同的 `MapThumbnailCache` 内嵌 BFV 缩略图绘制“下一张地图”卡片（大缩略图、地图名、模式、回合数和内部路径）以及“轮转队列”卡片（序号、缩略图、地图名、模式、回合数）；缺失地图使用占位牌。预览在文本变化约 180 ms 后刷新。
- `发送轮换` 使用 `RotationText` 校验，忽略空行，要求每行恰好三个字段、地图/模式非空、回合数为正整数；格式无效时预览显示具体行号的占位提示。
- 失败提示具体行号；发送前确认条目数；发送 `maprotation`，成功/失败更新状态。
- 不实现运行时轮换自动回填、单行删除/拖动排序或结构化轮换管理器。

### 5.7 服务器设置

- 0.18.0 起分类按《战地 5》官方社区游戏顺序为兵种、配备、其他、规则、载具、武器 6 类，展示 47 个官方项；当前随附 `Tonga.dll` 已对接 26 项，21 项官方未实现项保留灰色不可点击占位。0.18.2 起面板不再显示 Tonga 扩展区，5 个扩展/主机字段仍保留在规则 profile 中用于兼容，其中 `Game.DisablePreRound` 由房间设置左侧的主机复选框维护。已移除机械巨兽、精英兵种、制式步枪、单动式步枪、无上限弹匣、永久迷雾、地图投票、延迟锁定、观战延迟和队伍平衡等战地一遗留项。独立页面使用左侧分类栏；嵌入房间设置页的紧凑面板使用横向分类按钮，内容区复选框仍为两列。
- 0.17.0 起服务器设置页面不再有“原始文本”分类，也不提供原始文本编辑、解析到表单或旧 `ServerSettings.txt` 导入按钮；原始文本/文件兼容 API 只保留在 Core。`ServerSettingsPanel` 同时用于独立页面、在线房间设置右侧和局域网房间设置右侧，三个入口共享启动器规则 profile 和未保存保护。
- 独立服务器设置页仅房主可进入：需要存在在线或局域网房主会话；没有房主会话时 `CanEnter` 拒绝导航并提示。0.18.1 起主菜单不再提供本页入口，独立页只由在线/局域网房间控制页的“服务器设置”按钮打开。在线和局域网房间设置页右侧的嵌入式面板仍可在创建房间前调整本地规则。
- 数据源：面板构造/重新载入时读取启动器规则 profile（`%LOCALAPPDATA%\TongaPilot\profiles\server-settings.json`）；`%APPDATA%\TONGA\ServerSettings.txt` 不再由界面读取或作为保存位置。灰显的官方未实现项没有 raw key，不写入 profile、文本或运行时差异统计；“映射待验证”项仍可编辑并在悬停提示中说明。
- 官方布尔项使用复选框；规则使用 0–300% 滑块和数值框：拖动/键盘/滚轮按 10% 吸附，数值框保留 1% 精确输入（兵力值 0 显示“无限制”，回合时间为整数百分比，其余规则在文件中写倍率）。布尔值的原始键极性差异（如 HUD/NoHud）在目录层处理；实验性和未验证极性在悬停提示中说明。`Game.DisablePreRound` 默认启用。分类标题只显示分类名，不再附带“官方 x/y 已对接”等计数。
- 顶部操作：`保存规则`（写启动器 profile，不要求 RCON）、`应用到主机`（仅检测到在线或局域网房主会话且 RCON 已认证时可用；先保存再发送 `serversettings`）、`重新载入`、`恢复默认`。`应用到主机` 确认后发送，状态明确区分“已发送”与“游戏内已生效”；没有活动主机时按钮禁用。紧凑面板隐藏无主机提示文字，独立设置页保留提示；只有存在未保存修改时才显示“有未保存的修改”。
- 未保存保护：有修改时重新载入、其他页面更新规则 profile 后返回页面时需要确认；关闭启动器时 `AppPage.ConfirmClose` 提供“保存并退出/不保存退出/取消”；不把未保存修改自动写回文件。`恢复默认` 只重置规则 profile 中的 31 项设置并保留未知/自定义行。
- 运行时回读：`settings`/`mainsettings`（含认证 greeting）由 `RuntimeSettingsSnapshot` 捕获；页头只按官方已对接项显示可用项数、与本地已保存值不同的数量及最多 4 个差异标签。尚未收到消息时显示“尚未读取”，不伪造当前值。已移除的战地一字段仍作为未知字段保留；隐藏的 Tonga 扩展字段仍可被快照识别，但不再出现在表单，也不计入页头差异统计。
- 兵力和回合值与主机页共用规则 profile；主机页/房间控制页在实际应用 `server` 或 `updateserver` 后会同步刷新宿主表单对应的规则值，并在保存时写入两个 profile。房间设置的“主持者观战”等价于 `m_IsSpectator`，表示主持者以旁观者身份加入，不是“允许观战”开关。
- 语言切换只更新标签、分类按钮、工具提示和状态，不重建控件、不丢失当前分类或草稿；所有官方项、分类和悬停文案都有英文条目，新增 tools 叠加英文词典 `en-US.tools.json`。

### 5.8 控制台

- 显示启动器日志和 RCON 摘要，不显示完整认证负载或密码。
- 输出只读；超过约 250,000 字符时截取后 120,000 字符；清空只清 UI。页面不可见时只保留有界的待显示日志缓冲，可见时合并为一次 UI 追加；重复的运行时状态推送不逐条显示。
- 命令输入框支持 Enter 发送；发送前确保运行时，成功清空输入。
- 命令包含 `password` 或 `rcon` 时日志隐藏命令值；超长命令截断到 180 字符。
- 发送失败写日志，不弹窗；运行时的完整回复只进入日志摘要。

### 5.9 管理

- 0.18.1 起主菜单不再提供本页入口；页面实现保留，房间内玩家换边/踢出仍由在线/局域网房间控制页的玩家面板提供。
- 玩家名称（必填）、踢出原因（可选）。
- `切换队伍`、`踢出玩家`、`封禁玩家` 均先校验玩家名并确认，再确保运行时并发送对应命令。
- 状态标签显示带时间的成功/失败；失败弹窗并写日志。
- 不抓取在线玩家列表，不提供 `banlist` 或解除封禁。

### 5.10 帮助

- 从底部状态栏“帮助”链接进入（位于语言左侧）；帮助属于外壳工具页，不要求 RCON 认证，也不随功能门禁移除。
- 页面左侧提供“在线联机”“局域网联机”“游戏房间设置”“人机控制”四个模块按钮，按钮等宽、文字左对齐，点击切换右侧内容页；当前模块按钮使用主按钮样式高亮。右侧内容页独立滚动。
- 每个模块按页面按钮和功能分组说明操作；“人机控制”列出 20 项行为参数及每项说明，并覆盖调整范围、读取局内当前值、确认并应用、恢复默认、新增/移除 Bot、安装或更新插件和游戏内命令。
- 帮助内容只描述界面行为和操作顺序，不写协议、文件布局或实现方式；语言切换后静态标题和正文通过英文帮助词典刷新。切换模块或语言后会重新布局当前内容，卡片为多行英文说明保留底部间距，避免末行压到卡片边框。
- 启动页和主菜单不再重复提供帮助入口；GitHub 图标链接固定在状态栏版本号右侧。

## 6. 对话框与通知

- 房间的“新增 Bot”和“移除 Bot”使用同一数量与阵营对话框，默认 1 个、均衡分配，另外两项为同盟国和轴心国。数量限制为 1–32。确认后展示插件回报的排队或实际移除数量，移除结果分别列出两队数量。
- 所有用户可见的提示、确认和输入框使用 `UiMessageBox` + `HudDialog` 或 `UiPrompt`，不直接调用原生 `MessageBox.Show`。
- 启动确认框已移除；启动游戏直接进入运行时流程。
- 其他会切换游戏会话、覆盖文件或立即影响服务器的操作保留确认。
- 弹窗文案保持动作导向的短句，异常和路径细节写入日志。
- `tonga://` 链接流程：公共详情解析 → 失败/房间不存在提示 → 密码输入（可选）→ 加入确认 → 确保运行时 → 发送 `client`。
- 启动参数或第二实例转发链接时，已有窗口恢复并显示；启动器不注册系统 `tonga://` 关联。
- 开发验证参数：`--ui-smoke-test` 会创建窗口、约 3.5 秒后关闭且不连接 RCON；设置页冒烟传入 `--ui-smoke-test --ui-smoke-tab=1`，帮助页冒烟传入 `--ui-smoke-test --ui-smoke-tab=2`。

## 7. 主题与布局

- HUD / Sci-Fi FUI 主题：近黑蓝底、霓虹青蓝、1px 切角卡片/按钮、角标和边缘刻度。
- 颜色、字号、按钮规格、输入高度集中在 `UiTheme`；普通按钮为自绘 `UiButton`，窗口控制为 `UiWindowButton`。
- 字体：正文字体 Microsoft YaHei UI，技术标记/等宽字体 Consolas，标题 Bahnschrift。
- 全局背景图由 `LauncherBackdrop` 绘制并缓存；页面透明，HUD 叠加网格/扫描线/角标/刻度。背景缓存于 `OnLoad` 后按最终 DPI 客户区尺寸预热；绘制时只从缓存复制 `Graphics` 当前可见脏区。0.13.1 起，实时拉伸期间先按新客户区比例从旧缓存生成一次低开销预览并复用，停止拖动后由 `MainForm.Chrome.cs` 在后台按最终尺寸重建并替换缓存，避免每个 `WM_SIZE` 都在 UI 线程同步执行高开销的整窗渲染；最终背景生成改用默认合成质量（不再使用会令整窗渐变耗时数百毫秒的 `HighQuality` 合成），预览缓冲区可跨尺寸复用。
- 0.13.1 起主窗口不启用 `WS_EX_COMPOSITED`。整窗离屏合成会在拉伸时重绘所有子窗口，实测帧耗时显著高于逐控件双缓冲；改为通过 `UiTheme.EnableDoubleBuffering` 为页面、透明布局容器、标签、按钮和自绘控件启用 WinForms 双缓冲（原生输入框、下拉框和列表保留自身绘制路径），并在 `OnResize` 只安排背景缓存刷新。页面切换仍显式使新页面整棵子树失效，功能页解锁/锁定批量暂停布局并整窗失效；0.8.2 修复的 150% DPI 下解锁/切页后控件补画问题继续通过上述失效逻辑覆盖。
- 主窗口背景刷新不随每次 `WM_SIZE` 同步重建：进入拖动/缩放循环时暂停刷新定时器，退出后或普通程序化尺寸变化后使用 120 ms 节流；后台渲染期间尺寸再次变化会丢弃旧结果并重新安排，渲染失败只保留预览缓存等待下一次尺寸变化，不会无限重试。主窗口 `OnMove`、`DpiChanged` 和最大化前更新当前屏幕的 `MaximizedBounds`，不再在每次 `OnResize` 中重复查询屏幕。
- 页面统一由 `UiTheme.ApplyToPage` / `WrapContentInCard` 应用主题和 HUD 卡片；长页面自动滚动。列表统一使用 `HudListView`（通过 WinForms 自身的双缓冲属性启用原生 `LVS_EX_DOUBLEBUFFER`，避免原生 ListView 在 `HandleCreated` 后重建扩展样式时丢失该位）；使用深色自绘行、缓存的 GDI 资源和每行一次背景填充；列头末尾附加自适应宽度的空填充列，覆盖原未绘制白条（随控件宽度、滚动条和列宽变化重新计算，不引入横向滚动条）。
- 服务器富行使用 `HudRichListView`（继承 `HudListView`）。它通过透明的 `SmallImageList` 取得固定行高，并由 `ServerListPainter` 自绘单元格、`MapThumbnailCache` 懒加载内嵌地图图并按设备像素缓存地图牌；未知地图绘制占位牌。覆盖 `OnDrawItem`/`OnDrawSubItem` 以避开 `UiTheme.ApplyListView` 的通用 OwnerDraw 处理，表头和填充列仍复用主题绘制。在线行含地图/模式、状态、玩家、延迟和 NAT 列，局域网行含地图/模式、状态、玩家和延迟列；延迟值按 `<50 ms` 绿色、`50–100 ms` 橙色、`>100 ms` 红色显示，无结果用静默的 `—`。地图图来源和版权说明见 [Assets/maps/SOURCE.md](../src/TongaPilot.App/Assets/maps/SOURCE.md)。
- 行内混合控件通过 `UiTheme.CenterFlowChildren` / `CenterRowControl` 垂直居中；普通按钮高度 32 并保留上下 margin。
- 输入框、下拉框、数字框启用状态文字为纯白色。**所有输入框**（单行、密码、多行、只读日志/编辑器及弹窗输入）统一使用 `UiTextBox`：外层绘制 HUD 深色切角板、1px 边框和焦点/悬停状态，内部托管无边框原生 EDIT 以保留输入、输入法、选择、cue banner 和滚动行为；0.13.1 起切角透明区域通过绘制透明父级背景实现，不再为每个输入框创建和随大小变化重建 Win32 窗口区域。聚焦时不会默认全选整段文本（`Ctrl+A` 仍可用），多行滚动条使用深色系统主题，并在主题应用后重新写入 HUD 文字/背景色，避免系统主题把文字重置为黑色。**数字输入**统一使用 `UiNumericUpDown`：自绘切角字段和上下三角微调按钮，保留键入、上下键、PageUp/PageDown、滚轮步进、范围钳制、Enter 提交和 Esc 还原，且不默认全选；同样不再使用窗口区域，而是绘制父级透明背景。**所有下拉选择器**（语言、局域网网卡、地图/模式、地图轮换）统一使用 `HudComboBox`，当前全部为固定列表（`DropDownList`），不再提供可编辑或自动补全输入；保留原生下拉列表和键盘行为，用与页面一致的深色切角字段、青色边框/箭头替换原生外观；固定列表字段文本左侧留 12 逻辑像素内边距，字段文本从选中项绘制以便语言切换后立即重绘，下拉列表滚动条使用深色系统主题。`HudComboBox` 仍用窗口区域裁出透明切角，但只在尺寸/DPI 切角实际变化时更新，并关闭 `SetWindowRgn` 的同步重绘标志、改由后续失效消息合并绘制；禁用状态字段底色使用 `InputDisabled`，聚焦时使用 `InputSurfaceFocus`。可滚动的页面/卡片、`HudListView` 与文本框滚动条也统一使用深色系统主题（系统支持时）。
- 带提示的空输入框统一使用 `UiTextBox` + `HintText`（原生 cue banner），不要恢复 WinForms `PlaceholderText`；提示文案仍由 `UiLocalization` 按源文案翻译。
- 窗口拖动、双击最大化、边缘缩放和工作区约束保留。
- 启动器使用统一的 HUD 风格 TP + V 图标：`ApplicationIcon` 把 `Assets/launcher-icon.ico` 写入可执行文件；主窗口和 `HudDialog` 通过 `AppIcon` 从内嵌 ICO 资源设置 `Form.Icon`，任务栏和窗口切换界面使用同一图标。ICO 含 16–48 px 简化字形、64–128 px 完整字形与 256 px 图像；同目录保留 `launcher-icon.svg` / `launcher-icon-small.svg` 源文件。

## 8. 语言切换

- 语言状态位于 `LauncherLocalization`；设置页和底部状态栏两个下拉框同步。
- 切换流程：保存语言到 `settings.json` → 暂停页面控件树布局 → 翻译静态控件 → 调用页面 `RefreshLanguage` → 恢复页面自己保存的地图/模式等内部值 → 只立即布局当前页，隐藏页在再次显示时补布局。
- 语言切换不重建窗口、不重新扫描 BFV、不重算 DLL 哈希、不断开 RCON、不丢失未保存输入。
- 静态控件通过 `UiLocalization.Apply` 和 `Control.Tag` 刷新；动态内容使用 `Loc.T` / `Loc.F`。
- 输入框、ComboBox 用户内容不翻译；地图/模式显示名由 `MapCatalog` 按当前语言解析，内部值保持不变。
- 英文词典为基础 `en-US.json` + 功能叠加词典 `en-US.lan.json` / `en-US.online.json` / `en-US.tools.json` / `en-US.bots.json` / `en-US.help.json`。

## 9. 实现约束与未验证范围

- 启动前只能访问启动、设置与帮助这类外壳工具页；RCON 认证成功后才能显示功能页。
- 启动器不自动关闭 BFV；返回/断开/断线/关闭都恢复 EAAC。
- 启动等待无固定总超时；只控制端口自动发现有 30 秒限时。
- 控制台只显示日志/摘要；不替代 BFV 引擎控制台。
- 管理页仍没有玩家列表；在线和局域网房主控制页只展示运行时主动推送的玩家，不等同于可随时查询的完整名单。服务器设置只使用结构化表单（官方 6 类/47 项，其中 21 项灰显；面板显示 26 个已对接官方项，规则 profile 另保留 5 个隐藏扩展字段），原始文本和旧文件导入 API 仅保留在 Core；真实的运行时结构化消息可能只覆盖部分字段，未验证前的差异仅作提示。
- 在线列表表头不可排序，筛选不持久化；复制链接没有可见成功提示。
- 在线和局域网房间控制的玩家列表依赖运行时推送，初始队伍只在收到 `switchteam` 推送后才显示；换边和踢出命令的真实游戏内效果尚未验证。队伍标记按 `m_Level` / `m_Mode` 映射，若当前运行时未推送这些字段或地图不在映射表内，只显示中性的同盟国/轴心国，不保证具体阵营。
- 局域网房间列表的玩家数来自房主启动器从 RCON 推送观察到的名单，可能不完整或延迟；最大人数来自房主设置。v2 LL1 Offer 不与旧启动器兼容，旧版无法发现新版房主。地图缩略图素材的再分发边界见 [Assets/maps/SOURCE.md](../src/TongaPilot.App/Assets/maps/SOURCE.md)。
- 真实 BFV 游戏内的 Join、Host、`updateserver`、`restartround`、`consolecmd`、管理命令、地图轮换和服务器设置效果未在本版本重新验证。
- “关闭房间”会尝试 `consolecmd` `disconnect` 和 `disconnect 1` 两种形式，但返回大厅效果尚未在真实 BFV 中验证；如果当前游戏版本不接受这些命令，启动器侧房间仍会关闭。
- 局域网运行时模式未完成真实双机 BFV 进图验证；路由/TUN、绕过 EA/Steam 的完全离线模式、跨子网、IPv6 和私有中继不在当前范围。
- UI 冒烟测试只验证窗口启动/渲染/关闭和初始页面布局，不替代真实 BFV/RCON 交互验证。

## 10. UI 源码索引

| 文件 | UI 职责 |
| --- | --- |
| [Program.cs](../src/TongaPilot.App/Program.cs) | WinForms 入口、单实例、未处理异常、冒烟参数 |
| [MainForm.cs](../src/TongaPilot.App/MainForm.cs) | 主窗口、`ILauncherHost`、页面注册表、状态缓存、语言布局、关闭清理 |
| [MainForm.Chrome.cs](../src/TongaPilot.App/MainForm.Chrome.cs) | HUD 指令轨、窗口控制、拖动/缩放、上下文导航、拉伸期背景刷新调度 |
| [MainForm.Start.cs](../src/TongaPilot.App/MainForm.Start.cs) | 启动页、门禁、功能页插入/移除、EAAC 恢复 |
| [LauncherVersion.cs](../src/TongaPilot.App/LauncherVersion.cs) | 从程序集元数据读取启动器版本号，供启动页和状态栏共用 |
| [AppIcon.cs](../src/TongaPilot.App/AppIcon.cs) | 从内嵌 ICO 资源加载图标，设置主窗口和 HUD 弹窗的窗口图标 |
| [MainForm.Runtime.cs](../src/TongaPilot.App/MainForm.Runtime.cs) | 启动/附加、路径确认、等待/注入、端口发现、RCON |
| [MainForm.Settings.cs](../src/TongaPilot.App/MainForm.Settings.cs) | 设置字段、语言选择、DLL 哈希缓存、诊断、路径/日志打开 |
| [AppPage.cs](../src/TongaPilot.App/AppPage.cs)、[AppPageRegistry.cs](../src/TongaPilot.App/AppPageRegistry.cs)、[PageCatalog.cs](../src/TongaPilot.App/PageCatalog.cs) | 页面契约、生命周期/注册表、页面组装 |
| [ILauncherHost.cs](../src/TongaPilot.App/ILauncherHost.cs)、[PageIds.cs](../src/TongaPilot.App/PageIds.cs)、[PageContracts.cs](../src/TongaPilot.App/PageContracts.cs) | 页面共享接口、页面 id、链接/目录契约 |
| [MapModeOptions.cs](../src/TongaPilot.App/MapModeOptions.cs)、[DirectoryStatus.cs](../src/TongaPilot.App/DirectoryStatus.cs) | 在线/LAN 中立的地图模式建议和目录状态 |
| [MainMenuPage.cs](../src/TongaPilot.App/Pages/MainMenuPage.cs) | 主菜单命令甲板和工具栏 |
| [OnlineServersPage.cs](../src/TongaPilot.App/Pages/Online/OnlineServersPage.cs) | 在线列表、目录、筛选、加入/旁观、链接、自动刷新 |
| [OnlineHostPage.cs](../src/TongaPilot.App/Pages/Online/OnlineHostPage.cs) | 在线主机设置和主机命令 |
| [OnlineRoomPage.cs](../src/TongaPilot.App/Pages/Online/OnlineRoomPage.cs) | 房主房间控制台（设置/操作/日志，进入前校验房主会话） |
| [HostRoomSession.cs](../src/TongaPilot.App/HostRoomSession.cs) | 仅内存的在线房主设置快照 |
| [RoomPlayerControl.cs](../src/TongaPilot.App/RoomPlayerControl.cs) | 在线/LAN 共用的两队伍玩家面板、换边/踢出与推送刷新 |
| [TeamBadge.cs](../src/TongaPilot.App/TeamBadge.cs)、[MapFactions.cs](../src/TongaPilot.App/MapFactions.cs) | 队伍标记徽章和地图/模式到阵营名称的映射 |
| [LanHostPage.cs](../src/TongaPilot.App/Pages/Lan/LanHostPage.cs)、[LanRoomPage.cs](../src/TongaPilot.App/Pages/Lan/LanRoomPage.cs)、[LanBrowsePage.cs](../src/TongaPilot.App/Pages/Lan/LanBrowsePage.cs) | LAN 广播/发现、房主房间控制、房间列表和直连加入 |
| [LanRoomSession.cs](../src/TongaPilot.App/LanRoomSession.cs) | 仅内存的局域网房主设置快照、房间 ID/端口、查房码与关闭回调 |
| [RconRoomRoster.cs](../src/TongaPilot.Core/RconRoomRoster.cs) | 运行时玩家推送的线程安全缓存，含最近 `clientstate` 的地图/模式 |
| [HostSettingsEditor.cs](../src/TongaPilot.App/HostSettingsEditor.cs) | 房间参数编辑控件组；地图/模式固定下拉、10% 吸附滑块、默认启用准备阶段；`m_IsSpectator` 标签为“主持者观战” |
| [UiSnapSlider.cs](../src/TongaPilot.App/UiSnapSlider.cs) | 可配置步长的百分比滑块和值标签；下限为 0 时不显示 0% 范围标签；向页面暴露 ValueChanged |
| [MapCatalog.cs](../src/TongaPilot.App/MapCatalog.cs) | 地图/模式内部值与官方显示名映射、固定列表内部值读取、地图缩略图别名归一化 |
| [RotationPage.cs](../src/TongaPilot.App/Pages/Tools/RotationPage.cs) | 地图轮换编辑/校验/发送、固定下拉与右侧可视化布局 |
| [RotationPreviewControl.cs](../src/TongaPilot.App/RotationPreviewControl.cs) | 下一张地图缩略图与轮转队列的自绘预览控件 |
| [ServerSettingsPanel.cs](../src/TongaPilot.App/ServerSettingsPanel.cs) | 可复用的官方 6 类/47 项服务器设置面板（26 项官方可编辑、21 项灰显；不再显示扩展区；独立页与房间设置页右侧共用）、规则 profile 保存/发送和运行时回读差异 |
| [ServerSettingsPage.cs](../src/TongaPilot.App/Pages/Tools/ServerSettingsPage.cs) | 独立服务器设置页外壳，承载 `ServerSettingsPanel` |
| [ConsolePage.cs](../src/TongaPilot.App/Pages/Tools/ConsolePage.cs) | 日志/RCON 摘要和控制台命令 |
| [AdminPage.cs](../src/TongaPilot.App/Pages/Tools/AdminPage.cs) | 玩家管理命令 |
| [HelpPage.cs](../src/TongaPilot.App/Pages/HelpPage.cs) | 玩家帮助页（左侧四个模块切换，按按钮功能说明，人机控制列出 20 项参数；启动前也可访问） |
| [GitHubLink.cs](../src/TongaPilot.App/GitHubLink.cs) | 状态栏 GitHub 图标链接（位于版本号右侧，内嵌图标、无可见文字、键盘可访问） |
| [Loc.cs](../src/TongaPilot.App/Loc.cs)、[UiLocalization.cs](../src/TongaPilot.App/UiLocalization.cs) | 动态/静态本地化与布局暂停/恢复 |
| [UiTheme.cs](../src/TongaPilot.App/UiTheme.cs)、[UiButton.cs](../src/TongaPilot.App/UiButton.cs)、[HudWidgets.cs](../src/TongaPilot.App/HudWidgets.cs) | HUD 主题、按钮和绘制组件 |
| [UiTextBox.cs](../src/TongaPilot.App/UiTextBox.cs)、[UiNumericUpDown.cs](../src/TongaPilot.App/UiNumericUpDown.cs)、[HudComboBox.cs](../src/TongaPilot.App/HudComboBox.cs)、[HudListView.cs](../src/TongaPilot.App/HudListView.cs) | HUD 切角输入框（原生 EDIT 子控件、cue banner）、HUD 数字输入/微调按钮、HUD 自绘下拉框、原生双缓冲列表 |
| [HudRichListView.cs](../src/TongaPilot.App/HudRichListView.cs)、[ServerListPainter.cs](../src/TongaPilot.App/ServerListPainter.cs)、[ServerRowPresentation.cs](../src/TongaPilot.App/ServerRowPresentation.cs)、[MapThumbnailCache.cs](../src/TongaPilot.App/MapThumbnailCache.cs) | 服务器富行列表、单元格/徽标/地图牌绘制、行展示模型和内嵌地图缩略图缓存 |
| [Assets/maps/SOURCE.md](../src/TongaPilot.App/Assets/maps/SOURCE.md) | 内嵌 BFV 地图缩略图的来源、转码和许可说明 |
| [UiMessageBox.cs](../src/TongaPilot.App/UiMessageBox.cs)、[UiPrompt.cs](../src/TongaPilot.App/UiPrompt.cs)、[HudDialog.cs](../src/TongaPilot.App/HudDialog.cs) | HUD 弹窗和输入框 |
| [LauncherTabControl.cs](../src/TongaPilot.App/LauncherTabControl.cs) | 页面容器，页签条不绘制 |
| [LauncherBackdrop.cs](../src/TongaPilot.App/LauncherBackdrop.cs) | 全局背景与 HUD 叠加 |
| [LauncherLocalization.cs](../src/TongaPilot.Core/LauncherLocalization.cs) | 语言规范化、词典合并和翻译 |
| [en-US.json](../src/TongaPilot.Core/Localization/en-US.json)、[en-US.lan.json](../src/TongaPilot.Core/Localization/en-US.lan.json)、[en-US.online.json](../src/TongaPilot.Core/Localization/en-US.online.json)、[en-US.tools.json](../src/TongaPilot.Core/Localization/en-US.tools.json)、[en-US.bots.json](../src/TongaPilot.Core/Localization/en-US.bots.json)、[en-US.help.json](../src/TongaPilot.Core/Localization/en-US.help.json) | 共享/功能区/工具页/人机/帮助英文词典 |

## Bot 行为页

主菜单“更多工具”及在线、局域网房间控制页提供“Bot 行为”入口。页面复用 HUD 切角卡片、滑块、输入框和下拉选择器，按战略与协同、战斗与生存、支援与载具、出生与命令分组。支持双方和分队草稿，所有默认滑块居中，恢复默认只修改草稿，确认后批量应用并等待插件回复。两项秒数保留精确输入，语言切换保留草稿。页面继续受功能解锁门禁，局内应用要求房主会话，断线取消待处理操作。详见 [Bot 行为控制](Bot行为控制.md)。
