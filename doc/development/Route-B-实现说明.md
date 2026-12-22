# Tonga-Pilot Route B 实现说明：独立重写 TONGA BFV 启动器

> 过程性文档：本文记录 0.3–0.18.2 的实现过程、协议核对和版本验证；当前设计以 [整体设计与实现](../整体设计与实现.md)、[UI 设计与实现](../UI设计与实现.md)、[架构与协同开发](../架构与协同开发.md) 和 [局域网运行时模式](../局域网运行时模式.md) 为准。

- 版本：0.18.2（PR/开发版本，尚未发布为稳定版；最新稳定版 0.8.0）
- 源码根目录：仓库根目录
- 日期：2026-12-22
- 相关运行时约束：[TONGA 运行时接口与行为约束](../TONGA运行时接口与行为约束.md)

## 1. 目标与结论

路线 B 的目标是：**不再依赖原 `TongaLauncher.exe` 运行，但仍复用本机 `Tonga.dll`、BFV、TONGA 官方公共目录和本地控制协议**，实现一个独立启动器。

本次已实现一个可构建的 C#/.NET 8 WinForms 启动器：

- 入口项目：[TongaPilot.App.csproj](../../src/TongaPilot.App/TongaPilot.App.csproj)
- 核心协议/系统库：[TongaPilot.Core.csproj](../../src/TongaPilot.Core/TongaPilot.Core.csproj)
- 测试与在线诊断运行器：[TongaPilot.Tests.csproj](../../tests/TongaPilot.Tests/TongaPilot.Tests.csproj)
- 已发布（2026-12-21，0.8.0；项目已由 Tonga-Lan 更名为 Tonga-Pilot，解决方案/项目/命名空间/可执行文件/启动器数据目录统一为 `TongaPilot` 命名；旧数据目录 `%LOCALAPPDATA%\TongaLan` 仅作一次性迁移来源保留）：
  - `dist\Tonga-Pilot\TongaPilotLauncher.exe`（框架依赖单文件，3,429,984 字节，SHA-256 `BB1E78286F4D0A5FEE572D1150979D5FBEC64BCF0E6DA7E45B49C00456F0A617`）
  - `dist\Tonga-Pilot-selfcontained\TongaPilotLauncher.exe`（自包含单文件，164,881,013 字节，SHA-256 `2F9134CF5516C9872FAD97C4E8C5C98DA85306217242253C3409A189E9290E12`）
  - 两个发布目录均附带 `Tonga.dll`（9,426,944 字节，SHA-256 `B0B155E1554CAB009686973AEA4D479A4BF5E4B1A21AABB69D99AA421F935DC8`），与 `runtime/Tonga.dll` 一致；单文件发布通过 `ExcludeFromSingleFile` 保留为外部伴随文件。
- 未发布（PR 版本 0.8.1，2026-12-21）：新增版本号、PR 与稳定版发布协同规则；版本号唯一来源统一为 `TongaPilot.App.csproj` 的 `<Version>`，启动页/状态栏、`User-Agent` 和启动日志由程序集版本派生。版本号已升至 0.8.1，但该版本只是 PR/开发版本，尚未由项目负责人发布为稳定版；验证记录见 8.3。
- 未发布（PR 版本 0.8.2，2026-12-21）：修复功能页解锁、页面切换和 150% DPI 下部分控件/卡片需要等待后才补齐的渲染问题。背景缓存改在 `OnLoad` 后按最终 DPI 客户区尺寸预热，`LauncherBackdrop.Paint` 按 `Graphics.VisibleClipBounds` 只复制脏区，主窗口增加 `ResizeRedraw`；`LauncherTabControl` 切换页面时使新页面整棵子树失效，`SetFeatureUi` 批量暂停布局并在结束时整窗失效，同时保留 `WS_EX_COMPOSITED`。该版本仅为 PR/开发版本，尚未发布为稳定版；验证记录见 8.3。
- 未发布（PR 版本 0.8.3，2026-12-21）：修复局域网房间列表约每 4 秒因 `LastSeenUtc` 变化而清空重建、ListView 列头右端未绘制区域白条，以及 TONGA 高频 RCON 推送（`clientstate`/`modlist`/`playerstats`/`switchteam`）逐条写日志并驱动隐藏页日志 UI 追加的问题。列表仅在房间集合/显示字段变化时重建，年龄列原地更新；列头增加随控件宽度和滚动条调整的填充列；重复推送日志按摘要每 60 秒汇总；控制台和房间控制台隐藏时只保留有界待显示缓冲，可见时合并为一次 UI 追加。该版本仅为 PR/开发版本，尚未发布为稳定版；验证记录见 8.3。
- 未发布（PR 版本 0.8.4，2026-12-21）：将本地 RCON 认证等待首个响应的超时从 4 秒延长到 10 秒，降低运行时初始化较慢或系统负载较高时认证请求尚未得到响应就被判为连接失败的风险；协议、密码算法、端口发现和界面行为不变。该版本仅为 PR/开发版本，尚未发布为稳定版；验证记录见 8.3。
- 未发布（PR 版本 0.9.0，2026-12-21）：在“设置与诊断”新增 RCON 认证超时设置（1–60 秒，默认 10 秒），保存到启动器 `settings.json` 的 `rconAuthTimeoutSeconds` 字段；连接时按该值等待认证首个响应，超时仍按连接失败处理且不自动重试。旧设置文件没有该字段或值越界时回退默认 10 秒。该版本为新增兼容设置项（MINOR）；仅为 PR/开发版本，尚未发布为稳定版；验证记录见 8.3。
- 未发布（PR 版本 0.9.1，2026-12-22）：移除顶部 HUD 指令轨中重复的“打开 TONGA 链接…”和“刷新目录”按钮（两者仍保留在在线房间列表页工具栏），放大主菜单“更多工具”按钮，状态栏与设置页语言选择器改为 HUD 自绘下拉框；同时修复局域网房间列表空输入框的 WinForms `PlaceholderText` 在 `WM_PAINT` 中反复自我失效、导致整页透明卡片持续重绘和闪烁的问题，改用原生 cue banner（`UiTextBox`）。该版本为修复/样式维护（PATCH）；仅为 PR/开发版本，尚未发布为稳定版；验证记录见 8.3。
- 未发布（PR 版本 0.9.2，2026-12-22）：语言、局域网网卡、地图/模式与地图轮换的全部下拉选择器统一改用 `HudComboBox`，通过窗口区域裁切透明切角、自绘 HUD 字段/箭头，并为固定列表、可编辑输入和下拉列表项增加文字内边距；可编辑输入仍保留原生 EDIT 子控件的自动补全与键盘行为。该版本为修复/样式维护（PATCH）；仅为 PR/开发版本，尚未发布为稳定版；验证记录见 8.3。
- 未发布（PR 版本 0.9.3，2026-12-22）：优化在线房间列表滚动与刷新响应。所有 ListView 在句柄创建时启用原生 `LVS_EX_DOUBLEBUFFER`，自绘行改用缓存的 GDI 画刷/画笔并由每行 `DrawItem` 统一绘制背景；在线列表目录刷新在房间 ID 顺序不变时原地更新变化单元格，顺序变化时保留顶部可见房间，筛选输入增加 200 ms 防抖。该版本为修复维护（PATCH）；仅为 PR/开发版本，尚未发布为稳定版；验证记录见 8.3。
- 未发布（PR 版本 0.9.4，2026-12-22）：统一原生输入控件外观与交互。`UiTextBox` 改为外层自绘 HUD 切角边框、内部托管无边框原生 EDIT，文字保持白色，聚焦不默认全选（仍支持 Ctrl+A），多行滚动条与页面/卡片、ListView、下拉列表滚动条使用深色系统主题；新增 `UiNumericUpDown`，以自绘切角字段和上下三角按钮替换原生 NumericUpDown。设置页、主机设置、地图轮换、服务器设置、控制台、房间日志、管理页和弹窗中的所有 TextBox/NumericUpDown 均已替换。该版本为样式修复（PATCH）；仅为 PR/开发版本，尚未发布为稳定版；验证记录见 8.3。
- 未发布（PR 版本 0.10.0，2026-12-22）：随附 `Tonga.dll` 以 Tonga-Admin-V9 为基线加入 LAN 运行时补丁；启动器新增 `LanRuntimeMode`，房主/成员使用 LL1 房间 ID 和游戏端口派生会话材料并写入 `lan-mode.bin`，随附运行时在 host/client worker 启动时应用并跳过 TONGA Rendezvous，LL1 发现协议不变；在线模式在会话文件缺失/无效/角色或目标不匹配时回退原始 worker。房主/成员页增加运行时支持标记检查、会话文件维护和提示文案更新；新增 1 项离线测试（共 27 项），并增加独立 C 源码、PE 补丁构建脚本与 C 桩测试。真实双机 BFV 进图仍未验证；设计见 [局域网运行时模式](../局域网运行时模式.md)，验证记录见 8.3。
- 未发布（PR 版本 0.11.0，2026-12-22）：新增局域网房主专属“局域网房间控制”页，创建并广播成功后自动进入；左侧显示房间摘要，右侧根据本地控制连接收到的 `playerstats` / `switchteam` / `removeplayer` 推送显示玩家，支持换边与踢出。玩家缓存下沉到 `RconRoomRoster`，没有同步名单查询，推送字段和初始队伍覆盖范围仍需真实对局验证。修复可编辑地图/模式下拉框残留整段选区（增加焦点/下拉/提交/文本事件清理及原生 EDIT 选区读取），移除兵力值与回合时间滑块的 0% 下限标签，并在活动局域网房间和房间控制页显示“关闭房间”、隐藏“返回启动页”。新增 1 项离线测试（共 28 项）；顶部导航和真实对局验证范围见 8.3。
- 未发布（PR 版本 0.12.0，2026-12-22）：在线与局域网房间控制页共用新的中立 `RoomPlayerControl` 玩家面板，基础玩家功能保持一致：运行时玩家状态、换边和踢出；在线页保留 Tonga 服务器的房间设置、控制按钮和房间日志，局域网页保留房间摘要与查房码。共享面板统一使用 `RconRoomRoster` 缓存，创建/开始地图/结束房主会话和 RCON 重连时清理旧名单。已通过构建、离线测试和隔离 WinForms 探针验证共享面板在两页均能显示玩家与启用动作；真实在线/LAN 对局和命令效果仍待验证，详见 8.3。
- 未发布（PR 版本 0.12.1，2026-12-22）：移除局域网加入流程在密码确认后的额外版本/登录确认框，密码通过后直接继续运行时连接、写入 `lan-mode.bin` 并发送 `client` 命令；保留密码提示、运行时 LAN 模式支持检查和加入失败错误提示。同步删除该确认框的英文条目并更新 UI 文档。属于交互修复（PATCH）；验证记录见 8.3。
- 未发布（PR 版本 0.13.0，2026-12-22）：在线与局域网房间控制页共用玩家面板改为两个队伍左右并列，每个队伍显示“玩家 / 击杀 / 阵亡 / 延迟”和队伍标记；`RconRoomRoster` 追加接收 `clientstate` 的 `m_Level` / `m_Mode`，由 `MapFactions` 映射美军/英军/德军/日军（未知时回退同盟国/轴心国），并处理 Twisted Steel / Panzerstorm 的 Grand Operations 阵营差异。`LanRoomSession` 升级为保存内存中的设置快照、房间 ID/端口、查房码和关闭回调；局域网房间控制页复用 `HostSettingsEditor`，加入“开始地图”“更新运行中设置”“重启当前回合”“立即禁用准备阶段”“保存主机设置到 Tonga.cfg”“地图轮换”“服务器设置”按钮，其中“开始地图”发送前刷新 `lan-mode.bin`。在线和局域网房间控制页的“关闭房间”在清理会话前发送 BFV `consolecmd` 的 `disconnect` 尝试返回大厅，真实效果待验证。这是新增功能的 MINOR 版本；验证记录见 8.3。
- 未发布（PR 版本 0.13.1，2026-12-22）：修复窗口拉伸时的卡顿、掉帧和闪屏。全局背景缓存从“每个新客户区尺寸同步重绘整图”改为旧缓存预览 + `MainForm.Chrome` 节流后后台按最终尺寸重建，最终背景合成质量从 `HighQuality` 降为默认合成（单次 1280×820 背景生成由约 277 ms 降至约 30 ms），并复用预览缓冲区避免连续拉伸反复分配大位图；移除 `WS_EX_COMPOSITED` 整窗离屏合成，改为 `UiTheme.EnableDoubleBuffering` 为页面、透明容器和文本/自绘控件逐控件启用双缓冲；`UiTextBox` 与 `UiNumericUpDown` 改为绘制透明父级背景实现切角，不再随尺寸变化反复调用 `SetWindowRgn`；`HudComboBox` 的切角区域只在尺寸/DPI 真正变化时更新，并关闭同步重绘标志。同步检查并修复各页渲染：两队伍玩家表格的玩家列占满剩余宽度、数字列按 DPI 缩放，局域网房间列表列宽按 DPI 缩放，主菜单工具栏按钮尺寸按 DPI 缩放，远端卡片自动滚动范围只在变化时写入。临时离线探针在 144 DPI 下循环快速改变窗口尺寸（1560×1020–1920×1230）验证，`SetWindowPos` 平均响应由基线的约 590 ms 降至约 42 ms；设置页与启动页在 144 DPI 下截图核对输入框切角、字体与布局。属于性能/渲染修复（PATCH）；仅离线构建、测试、UI 冒烟和桌面探针验证，未执行真实 BFV/EAAC/RCON、Host/Join 或局域网双机操作；验证记录见 8.3。
- 未发布（PR 版本 0.13.2，2026-12-22）：优化启动等待、取消后重试和已有运行时附加体验。新增 Core `PendingLaunchRequest` 记录最近一次 Steam/EA 启动请求，取消等待后 3 分钟复用窗口内再次点击会重新临时处理 EAAC 并继续等待原请求，不重复调用隐藏的 `ShellExecuteA`；启动等待显示“等待 Steam/EA 拉起 BFV”“等待 BFV 初始化”“等待控制端口/RCON 认证”三阶段和已等待秒数，每 10 秒写心跳日志，90 秒后只做非阻塞提示且不设固定总超时。BFV 已运行且加载 `Tonga.dll` 时启动按钮显示“连接游戏”，取消等待后待复用状态显示“继续等待”；模块探测合并为一次列表读取，RCON 控制端口等待缩短轮询并缓存日志状态。属于启动流程和交互优化（PATCH）；仅离线构建、测试和 UI 冒烟验证，未执行真实 BFV/EAAC/RCON 启动链或局域网双机操作；验证记录见 8.3。
- 未发布（PR 版本 0.13.3，2026-12-22）：按用户要求移除启动等待状态标签中的已等待秒数，仅保留“等待 Steam/EA 拉起 BFV”“等待 BFV 初始化”“等待控制端口/RCON 认证”三阶段名称；内部心跳日志和 90 秒后的非阻塞提示继续保留，90 秒提示不含已等待秒数。真实 BFV 测试同时确认：关闭已连接的启动器后，TONGA 在最后一个控制连接断开后可能不再接受新的 RCON 连接；即使系统仍显示 11790 处于监听，新启动器也可能认证超时或被拒绝。因此本轮移除“连接游戏”按钮和直接复连承诺：BFV 已运行且加载 `Tonga.dll` 时只保留“启动游戏”并提示将尝试连接；listener 不存在时立即提示完全退出 BFV 后重新启动，listener 存在但认证失败时按连接失败处理并建议重启。启动请求复用与取消等待逻辑不变。属于交互与正确性修复（PATCH）；验证记录见 8.3。
- 未发布（PR 版本 0.14.0，2026-12-22）：在线与局域网房间列表改为富行显示，内嵌官方 MARNE/TONGA 站点的 BFV 地图缩略图（转为 320×180 JPEG，来源/许可记录于 `Assets/maps/SOURCE.md`），并在列表中显示地图/模式、状态徽标和玩家数量；地图别名通过 `MapCatalog.ThumbnailKey` 归一化，未知地图显示占位牌。LL1 Offer 升级为 v2 格式，携带地图、模式、玩家数/上限、Tickrate、密码/旁观标志等元数据，房主从 `LanRoomSession`/`RconRoomRoster` 生成；解析器只接受 v2 Offer，旧版启动器无法发现新版房主。局域网列表新增“复制查房码”按钮并在原位刷新元数据/时间。该版本含 UI 新功能与不兼容协议升级（MINOR）；验证记录见 8.3。
- 未发布（PR 版本 0.15.0，2026-12-22）：服务器设置页升级为原版 TONGA 41 项结构化配置并保留原始文本；新增目录/单位/极性映射、profile、运行时 `settings`/`mainsettings` 回读和认证 greeting 处理器。启动器数据默认迁至 `%LOCALAPPDATA%\TongaPilot`，拆分为全局偏好、房间默认值、服务器规则和日志；主机/房间页不再读写 `Tonga.cfg` 主机字段，原版主机默认值和规则通过显式导入读取，不导入密码。`server`/`updateserver` 的兵力值、回合时间、禁用准备阶段与规则 profile 共用值；测试增至 33 项。属于新功能里程碑（MINOR）；真实 BFV 内的应用时机/逐项效果及 `mainsettings` 实际形状仍待验证；验证记录见 8.3。
- 未发布（PR 版本 0.16.0，2026-12-22）：在线与局域网房间列表增加刷新率与延迟显示，在线列表增加 NAT 信号列。刷新率按原版启动器习惯把目录/LL1 的 0/1/2 映射为 30/60/144 Hz，其他正数按 Hz；在线延迟对可见行主机做近似 ICMP 探测（1 秒超时、30 秒缓存），局域网延迟取既有 LL1 Query→Offer 往返；NAT 来自公共目录 `natType`（0/1 三格、2 两格、3 一格），局域网 Offer 无该字段，不显示 NAT 列。无响应统一显示 `—`，不附加防火墙/代理屏蔽提示。新增 Core 刷新率/主机延迟辅助类，测试增至 34 项；属于新功能里程碑（MINOR）。真实游戏内/双机环境与 ICMP 可达性仍取决于实际网络；验证记录见 8.3。
- 未发布（PR 版本 0.17.0，2026-12-22）：完成房间/服务器设置与地图轮换界面整理。在线/局域网房间设置页改为左右布局，右侧嵌入可复用的 `ServerSettingsPanel`；兵力值/回合时间等滑块按 10% 吸附；地图/游戏模式全部改为固定下拉；局域网只保留一个服务器名称并默认 `TongaPilot` + 四位随机数字；禁用准备阶段默认启用。服务器设置从 41 项 TONGA/BF1 目录精简为 31 项 BFV 有效设置，移除机械巨兽、精英兵种、制式步枪、单动式步枪、无上限弹匣、永久迷雾、地图投票、延迟锁定、观战延迟和队伍平衡；同时移除原始文本分类/编辑/导入入口。地图轮换页新增下一张地图与轮转队列的缩略图预览，使用内嵌 BFV 地图图。关闭房间改为先发送 `disconnect`、收到运行时 `error` 后重试 `disconnect 1`。属于新功能里程碑（MINOR）；真实 BFV/RCON 交互效果仍待验证，验证记录见 8.3。
- 未发布（PR 版本 0.17.1，2026-12-22）：汇总 0.17.0 后的两项界面修复。独立“服务器设置”页增加房主会话校验并仅在有在线/局域网房主会话时显示主菜单入口；在线/局域网房间设置页的左右比例从 44/56 调整为约 54/46，右侧 `ServerSettingsPanel` 分类按钮改用更紧凑宽度，缓解左侧参数区拥挤和右侧横向留白。属于维护性修复（PATCH）；未改变服务器规则目录、协议或局域网运行时。验证记录见 8.3。
- 未发布（PR 版本 0.18.0，2026-12-22）：服务器规则按 BFV 官方社区游戏 6 类（兵种/配备/其他/规则/载具/武器）重组，展示 47 个官方项；随附 Tonga.dll 已对接 26 项，21 项保留灰色不可点击占位，5 项 Tonga 扩展/主机字段单独显示在扩展区。目录新增 availability/source 元数据，并拆分 `All` 展示目录与 `Supported` 31 项可编辑目录；灰显占位不写入 profile、文本、默认值或运行时差异统计，现有 31 个 raw key 和 schema v1 保持不变。属于新功能里程碑（MINOR）；仅离线测试与 UI 冒烟验证，真实 BFV 逐项效果及映射存疑项仍待验证；验证记录见 8.3。
- 未发布（PR 版本 0.18.1，2026-12-22）：主菜单右侧“更多工具”只保留“控制台”和“设置与诊断”，不再显示“房间控制台”“地图轮换”“服务器设置”“管理”；这些页面及其既有房间内入口保持不变，管理页实现保留但主菜单不再提供入口。属于界面精简/维护（PATCH）；未改变协议、服务器规则目录或局域网运行时；验证记录见 8.3。
- 未发布（PR 版本 0.18.2，2026-12-22）：按界面反馈精简服务器规则面板：右侧不再显示 Tonga 扩展区（5 个扩展/主机字段仍保留在目录和 profile，`Game.DisablePreRound` 由左侧主机复选框维护）；紧凑面板隐藏无主机提示；只有未保存时才显示修改提示；分类标题不再显示官方对接计数；左侧 `m_IsSpectator` 标签由“旁观者模式 (IsSpectator)”改为“主持者观战”。属于界面/文案修复（PATCH）；未改变协议、设置目录或 profile 格式；验证记录见 8.3。

可明确得出的结论：

1. 启动器外壳、启动页/功能解锁、主菜单与四个在线/局域网入口、EAAC 临时文件处理、配置、公共目录浏览器、路径发现、隐藏 ShellExecuteA 启动请求、全 BFV 进程注入监视、URI 链接解析、单实例、本地 RCON 客户端、Join/Host/Update/Restart/Console 命令、基础玩家管理命令、地图轮换、官方 6 类/47 项 BFV 结构化服务器设置（26 项官方可编辑、21 项灰显，profile 保留 5 个隐藏扩展字段；界面不再提供原始文本）、以及局域网广播/发现与运行时 LAN 直连已实现。
2. `Tonga.dll` 是运行时的核心，仍必须存在；0.6.0 起静态运行时随启动器目录发布，启动器优先使用该副本并把它注入 BFV 或在已有环境上附加，缺失时回退 `%APPDATA%\TONGA\Tonga.dll`。
3. EAAC 处理已按原版 TONGA 的逻辑实现：启动游戏前将 `EAAntiCheat.GameServiceLauncher.exe` 临时重命名为 `.exe.bak`，注入成功后恢复；点击返回、收到连接断开或退出启动器时也会尝试恢复。界面在启动成功并完成 RCON 认证前不显示功能页。
4. 本地控制协议字段和值类型已由实现核对，并由 mock RCON 测试覆盖。2026-12-21 本机真实 Tonga.dll 环境中 **RCON 认证和功能页解锁已验证**（原 TONGA 启动的 BFV，以及本启动器 0.3.1/0.3.2 自行启动的 BFV 均已验证）。真实会话中已从 UI 发送过一次 Join（房间 #52481），但运行时随后记录 lost connection，未确认成功入房；Host、updateserver、restartround、consolecmd 等命令尚未在真实会话中执行。
5. 原 `TongaLauncher.exe`、原 `Tonga.dll` 和 `Tonga.cfg` 未被本次实现修改。BFV 目录中的 `EAAntiCheat.GameServiceLauncher.exe` 只在启动游戏时按 TONGA 方式临时重命名，随后恢复；文件内容未被改写。哈希核对见第 8 节。
6. 0.4.0 起解锁后进入主菜单，提供“创建在线对战”“创建局域网对战”“加入在线对战”“浏览局域网对战”四个入口；整体按钮/输入/列表/复选框/卡片使用统一深色主题。0.5.0 进一步统一了字号、页标题和按钮规格，并把语言选择移到状态栏；0.7.0 固定语言选择在状态栏最右侧、把目录状态移到在线房间列表页，并移除可见页签；0.7.1 重构为 HUD / Sci-Fi FUI 主题与布局（移除标题栏品牌区、全局 HUD 叠加、启动页居中单卡并移除占位遥测图表、主菜单命令甲板与右侧工具栏）。局域网模式实现了同私有 IPv4 子网的 LL1 目录广播/发现；0.10.0 起由随附运行时补丁在 host/client worker 中应用会话材料并跳过 Rendezvous，不再依赖私有端点的 Rendezvous 邀请；真实双机 BFV 进图尚未验证。
7. 产品名称为 **Tonga-Pilot**（原名 Tonga-Lan），界面支持简体中文（默认）和 English；语言选择保存在启动器 `settings.json`，不写入 `Tonga.cfg`，也不依赖 TONGA 的语言实现。0.4.0 的 UI 改动和 0.5.0 的界面/数据位置改动未重新执行真实 BFV 游戏内验证。
8. 0.5.0–0.14.x 期间启动器自己拥有的 `settings.json` 与 `launcher.log` 默认保存在 `TongaPilotLauncher.exe` 同目录，目录不可写时回退 `%LOCALAPPDATA%\TongaPilot`。0.15.0 起默认统一为 `%LOCALAPPDATA%\TongaPilot` 下的 `settings.json`、`profiles\room.json`、`profiles\server-settings.json` 和 `logs\launcher.log`；旧程序目录与 `%LOCALAPPDATA%\TongaLan` 的缺失文件在首次启动时导入，不覆盖已有文件并保留旧文件作为备份。`Tonga.cfg`、`logs\*-TONGA.log`、`ServerSettings.txt`、`Profiles`、`api-identity.pem` 属于 TONGA 运行时，继续固定在 `%APPDATA%\TONGA`，不能随启动器迁移。
9. 0.6.0 起静态运行时 `Tonga.dll` 作为伴随文件放入启动器目录/发布包；启动器默认优先使用该副本，其次回退 `%APPDATA%\TONGA\Tonga.dll`，手动选择的路径优先并记录 `tongaDllPathExplicit`。启动器自身不修改或自动更新 Tonga.dll；0.10.0 的随附 `runtime/Tonga.dll` 是维护者从 Tonga-Admin-V9 通过 `tools/TongaLanPatch` 构建并固定哈希的 LAN 补丁版。`api-identity.pem`、`Profiles`、`logs`、`Tonga.cfg`、`ServerSettings.txt` 等运行时状态仍留在 `%APPDATA%\TONGA`。
10. 0.6.1 起移除了“设置与诊断”中的“注册 tonga:// 处理程序”按钮、处理程序状态行、诊断输出中的 handler 行以及“协议与边界说明”里与 LongaLocal/原启动器关联有关的说明，并删除 `TongaUriRegistration`。启动器不再读取或写入 `HKCU\Software\Classes\tonga`；与 TONGA 服务器/Tonga.dll 相关的 `tonga://` 房间链接解析、复制/打开链接和单实例参数转发保留。
11. 0.7.0 起主窗口不再绘制页签，启动页/设置页用按钮进入，解锁后从主菜单主按钮和“更多工具”进入各页；窗口改为无边框自绘标题栏，内部显示最小化/最大化/关闭；地图和游戏模式在主机/LAN/轮换下拉框中显示 BFV 官方中文/英文名，内部发送值不变；语言切换改为缓存状态/哈希、批量暂停布局并延迟隐藏页重排，本机日志实测约 0.09–0.24 秒。0.7.1 移除传统标题栏/品牌标题区，只保留透明 HUD 指令轨与内部窗口控制；窗口背景叠加 HUD 网格/扫描线/刻度，启动页改为居中的单张 HUD 启动卡并移除占位遥测图表，主菜单改为左侧 2×2 命令甲板与右侧工具栏；同时移除“启动游戏”确认弹窗，所有消息/确认/输入弹窗改用 HUD 风格并精简为用户动作导向的短文案。全部功能与门禁不变；本轮未重新执行真实 BFV 启动链。
12. 0.8.0 起功能页从 `MainForm` 拆为独立 `AppPage` 模块并由 `AppPageRegistry` / `PageCatalog` 管理；在线与局域网页面完全分离、无直接相互引用，地图/模式建议通过中立 `MapModeOptions` 传递；`ServerSettingsStore` 与 `RotationText` 下沉 `Core`，英文词典拆为共享基础加 `en-US.lan.json` / `en-US.online.json` 叠加；离线测试增加到 25 项。行为门禁、EAAC、注入和 RCON 时序不变，未重新执行真实 BFV 启动链。

## 2. 功能实现情况

| 功能 | 状态 | 说明 |
| --- | --- | --- |
| 原 `Tonga.cfg` 读取 | 已完成 | 保留未知 JSON 字段和原类型。 |
| 原配置写回 | 已完成 | 仅在用户请求保存主机设置/RCON 密码，或首次启动需要生成 RCON 密码时写入。 |
| 公共服务器目录 | 已完成 | `/v2/games/bfv/servers`，pageSize=100，最多 25 页；处理 `data`、`pagination`、`hasNext`、`totalPages`、去重和分页失败部分结果。 |
| 服务器筛选/搜索 | 已完成 | 按名称、ID、地图、模式、地区、主机等字段匹配。 |
| 加入/旁观 | 已完成（协议实现） | 使用 `client` 命令；密码提示、旁观字符串 `"1"`。真实会话中曾从 UI 发送一次 join（房间 #52481），运行时随后记录 lost connection，未确认成功入房；旁观未实测。 |
| 主机启动/更新/重启 | 已完成（协议实现） | 使用 `server`、`updateserver`、`restartround`；未在真实会话上执行。 |
| 控制台命令 | 已完成 | 使用 `consolecmd` + `m_Value`；未在真实会话上执行。 |
| RCON 认证、greeting、10 秒 keepalive | 已完成 | mock 两端测试通过；2026-12-21 在本机真实 `Tonga.dll` 环境中认证成功并解锁功能页。 |
| 本地控制端口发现 | 已完成 | 优先 `lanip` 端口、日志中的 `Remote control is listening on port`，再回退到 BFV PID 的唯一 TCP listener。可手动覆盖。 |
| BFV 路径发现 | 已完成 | 运行进程、Steam 库/清单、EA 注册表、Epic 清单、常见目录、手动选择。 |
| Tonga.dll 路径与哈希 | 已完成（自动化测试覆盖解析顺序） | 静态运行时随启动器目录发布（`runtime/Tonga.dll`，复制到 exe 同目录）；默认优先启动器目录，其次回退 `%APPDATA%\TONGA\Tonga.dll`，手动路径优先；界面显示来源和 SHA-256，发布时随两个 dist 目录分发。 |
| 进程模块状态与 EAAC 检测 | 已完成 | `Tonga.dll` 分为已加载/未加载/无法读取三态；检测 `EAAntiCheat*` 进程；模块不可读时不会假定“未加载”。新增对 `Extension.Twinkle.Codec.dll` 的检测，用于按 TONGA 的时机注入。 |
| 启动页与功能门禁 | 已完成（UI 验证） | 初始只可访问“启动”“设置与诊断”页和启动相关控件；功能页对象在构造时创建但不加入 TabControl，RCON 认证成功后才插入并显示；页签栏不绘制；默认落点为主菜单；返回/连接丢失会重新锁定。 |
| 主菜单与页面导航 | 已完成（UI 自动化与截图核对） | 四个按钮进入在线设置、局域网设置、在线列表、局域网列表；0.18.1 起主菜单“更多工具”只保留控制台和设置与诊断，房间控制台由在线房间流程进入，地图轮换/服务器设置由房间控制页进入，管理页无主菜单入口；页签栏隐藏，功能页默认显示“主菜单”；返回主菜单只切页。0.7.1 改为左侧 2×2 命令甲板、右侧“更多工具”纵向工具栏。 |
| 无边框窗口与 HUD 指令轨 | 已完成（本机 UI 自动化核对，0.7.1 保留结构） | 0.7.0 验证了内部最小化/最大化/还原/关闭按钮、拖动、双击最大化、6px 边缘缩放、工作区约束和 PerMonitorV2 DPI；`WM_NCHITTEST` 边缘与角命中、最大化/还原/最小化/关闭均验证。0.7.1 移除品牌标题区，只保留透明 HUD 指令轨承载导航按钮与窗口控制。 |
| 地图/模式显示名 | 已完成（UI 截图核对；映射为 App 内静态字典） | 主机/LAN/轮换下拉框显示 BFV 官方中文/英文名，内部发送值保持原值；未知值保留可读回退；切换语言保留当前内部选择。 |
| HUD / Sci-Fi FUI 主题与界面规格 | 已完成（UI 冒烟验证；0.7.1 离屏预览核对） | 按钮、输入框、下拉框、数字框、自绘复选框、列表、卡片和页面容器配色统一；0.5.0 起页标题、正文字号、普通/大号按钮规格和输入高度由 `UiTheme` 统一提供；0.7.0 起按钮为自绘 `UiButton`、窗口控制为 `UiWindowButton`；0.7.1 采用黑底霓虹青蓝、1px 切角卡片/按钮、角标与刻度、Bahnschrift/Consolas 技术字体、全局背景网格；占位遥测图表已移除，行内混合控件通过 `UiTheme.CenterFlowChildren`/`CenterRowControl` 垂直居中，普通按钮高度 32 并保留上下 margin；消息/确认/输入弹窗改为 `UiMessageBox` + `HudDialog` 的无边框 HUD 风格，启动确认框已移除；ListView 使用自绘 1px 分隔线、原生双缓冲和暗色滚动条；启用状态的输入框、下拉框和数字框文字为纯白色。 |
| 局域网目录广播/发现 | 已完成（协议测试与本机回环） | UDP 42618，LL1 的 Q/R/A/C/L/W 握手，12 位房间 ID 与查房码，同子网校验；不包含 IPv6/跨子网/离线支持。 |
| 局域网创建/加入 | 实验性 | 房主使用 RCON `server` 并广播，加入方使用 RCON `client` 直连房主 IPv4；需要在真实双机 BFV 环境验证。 |
| EAAC 临时重命名 | 已完成（单元测试与退出恢复实测） | `EAAntiCheat.GameServiceLauncher.exe` ↔ `.exe.bak`；启动前改名，注入成功后恢复；返回启动页、断开和关闭启动器时也尝试恢复。 |
| 启动 BFV + 注入 | 已完成，本机真实 BFV 端到端验证通过 | 确认后临时改名 EAAC，执行与原版一致的隐藏 `ShellExecuteA(open, bfv.exe, "", "", SW_HIDE)` 请求，等待 Steam/EA 官方链生成最终 BFV；每 200 ms 扫描所有 `bfv.exe`，检测到 `Extension.Twinkle.Codec.dll` 后调用远程线程 `LoadLibraryW` 注入 `Tonga.dll`；成功后恢复 EAAC。无害 `cmd.exe` 目标注入自测通过。 |
| 已有 TONGA 环境上的附加 | 已完成（代码） | 如果 Tonga.dll 状态未知但存在本地 RCON listener，跳过注入直接尝试认证；避免重复注入。 |
| `tonga://` 解析/打开 | 已完成 | 解析房号和最后的 `0/1` 位；按房号调用公共详情接口解析房间。0.6.1 起不提供处理程序注册，不读写系统关联。 |
| 单实例与参数转发 | 已完成 | 命名互斥体 + 当前用户命名管道，转发链接到已有窗口。 |
| 管理类命令 | 部分实现 | 新增“管理”页：`switchteam`（`m_Player`）、`banplayer`（`m_Player`）、`kickplayer`（`m_Player` + 可选 `m_ReasonText`）。需要手动输入玩家名称；没有在线玩家列表。`banlist`、举报/解除封禁等未实现。 |
| 地图轮换 | 部分实现 | 新增“地图轮换”页：按 `地图路径;模式;回合数` 行编辑，构造 `maprotation` 命令的 `m_Value`。字段按当前运行时命令结构实现。未在真实 TONGA 主机验证。 |
| ServerSettings 编辑 | 部分实现 | 新增“服务器设置”页：编辑 `ServerSettings.txt` 文本，发送 `serversettings` 的 `m_Value`；可重新读取/本地保存。未在真实 TONGA 主机验证。 |
| 插件/Mod 部署 | 未移植 | 不在本次路线 B 核心交付范围内。 |
| 界面语言 | 已完成 | 简体中文（默认）和 English；底部状态栏最右侧与设置页两个下拉框同步，切换即时生效；保存到启动器目录 `settings.json` 的 `language`（目录不可写时回退 `%LOCALAPPDATA%\TongaPilot`）。0.7.0 起切换不再重扫 BFV/重算 DLL 哈希，批量暂停布局并延迟隐藏页重排，保留地图/模式内部选择。 |
| 启动器数据位置 | 已完成（自动化测试覆盖迁移） | `settings.json`/`launcher.log` 默认位于启动器目录；不可写时回退 `%LOCALAPPDATA%\TongaPilot`；旧 `%LOCALAPPDATA%\TongaLan` 文件首次启动导入便携目录或新回退目录并保留备份。`Tonga.cfg`/`ServerSettings.txt` 仍由 TONGA 运行时使用，不迁移。 |
| 页面/功能模块化 | 已完成（0.8.0） | 功能页为独立 `AppPage` 模块，按 `Pages/Online`、`Pages/Lan`、`Pages/Tools` 组织；在线与局域网页面无直接引用；页面契约与协同约定见 [架构与协同开发](../架构与协同开发.md)。 |

## 3. 架构和关键文件

### 3.1 核心库 `TongaPilot.Core`

- [AppPaths.cs](../../src/TongaPilot.Core/AppPaths.cs)：`%APPDATA%\TONGA`、TONGA 配置/日志/ServerSettings、启动器目录（可写时）或回退的 `%LOCALAPPDATA%\TongaPilot`、启动器设置/日志路径、启动器目录 `Tonga.dll` 与 `%APPDATA%\TONGA\Tonga.dll` 两个默认 DLL 路径及解析优先级。
- [LauncherDataMigration.cs](../../src/TongaPilot.Core/LauncherDataMigration.cs)：在当前数据目录不是旧目录时，从旧 `%LOCALAPPDATA%\TongaLan` 导入缺失的 `settings.json` / `launcher.log` / `launcher.log.old` 到便携目录或新回退目录；不覆盖已有文件，不移动 TONGA 数据。
- [TongaConfig.cs](../../src/TongaPilot.Core/TongaConfig.cs)：原 `Tonga.cfg` JSON 视图；保留未知字段；生成并保存缺失 RCON 密码。
- [LauncherSettings.cs](../../src/TongaPilot.Core/LauncherSettings.cs)：启动器本地设置（路径、端口、自动刷新、主机地图/模式、UseProxy 默认值、界面语言，以及 Tonga.dll 路径是否由用户显式选择的 `TongaDllPathExplicit`）。
- [LauncherLocalization.cs](../../src/TongaPilot.Core/LauncherLocalization.cs)、[en-US.json](../../src/TongaPilot.Core/Localization/en-US.json)：界面语言规范化（`zh-CN` / `en-US`）、内嵌英文字典、源文案查找和格式化回退。0.8.0 起还会合并 `en-US.lan.json` / `en-US.online.json` 等功能叠加词典资源。
- [ServerSettingsStore.cs](../../src/TongaPilot.Core/ServerSettingsStore.cs)：`ServerSettings.txt` 的 UTF-8（无 BOM）读写；文件不存在时返回 null。
- [RotationText.cs](../../src/TongaPilot.Core/RotationText.cs)：`maprotation` 的 `m_Value` 文本解析/规范化；返回结构化错误（空输入/无效行号），由页面映射为本地化文案。
- [ServerInfo.cs](../../src/TongaPilot.Core/ServerInfo.cs)、[TongaApiClient.cs](../../src/TongaPilot.Core/TongaApiClient.cs)：公共 API 分页和详情请求。
- [RconCommands.cs](../../src/TongaPilot.Core/RconCommands.cs)：认证、加入、主机、更新、重启、控制台、管理、地图轮换及服务器设置命令构建；所有标量序列化为 JSON 字符串。
- [RconFraming.cs](../../src/TongaPilot.Core/RconFraming.cs)：4 字节小端长度前缀（含结尾 NUL）与 JSON 解析。
- [RconClient.cs](../../src/TongaPilot.Core/RconClient.cs)：TCP 连接、认证、greeting、事件、后台读循环、10 秒 keepalive、断开清理。
- [TongaLogReader.cs](../../src/TongaPilot.Core/TongaLogReader.cs)：读取最近 TONGA 日志、控制端口、运行时生成的 RCON 密码。
- [BfvLocator.cs](../../src/TongaPilot.Core/BfvLocator.cs)、[BfvProcessLauncher.cs](../../src/TongaPilot.Core/BfvProcessLauncher.cs)：路径发现、与 TONGA 一致的隐藏 `ShellExecuteA(open, bfv.exe, "", "", SW_HIDE)` 启动请求、全部 `bfv.exe` 进程枚举、`Tonga.dll` 模块三态检测与 `Extension.Twinkle.Codec.dll` 组合探测、任意模块存在性检测、进程映像路径读取和 EAAC 进程检测。
- [PendingLaunchRequest.cs](../../src/TongaPilot.Core/PendingLaunchRequest.cs)：记录最近一次 Steam/EA 启动请求时间，提供 3 分钟复用窗口判定和清理；只控制是否再次发出启动请求，不是等待超时。
- [EaacBypass.cs](../../src/TongaPilot.Core/EaacBypass.cs)：按 TONGA 逻辑临时在 `EAAntiCheat.GameServiceLauncher.exe` 与 `.exe.bak` 之间改名；处理已禁用、未安装、冲突和错误结果。
- [DllInjector.cs](../../src/TongaPilot.Core/DllInjector.cs)：`OpenProcess` + `VirtualAllocEx` + `WriteProcessMemory` + `CreateRemoteThread(LoadLibraryW)`；EAAC 文件预处理由启动器负责。
- [TcpListenerTable.cs](../../src/TongaPilot.Core/TcpListenerTable.cs)：`GetExtendedTcpTable` 查询 BFV 的 IPv4 LISTEN 端口。
- [TongaUri.cs](../../src/TongaPilot.Core/TongaUri.cs)：`tonga://<房号>/<0|1>` 链接解析与格式化；0.6.1 起不再包含 per-user 注册表关联功能。
- [SingleInstanceGuard.cs](../../src/TongaPilot.Core/SingleInstanceGuard.cs)：互斥体 + 命名管道，第二实例转发命令行。
- [LauncherLog.cs](../../src/TongaPilot.Core/LauncherLog.cs)：带时间戳的本地日志，不记录密码或原始 RCON 帧。

### 3.2 UI 项目 `TongaPilot.App`

- [Program.cs](../../src/TongaPilot.App/Program.cs)：入口、旧启动器数据导入、单实例、UI 冒烟测试参数；设置页冒烟参数在窗口显示后切换。
- [MainForm.cs](../../src/TongaPilot.App/MainForm.cs)：主窗口、页面容器、底部状态栏（最右侧语言选择器）、状态文案缓存、单实例事件、日志与生命周期；实现 `ILauncherHost` 并持有 `AppPageRegistry`。
- [MainForm.Chrome.cs](../../src/TongaPilot.App/MainForm.Chrome.cs)：无边框透明 HUD 指令轨、内部窗口按钮、拖动/边缘缩放、上下文导航和窗口状态刷新。
- [MainForm.Start.cs](../../src/TongaPilot.App/MainForm.Start.cs)：启动页、启动按钮与状态（含“继续等待”和 BFV 已运行时的尝试连接提示）、功能页的插入/移除（通过页面注册表）、返回启动页、EAAC 恢复和启动页状态。
- [MainForm.Runtime.cs](../../src/TongaPilot.App/MainForm.Runtime.cs)：启动/附加、取消等待后的启动请求复用、三阶段进度与心跳日志、EAAC 准备、按 TONGA 时机轮询并注入、RCON 密码准备、端口发现、远端控制连接。
- [MainForm.Settings.cs](../../src/TongaPilot.App/MainForm.Settings.cs)：路径、RCON、界面语言选择与耗时日志、Tonga.dll 哈希缓存、诊断、打开启动器目录、边界说明。
- [AppPage.cs](../../src/TongaPilot.App/AppPage.cs)：功能页契约；页面拥有自己的控件/状态，并实现激活、门禁、语言、设置和释放生命周期。
- [AppPageRegistry.cs](../../src/TongaPilot.App/AppPageRegistry.cs)：页面列表、按 id 查找、选中页激活/去激活、门禁通知、语言/设置/DPI 遍历和释放。
- [PageCatalog.cs](../../src/TongaPilot.App/PageCatalog.cs)：唯一的页面组装入口；`MainForm.BuildUi` 不再枚举具体功能页。
- [ILauncherHost.cs](../../src/TongaPilot.App/ILauncherHost.cs)：页面共享的最小外壳接口（路径/配置/设置/日志/API/生命周期、运行时连接、导航、地图模式建议、目录状态、UI 根）。
- [PageIds.cs](../../src/TongaPilot.App/PageIds.cs)、[PageContracts.cs](../../src/TongaPilot.App/PageContracts.cs)：稳定页面 id 与链接/目录控制器接口、语言状态记录。
- [UiFactory.cs](../../src/TongaPilot.App/UiFactory.cs)：页面共用的按钮/数字框/表格行工厂。
- [MapModeOptions.cs](../../src/TongaPilot.App/MapModeOptions.cs)：在线目录与 Host/LAN 页面之间的中立地图/模式建议事件中心；在线与 LAN 无直接引用。
- [DirectoryStatus.cs](../../src/TongaPilot.App/DirectoryStatus.cs)：在线目录状态的显示中立快照，供在线页和诊断共用。
- [MainMenuPage.cs](../../src/TongaPilot.App/Pages/MainMenuPage.cs)：解锁后的主菜单、2×2 命令甲板和右侧“更多工具”纵向工具栏。
- [OnlineHostPage.cs](../../src/TongaPilot.App/Pages/Online/OnlineHostPage.cs)：在线房间设置、server/updateserver/restartround。
- [OnlineServersPage.cs](../../src/TongaPilot.App/Pages/Online/OnlineServersPage.cs)：在线房间列表、目录刷新、筛选、加入/旁观、链接、自动刷新。
- [LanHostPage.cs](../../src/TongaPilot.App/Pages/Lan/LanHostPage.cs)、[LanBrowsePage.cs](../../src/TongaPilot.App/Pages/Lan/LanBrowsePage.cs)、[LanAdapterItem.cs](../../src/TongaPilot.App/Pages/Lan/LanAdapterItem.cs)：局域网房间设置/广播与局域网房间发现/加入；不引用在线页面。
- [RotationPage.cs](../../src/TongaPilot.App/Pages/Tools/RotationPage.cs)：地图轮换文本编辑、`RotationText` 校验和 `maprotation` 发送。
- [ServerSettingsPage.cs](../../src/TongaPilot.App/Pages/Tools/ServerSettingsPage.cs)：`ServerSettingsStore` 载入/保存及 `serversettings` 发送。
- [ConsolePage.cs](../../src/TongaPilot.App/Pages/Tools/ConsolePage.cs)：日志/RCON 摘要输出和 `consolecmd`；自行订阅 `LauncherLog.LineWritten`。
- [AdminPage.cs](../../src/TongaPilot.App/Pages/Tools/AdminPage.cs)：管理页；`switchteam`、`banplayer`、`kickplayer` 的玩家名称输入与确认。
- [HostSettingsEditor.cs](../../src/TongaPilot.App/HostSettingsEditor.cs)：在线和局域网房间各自持有的参数编辑控件组、地图/模式选项和显示名/内部值提示；不持有跨页面状态。
- [MapCatalog.cs](../../src/TongaPilot.App/MapCatalog.cs)：BFV 地图/模式内部值与官方中文/英文显示名映射，可编辑项解析和轮换值解析。
- [Loc.cs](../../src/TongaPilot.App/Loc.cs)：动态文案的 `T` / `F` 本地化入口。
- [UiLocalization.cs](../../src/TongaPilot.App/UiLocalization.cs)：基于 `Control.Tag` 的静态控件文案和占位符翻译；输入框和 ComboBox 用户内容不参与翻译；提供批量布局暂停/恢复和隐藏页补布局。
- [UiButton.cs](../../src/TongaPilot.App/UiButton.cs)：0.7.1 切角 HUD 自绘按钮及主/次/危险变体、悬停辉光与焦点态。
- [UiWindowButton.cs](../../src/TongaPilot.App/UiWindowButton.cs)：HUD 指令轨内部最小化/最大化/还原/关闭按钮。
- [HudWidgets.cs](../../src/TongaPilot.App/HudWidgets.cs)：切角/角标/边缘刻度几何与 HUD 分隔线。
- [UiPrompt.cs](../../src/TongaPilot.App/UiPrompt.cs)：HUD 样式的密码/文本输入与信息弹窗。
- [HudDialog.cs](../../src/TongaPilot.App/HudDialog.cs)：无边框 HUD 自定义标题区、拖动、关闭按钮和内容容器。
- [UiMessageBox.cs](../../src/TongaPilot.App/UiMessageBox.cs)：替代原生 `MessageBox.Show` 的 HUD 确认/提示/错误弹窗。
- [LauncherBackdrop.cs](../../src/TongaPilot.App/LauncherBackdrop.cs)：全局背景图解码、铺满裁剪、蓝黑暗角、HUD 网格/扫描线/角标/刻度/准星、按窗口尺寸缓存和可复用拉伸预览缓存；最终缓存可由后台线程生成后发布。
- [LauncherTabControl.cs](../../src/TongaPilot.App/LauncherTabControl.cs)：页面容器；0.7.0 起 `ShowTabStrip=false`，保留页面生命周期和门禁但不绘制页签。
- [LauncherCardPanel.cs](../../src/TongaPilot.App/LauncherCardPanel.cs)：功能页的半透明 HUD 内容板；1px 切角边框、亮色角标、边缘刻度，内部可滚动。
- [UiTheme.cs](../../src/TongaPilot.App/UiTheme.cs)：HUD / Sci-Fi FUI 配色、字号层级（含 `TechFont`/`TechBoldFont`）、按钮规格、输入高度、按钮状态、输入/列表/卡片样式和页面包装；0.7.1 起统一处理切角主题下的语义色保留；0.13.1 起提供逐控件双缓冲开关。
- [UiCheckBox.cs](../../src/TongaPilot.App/UiCheckBox.cs)：使用启动器配色的自绘复选框。
- 局域网 Core 文件：`LanNetworkAdapter.cs`、`LanProtocol.cs`、`LanDirectoryHost.cs`、`LanDirectoryBrowser.cs`（UDP 42618 的网卡、协议、主机与发现器）。
- `Assets/launcher-background.png`：内嵌的启动器全窗口背景图（嵌入资源名 `TongaPilot.LauncherBackground.png`）。

**页面/功能模块化（0.8.0）**：

- `MainForm` 不再包含功能页的控件字段和构建方法，只保留外壳、启动页/门禁、运行时连接、设置与诊断页和 HUD 指令轨；窗口、服务组装和 `ILauncherHost` 实现集中在 `MainForm.cs`。
- 功能页（主菜单、在线设置/列表、局域网设置/列表、地图轮换、服务器设置、控制台、管理）拆为独立 `AppPage` 子类，位于 `src/TongaPilot.App/Pages/`；控件、集合、定时器和目录浏览器/广播器都是页面自身字段。
- `PageCatalog.Create` 是唯一页面组装入口；`AppPageRegistry` 负责页面查找、选中页激活/去激活、功能门禁通知、语言刷新、设置读写、DPI 变化和释放；`MainForm.SetFeatureUi` / `ApplyLanguage` / 设置保存均遍历注册表，不手写页面列表。
- 页面共享能力通过 `ILauncherHost`（路径、配置、启动器设置、日志、API、生命周期、`EnsureRuntimeAsync`/`SendRconAsync`、导航、`MapModeOptions`、`DirectoryStatus`、`UiRoot`）提供；页面之间只通过 `Host.Navigate(PageIds.Xxx)` 跳转。
- 在线与局域网模式完全分离：`Pages/Online/*` 不引用 LAN 类型，`Pages/Lan/*` 不引用在线页面、`TongaApiClient` 或 `TongaUri`。在线目录得到的可选地图/模式通过中立的 `MapModeOptions` 事件中心发布，在线 Host 与 LAN Host 各自订阅；共享的 `HostSettingsEditor` 仅是纯控件组。
- 语言切换时，外壳暂停布局并调用 `UiLocalization.Apply`，各页面通过 `RefreshLanguage` / `CaptureLanguageState` / `RestoreLanguageState` 维护自己的动态文本和地图/模式内部值；实现细节见 [架构与协同开发](../架构与协同开发.md)。
- 英文基础词典为 `en-US.json`，功能区叠加词典为 `en-US.lan.json` 和 `en-US.online.json`；`LauncherLocalization` 合并全部 `TongaPilot.Core.Localization.en-US*.json` 资源。
- `ServerSettingsStore`（文件读写）和 `RotationText`（轮换文本解析）下沉 `Core`，离线测试从 23 项增加到 25 项。

**界面与背景（0.7.1 HUD 重构）**：

- 主窗口在 `OnPaintBackground` 中绘制统一的全局背景，HUD 指令轨、页面容器和底部状态栏都以透明方式透出同一张缓存背景；0.7.1 在背景图上缓存叠加网格、扫描线、角标、右缘刻度与准星，移除标题栏/品牌区后背景仍贯穿整窗。
- 使用自绘 `LauncherTabControl` 替代原生 `TabControl`，保留原有 `TabPages` / `SelectedTab` / `SelectedIndex` 语义，启动页/功能页门禁和页面增删逻辑不变；0.7.0 起页签栏隐藏（`ShowTabStrip=false`），容器仅承担页面管理，导航全部由按钮完成。
- 启动页以外的页面套半透明 HUD 内容板（切角、1px 青蓝边框、亮色角标、边缘刻度）；启动页自身使用居中的单张 HUD 卡，主菜单右侧使用纵向工具栏卡。卡片内部使用自动滚动，避免长页面内容被裁剪。按钮、输入框、下拉框、数字框、自绘复选框、列表和卡片统一为近黑蓝/霓虹青主题；启用状态的输入/下拉/数字框文字为纯白色。0.9.4 起数字输入改用自绘 `UiNumericUpDown`，输入框改用自绘切角 `UiTextBox`（内部保留无边框原生 EDIT、cue banner 与滚动）；多行文本框、页面/卡片、ListView 与下拉列表滚动条使用深色系统主题，ListView 网格改为自绘 1px 分隔线。
- 背景图在 `OnLoad` 后按最终 DPI 客户区尺寸完成解码和首次缓存；0.13.1 起不再启用 `WS_EX_COMPOSITED`，主窗口和页面/容器通过 `UiTheme.EnableDoubleBuffering` 使用逐控件双缓冲，并去掉 `Shown` 后重复的状态刷新。背景绘制只复制 `Graphics.VisibleClipBounds` 对应的缓存脏区；实时拉伸时先复用旧缓存的低开销预览（同尺寸只生成一次并复用缓冲区），停止拖动或程序化尺寸变化后由 `MainForm.Chrome` 节流并在后台生成最终缓存，渲染失败不会无限重试。页面切换仍显式使新页面整棵子树失效，功能页解锁/锁定批量暂停布局并整窗失效。0.8.2 曾为消除透明页面切换的逐控件中间帧而保留 `WS_EX_COMPOSITED`；0.13.1 实测该样式在 144 DPI 拉伸时逐帧重绘所有子窗口，平均响应远差于逐控件双缓冲，因此改为在补齐逐控件双缓冲后移除整窗合成。
- 0.5.0 起各页面统一使用 `PageTitleFont`，设置页/管理页/轮换/服务器设置/控制台都补齐了同级页标题；普通按钮统一使用 `StyleStandardButton`（相同字号、内边距、最小高度），启动页主按钮和主菜单入口统一使用大号样式。标签列改为自动宽度、主菜单说明行改为自动高度，修复了 150% DPI 下标签换行和说明文字被裁切的问题。
- 0.7.0 起页签栏隐藏：启动页“设置与诊断”、主菜单四个主按钮和“更多工具”、页面顶部返回按钮共同代替页签；主窗口改用无边框自绘标题栏和内部窗口按钮，并按当前 DPI 计算拖动/缩放命中。语言选择器固定在状态栏最右侧，目录状态移到在线房间列表页工具栏；主机、LAN 和轮换下拉框使用 `MapCatalog` 的官方双语显示名，内部发送值不变。语言切换通过 `UiLocalization.SuspendLayoutTree`/`ResumeLayoutTree` 批量暂停布局、只立即重排当前页，隐藏页在首次显示时由 `PerformLayoutTree` 补布局。
- 0.7.1 起传统标题栏/品牌标题区移除，顶部只保留透明 HUD 指令轨（上下文导航按钮与内部窗控），拖动/双击最大化/边缘缩放和 PerMonitorV2 DPI 行为保持不变。启动页改为居中的单张 HUD 启动卡；主菜单改为左侧 2×2 命令甲板 + 右侧“更多工具”纵向工具栏。先前仅作版式占位的遥测图表（柱状/雷达/波形）已移除，实时状态仍由原有状态文案和服务器/RCON 状态字段提供；未添加绕过启动/RCON 门禁的入口。

### 3.3 关键流程

**启动/附加**（0.3.1–0.3.2）：

1. 首先查找运行中的 `bfv.exe`；同时检测 `EAAntiCheat*` 进程。启动页此时只显示“启动游戏”和“设置与诊断”，功能页没有加入 TabControl。
2. 如果 BFV 已在运行：
   - `Tonga.dll=Loaded`：跳过注入，准备本地 RCON。
   - `Tonga.dll=Unknown` 且已有本地控制 listener：跳过注入，直接尝试 RCON；找不到 listener 时提示先退出 BFV。
   - `Tonga.dll=NotLoaded` 且 EAAC 进程存在：提示先完全退出 BFV；当前进程无法补救启动前 EAAC 处理。
   - `Tonga.dll=NotLoaded` 且没有 EAAC：对已运行进程尝试注入（少见情况）。
3. 如果没有 BFV：
   - 使用设置/自动发现/文件选择确定 `bfv.exe`，再解析 `Tonga.dll` 路径；0.7.1 起不再显示启动确认框。
   - 用 `EaacBypass.Disable` 把 `EAAntiCheat.GameServiceLauncher.exe` 改名为 `.exe.bak`。如果改名失败，显示 TONGA 风格的错误并中止，不会继续启动。
   - 执行与原版 TONGA 相同的 `ShellExecuteA(0, "open", bfv.exe, "", "", SW_HIDE)` 请求：无参数、空工作目录、隐藏被直接拉起的 `bfv.exe`。该隐藏进程只负责把启动交给 Steam/EA 的官方链，最终游戏窗口由平台创建。
   - 启动请求成功后立即扫描**所有** `bfv.exe`，每 200 ms 检查一次 `Extension.Twinkle.Codec.dll`（或发现 `Tonga.dll` 已加载）。检测到 Twinkle 后立即调用远程线程 `LoadLibraryW` 注入 `Tonga.dll`；注入失败每 500 ms 重试，不依赖单个初始进程。TONGA 的启动链可异步耗时数十秒到约两分钟。
   - 等待不设置固定总超时；等待期间可点击“取消等待”，取消、关闭启动器或返回时会恢复 EAAC 并停止等待。
   - 注入成功后立即调用 `EaacBypass.Restore` 把 `.exe.bak` 改回 `.exe`；随后连接本地 RCON。
4. 如配置没有 `rcon_pass`：
   - 准备启动时生成 16 位随机密码并写入 `Tonga.cfg`；
   - 已运行的实例优先从最近日志的 `No RCON password is configured. Generated password: "..."` 恢复。
5. 从配置 `lanip`、日志中的 `Remote control is listening on port`、BFV TCP listener 交集里发现端口；或使用设置中手动端口。
6. 连接 `127.0.0.1:<port>` 并认证；成功后开始 10 秒 keepalive。
7. 认证成功后调用 `SetFeatureUi(true)`：移除“启动”页，插入主菜单、在线房间设置/列表、局域网房间设置/列表、地图轮换、服务器设置、控制台、管理和设置页；默认选中“主菜单”，并自动刷新服务器目录。
8. 失败时显示明确的失败阶段（启动/注入/端口/认证），不自动重试认证。顶部“返回启动页”、设置页断开和 RCON 丢失会隐藏功能页并重新锁定；手动返回和退出会尝试恢复 EAAC。启动器不会自动关闭 BFV。

**UI 对齐补充**：原启动器的首页先显示 `START TONGA` / `HOST SERVER`，点击 `START TONGA` 后才进入带 `START GAME` 的欢迎页；本实现把启动动作合并为一个“启动游戏”按钮，以避免在启动前露出任何功能入口。解锁门槛和 EAAC 时序保留。详见第 11 节。

**局域网模式（0.4.0）**：

1. 房主在“局域网房间设置”选择私有 IPv4 网卡和房间参数。启动时先建立 LL1 UDP 42618 目录主机，再通过本地 RCON 发送 `server` 命令。
2. 加入方在“局域网房间列表”选择同子网网卡开始发现，或输入主机 IPv4 / `LL1/<IP>/<房间ID>` 查房码定向查询。浏览器执行 Q→R→A→C 握手后显示房间列表。
3. 加入时使用本地 RCON `client` 直连房主的私有 IPv4 和默认游戏端口 25200；当前实现对列表中的可直连房间启用按钮。
4. 离开页面、锁回启动页、RCON 断开、BFV 退出、关闭启动器或代理开启时不会继续广播/发现。广播/发现使用 2 秒/500 毫秒级 UI 定时器，并在离开页面或锁定时停止。
5. 发现列表仅在房间集合或显示字段变化时重建行；仅 `LastSeenUtc` 变化时原地更新“最后发现”秒数，不整表清空重建。
6. 0.4.0 的直接 RCON 路径在 0.10.0 被运行时 LAN 补丁取代：启动器仍使用 LL1 发现和 RCON `client`/`server`，但会额外写 `%APPDATA%\TONGA\lan-mode.bin`，由随附 `Tonga.dll` 的 worker 桩读取并跳过 Rendezvous。没有实现 Longa 工具中的 TUN/路由或私有中继；真实双机 BFV 效果仍待验证。

**加入**：

```json
{
  "command": "client",
  "m_Ip": "<房间 IP>",
  "m_Port": "<端口，十进制字符串>",
  "m_IsSpectator": "0",
  "m_Password": "<加入密码，可为空>"
}
```

**主机启动**：

```json
{
  "command": "server",
  "m_ServerName": "<名称>",
  "m_Level": "<Levels/MP/...>",
  "m_Mode": "Conquest0",
  "m_MaxClientCount": "64",
  "m_TicketCountScale": "199",
  "m_RoundTimeLimit": "100",
  "m_IsSpectator": "0",
  "m_UseProxy": "0",
  "m_Tickrate": "1",
  "m_DisablePreRound": "0",
  "m_Password": "<加入密码，可为空>"
}
```

**运行中更新**（原启动器 `updateserver` 字段）：

```json
{
  "command": "updateserver",
  "m_ServerName": "<名称>",
  "m_MaxClientCount": "64",
  "m_TicketCountScale": "199",
  "m_RoundTimeLimit": "100",
  "m_DisablePreRound": "0",
  "m_Password": "<加入密码，可为空>"
}
```

**控制台**：`{"command":"consolecmd","m_Value":"<命令>"}`。  
**重启回合**：`{"command":"restartround"}`。  
**保持连接**：`{"command":"keepalive"}`（客户端每 10 秒发送）。

**管理命令**（0.2.1 新增；“管理”页，需要输入玩家名称）：

```json
{"command":"switchteam","m_Player":"<玩家名称>"}
{"command":"banplayer","m_Player":"<玩家名称>"}
{"command":"kickplayer","m_Player":"<玩家名称>","m_ReasonText":"<可选原因>"}
```

- `switchteam` 与 `banplayer` 的字段按当前运行时命令结构实现（只含 `m_Player`）。
- `kickplayer` 和 `m_ReasonText` 在运行时中存在对应字段；该命令没有在原启动器当前构建器中找到，属于本实现依据运行时字段补充的功能。
- 以上管理命令尚未在真实 TONGA 主机上实际执行验证；当前 UI 不抓取在线玩家列表，需要手动输入名称。

**地图轮换 / 服务器设置**（0.2.1 新增，作为文本命令发送）：

```json
{"command":"maprotation","m_Value":"Levels/MP/MP_Arras/MP_Arras;Conquest0;3\n"}
{"command":"serversettings","m_Value":"SyncedBFSettings.RoundTimeLimit 101\n"}
```

- 地图轮换命令：`command` 为 `maprotation`，`m_Value` 为逐条 `地图;模式;回合数` 以换行连接；本实现按此构造。
- 服务器设置命令：`command` 为 `serversettings`，`m_Value` 为用户/文件文本；本实现从 `%APPDATA%\TONGA\ServerSettings.txt` 载入并发送。
- 这两个功能都未在真实 TONGA 主机上验证应用效果；发送前需要用户确认。

## 4. 本地控制协议结论

### 4.1 帧格式

- 客户端发送：4 字节小端 32 位长度 + JSON 字节；长度包含末尾 `\0`。
- 服务器回复同样使用 4 字节小端长度 + JSON 字节；结尾可有 NUL。实现同时兼容带/不带 NUL 的负载。
- 本启动器对每条回复去除结尾 NUL 后按 JSON 对象解析。

### 4.2 认证

```json
{"command":"authenticate","m_Password":"<64位小写十六进制>"}
```

- 密码串 = `rcon_pass` + `w1@f._KDSFXV`，然后 SHA-256；按 UTF-8 字节计算，输出小写十六进制。
- 字段名是 **`m_Password`**。旧接口文档中的 `password` 字段不再使用；以实现和测试为准。
- 认证失败回复包含 `{"command":"autherror",...}`；本启动器不会自动重试错误密码。
- 成功认证后服务器发送三个 JSON 对象（状态、地图轮换、服务器设置）；本启动器把第一个非 `autherror` 消息视为认证成功，并把后续消息记录下来。

### 4.3 标量值全部是 JSON 字符串

- 命令中的整数和布尔标志必须序列化为 JSON 字符串。
- 布尔值使用 `"0"` / `"1"`，例如 `m_IsSpectator`、`m_UseProxy`。
- 下列字段均为字符串：`m_Port`、`m_MaxClientCount`、`m_TicketCountScale`、`m_RoundTimeLimit`、`m_IsSpectator`、`m_UseProxy`、`m_Tickrate`、`m_DisablePreRound`。

### 4.4 主机命令字段和密码字段

- `server` 命令字段为：`m_ServerName`、`m_Level`、`m_Mode`、`m_MaxClientCount`、`m_TicketCountScale`、`m_RoundTimeLimit`、`m_IsSpectator`、`m_UseProxy`、`m_Tickrate`、`m_DisablePreRound`、`m_Password`。
- `server` 命令使用 **`m_Password`** 作为主机加入密码；不使用 `m_ServerPassword`。本实现按此发送。
- 当前 BFV Tonga-Admin-V9 **没有可用的 `lanclient` 命令**；`m_Key` / `m_IV` 是 BF1/MARNE 的 LAN 客户端思路。0.10.0 的 BFV LAN 模式由运行时补丁读取 `lan-mode.bin` 并设置会话字段，启动器仍发送原有 `client` / `server` 命令。
- 运行时还存在 `maprotation`、`serversettings`、`dedicated` 等命令；本实现未提供完整 UI。`switchteam`、`banplayer`、`kickplayer` 已在本版本的管理页中部分实现。

### 4.5 本地控制端口

- `Tonga.cfg` 的 `rcon_port` 不是本地控制端口；本地控制端口通常出现在 `lanip` 的末尾，并与最近的 TONGA 日志和 BFV 的 TCP listener 一致。
- 本启动器优先使用日志中的 `Remote control is listening on port N`，再使用 `lanip` 端口，再回退到 BFV 唯一 LISTEN 端口。也可在设置中手动指定。
- 不要把 `rcon_port` 当作本地控制端口；它可能是其他用途或遗留配置。

## 5. 与现有联机工具的关系

- **LongaLocal 1.2**：其校验包含原启动器 SHA-256 和 `tonga://` 关联命令行格式。0.6.1 起本启动器不再提供注册入口，也不修改系统关联，因此不会替换原有的 `tonga://` 处理程序。
- **LongaLocal / Longa BFV / Friends**：它们使用 `tonga://<id>/0`。LongaLocal 的私有 UDP/中继/TUN 代码和 Friends 的房间交换协议不属于本实现，也未复用。若系统关联另行指向本启动器，Friends 等外部工具可以通过链接启动本启动器，并由本启动器通过官方 API 解析房间；本启动器自身不修改该关联。
- 公开链接格式按 `tonga://<房号>/0` 使用；启动器还把最后一位 `1` 当作旁观标志。若未来官方运行时对最后一位有不同含义，该部分应按协议更新。`tonga://` 解析依赖官方房间详情接口，离线/未公开房间无法解析。

## 6. 配置与数据

- 启动器不修改原 `TongaLauncher.exe` 或运行时文件，也不读写系统的 `tonga://` 注册表关联；随附 `Tonga.dll` 是维护者通过补丁源码构建的发布资产，启动器只复制/注入它。BFV 目录中的 `EAAntiCheat.GameServiceLauncher.exe` 会在启动游戏时按 TONGA 方式临时改名，并在注入成功、返回启动页或退出启动器时恢复；不修改其内容。
- 若上次运行在 BFV 已打开时异常结束，BFV 目录可能留下 `EAAntiCheat.GameServiceLauncher.exe.bak`。下次正常退出启动器时也会尝试恢复。若 `.exe` 和 `.bak` 同时存在，恢复操作按 TONGA 的 `rename` 语义不覆盖活动文件，而是报冲突并保留两者。
- 原配置文件读取时保留未知字段。0.15.0 起主机页和房间控制页不再写回 `Tonga.cfg` 主机字段；`Tonga.cfg` 只保留 RCON 凭据窄写入（保留其余未知字段）。原版主机默认值只在设置页显式导入，且不导入加入密码或 RCON 密码。
- `rcon_port` 字段保留但不用于本地控制端口推断。
- 启动器自己的 `launcher.log` 默认位于 `%LOCALAPPDATA%\TongaPilot\logs\launcher.log`，只记录时间戳、动作和错误信息；不记录 RCON 密码、完整认证帧或完整 JSON 负载。
- 启动器 `settings.json` 位于 `%LOCALAPPDATA%\TongaPilot\settings.json`，包含 `language` 字段（`zh-CN` / `en-US`），默认 `zh-CN`。房间默认值位于 `profiles\room.json`，31 项可编辑服务器规则位于 `profiles\server-settings.json`（官方未实现项仅界面展示）；界面语言不写入 `Tonga.cfg`，不影响 TONGA 运行时自身的语言设置。
- 首次启动时 `LauncherDataMigration` 从旧程序目录和 `%LOCALAPPDATA%\TongaLan` 复制缺失的 `settings.json`、`launcher.log`、`launcher.log.old` 到新目录；旧 `settings.json` 的 map/mode/UseProxy 迁移到房间 profile。不覆盖已有文件，旧文件保留作为备份且不再读取。测试覆盖导入、保留旧文件、不覆盖已有文件、默认 LocalAppData 路径和不复制运行时文件。
- `Tonga.cfg`、`logs\*-TONGA.log`、`ServerSettings.txt`、`Profiles`、`api-identity.pem` 仍由 TONGA 运行时固定在 `%APPDATA%\TONGA` 读写；移动它们会破坏运行时配置、身份和日志/密码发现，因此启动器不迁移这些文件。设置页分别显示 TONGA 配置、启动器设置/日志、房间默认值和规则 profile 的实际路径。
- 测试和离线编译只验证启动器自己的路径迁移与配置读写；不验证运行时内部是否还会读取 `Tonga.cfg` 的主机字段或如何接收 RCON 密码。`rcon_pass` 的更新仍需在真实 BFV/TONGA 启动链中验证。
- 0.6.0 起 `runtime/Tonga.dll` 是仓库中的静态发行资产，构建时复制到 `TongaPilotLauncher.exe` 同目录，`dotnet publish` 会将其复制到两个发布目录。默认查找顺序为：手动指定路径（`tongaDllPathExplicit=true`）> 启动器目录 `Tonga.dll` > `%APPDATA%\TONGA\Tonga.dll`。旧版本自动保存的 AppData 路径会在启动器目录副本存在时迁移；手动选择的路径保持优先。发布文件不会包含 `settings.json`/`launcher.log`，它们在首次运行时生成。
- `api-identity.pem`、`Tonga.bk`、`Profiles`、`crashdumps` 和运行时日志保留在 `%APPDATA%\TONGA`，不随启动器打包；`Tonga.dll` 本身不会被启动器修改或自动更新。
- 手动修改 RCON 密码写入 `Tonga.cfg` 后，只有重新启动 BFV/TONGA 才会在运行时生效。UI 有相应警告。

## 7. UI 说明

**启动页与门禁（0.3.1–0.3.2，0.7.0 更新导航，0.7.1 HUD 重构）**

- 启动时只添加“启动”和“设置与诊断”两个页面。主菜单、在线房间设置/列表、局域网房间设置/列表、地图轮换、服务器设置、控制台、管理和设置页对象在构造时已经创建，但在功能解锁前不在 TabControl 中。0.7.0 起 TabControl 的页签栏不绘制，页面只通过按钮切换；功能门禁未变。
- 0.7.1 “启动”页为居中的单张 HUD 卡：显示 `// TONGA-PILOT // LAUNCH TERMINAL`、`TONGA-PILOT` 标题、产品副标题、一句引导、启动游戏/设置与诊断/取消等待按钮、STATUS 状态卡和 RCON/LAN/RUNTIME 技术标记；先前右侧的装饰性遥测图表已移除。旧的长篇说明和路径块仍只在设置页或帮助弹窗。
- 0.4.0 起“启动”页右下角和“设置与诊断”提供 `语言` 下拉框（简体中文 / English，默认简体中文）；0.5.0 移到状态栏；0.7.0 固定在状态栏最右侧，目录状态移到在线房间列表页工具栏。切换时 `MainForm.ApplyLanguage()` 保留地图/LAN/轮换内部选择，批量暂停布局，只立即重排当前页和窗口框架，隐藏页在再次显示时补布局；不重建窗口，不丢失 RCON 连接或未保存输入，选择立即保存到启动器 `settings.json`，不修改 `Tonga.cfg`。主机/LAN/轮换地图和模式下拉框显示 BFV 官方双语名，内部发送值保持不变。0.9.2 起所有下拉选择器（语言、网卡、地图/模式、地图轮换）统一为 `HudComboBox`，切角之外透明并与页面背景融合，字段与下拉列表文字保留内部边距。
- 0.7.1 主窗口为无边框 HUD 框架，不再显示传统标题栏或品牌标题区；透明 HUD 指令轨右侧显示最小化/最大化（还原）/关闭，左侧按状态显示导航；指令轨空白区可拖动、双击最大化，窗口边缘 6px 可缩放；最大化限制在当前屏幕工作区。
- 顶部的“返回启动页”在设置页和功能页显示，未解锁时只切换页面，解锁后断开 RCON、恢复 EAAC；0.9.1 起“打开 TONGA 链接…”和“刷新目录”不再出现在顶部指令轨，只保留在在线房间列表页工具栏。`返回主菜单` 只在已解锁且非主菜单时显示。设置页的“连接 / 重新连接”和“断开 RCON”按钮初始禁用。
- 启动成功后，插入功能页并默认选中“主菜单”，同时自动刷新服务器目录；`返回启动页`、`返回主菜单` 等顶部按钮按第 2.1 节显示。`返回启动页`（解锁状态）会断开 RCON、隐藏功能页并恢复 EAAC，不关闭 BFV。
- RCON 连接丢失或设置页断开时，功能页再次隐藏并回到启动页。启动器关闭时恢复 EAAC 并断开连接。
- 若 BFV 正在运行但没有加载 `Tonga.dll`（例如由 EAAC 保护的实例），点击“启动游戏”只显示“需要先退出 BFV”的说明，不会改 EAAC 文件；已验证该路径。
- “启动游戏”进行中会依次显示检查环境、临时处理 EAAC、请求启动 BFV、等待 Steam/EA 官方链、检测 Twinkle、注入 Tonga.dll、连接本地 RCON 等状态文字；0.7.1 起点击“启动游戏”直接进入流程，启动确认框已移除。
- 0.3.1 起，启动请求与原版一样是隐藏的 `ShellExecuteA` 请求，不直接向用户展示被请求拉起的中间 `bfv.exe`；最终 BFV 由 Steam/EA 官方链创建。等待期间“取消等待”可用，取消或关闭启动器会恢复 EAAC。

**功能页**

- **主菜单**：`创建在线对战`、`创建局域网对战`、`加入在线对战`、`浏览局域网对战` 四个入口；0.7.1 为左侧 2×2 命令甲板，右侧“更多工具”纵向工具栏；0.18.1 起“更多工具”只保留 `控制台` 和 `设置与诊断`；0.9.1 起工具按钮放大为 40 逻辑像素高并按卡片宽度在 250–320 逻辑像素之间伸缩。只切换页面，不隐式启动游戏；页签栏不显示。
- **在线房间列表**：目录刷新、筛选、房间列表、详情、加入、旁观、复制 `tonga://`、打开链接；目录状态（加载中/房间数/页数/部分结果/错误）显示在本页工具栏，不再占用全局状态栏。
- **在线房间设置**：0.17.0 起左右布局：左侧服务器名、密码、地图/模式固定下拉（显示官方名、保存内部值）、人数、10% 吸附的票数/回合时间、Tickrate、默认启用的禁用准备阶段、旁观/UseProxy、保存到房间 profile 和在线主机操作；右侧嵌入 `ServerSettingsPanel`。默认服务器名为 `TongaPilot` + 四位随机数字。
- **局域网房间设置**：与在线房间设置共享参数编辑器，另有私有 IPv4 网卡、创建/停止广播、复制查房码和状态；代理选项在该页隐藏。0.17.0 起不再有独立显示名称，唯一服务器名同时用于 TONGA 和局域网目录，右侧嵌入 `ServerSettingsPanel`。
- **局域网房间列表**：自动发现、手动 IP/查房码查询、列表、新鲜度、加入房间和返回主菜单；发现和定时器在离开页面/锁定时停止。0.9.1 起空输入框使用 `UiTextBox` 的原生 cue banner 提示，不再使用会持续自我失效重绘的 WinForms `PlaceholderText`。
- **地图轮换**：地图/模式固定下拉（显示官方名并保留内部值）、回合数、追加 `内部地图路径;模式内部值;回合数` 行、编辑和发送 `maprotation`；带格式校验和确认。0.17.0 起右侧用内嵌地图缩略图显示下一张地图和轮转队列。
- **服务器设置**：0.18.0 起按官方 6 类展示 47 个官方项（26 项已对接、21 项灰显）；0.18.2 起面板不再显示 Tonga 扩展区，5 个扩展字段仍保留在规则 profile（31 项可持久化）中。保存到启动器 profile，可发送 `serversettings`，移除战地一遗留项和原始文本界面；独立页与在线/局域网房间设置页共用 `ServerSettingsPanel`，房间设置左侧保留 `DisablePreRound`。
- **控制台**：日志/RCON 摘要输出、控制台命令输入。敏感外观命令在日志中隐藏。
- **管理**：输入玩家名称后发送 `switchteam`、`banplayer`、`kickplayer`（可选 `m_ReasonText`）；每次发送前确认。没有玩家列表展示。
- **设置与诊断**：BFV/DLL 路径、RCON 主机/端口/密码（可显隐）、保存设置、重载配置、连接/断开、复制诊断、打开数据目录/日志、DLL SHA-256，以及“协议与边界说明”弹窗；0.5.0 起分别显示 TONGA 配置、启动器设置和启动器日志路径；0.6.1 移除了 `tonga://` 处理程序注册/状态项。
- 采用 PerMonitorV2 DPI 感知，按 DPI 调整服务器列表列宽；支持 150% 缩放下的正常显示。

## 8. 构建、测试与验证记录

### 8.1 环境

- Windows 10/11 x64；.NET SDK 8.0.423。本机安装有 .NET 8.0.11/8.0.15/8.0.29 与 .NET 10.0.8 的 Microsoft.NETCore.App / Microsoft.WindowsDesktop.App。
- BFV 位于本机 Steam 库的 Battlefield V 目录，Steam AppID 为 1238810；EAAC 文件位于同一目录。
- 本轮开始时 BFV 未运行，EAAC 文件为正常状态。
- 测试机同时保留原版 TONGA 文件；原版运行时 `useMaxima=0`、mods=0，默认客户端启动路径是 `ShellExecuteA`（不是 Maxima）。
- 本轮真实启动测试结束后，测试用 BFV 和启动器均已关闭，EAAC 活动文件已恢复；未修改 `bfv.exe`、`Tonga.dll`、`Tonga.cfg` 或原版 `TongaLauncher.exe`。

### 8.2 自动化测试（34 项通过）

`tests\TongaPilot.Tests\bin\Debug\net8.0-windows\TongaPilot.Tests.exe`：

- URI 形式与解析（0.6.1 起不再测试关联命令格式）
- SHA-256 认证向量
- client/server/updateserver/restartround/console/switchteam/banplayer/kickplayer/maprotation/serversettings 命令结构与字符串类型
- 4 字节长度前缀帧编码
- `Tonga.cfg` 读写和未知字段保留
- 启动器设置 JSON 读写（含界面语言与 `tongaDllPathExplicit`）
- Tonga.dll 解析顺序：启动器目录优先、`%APPDATA%\TONGA` 回退、显式路径优先、缺失返回空
- 启动器数据目录：默认 `%LOCALAPPDATA%\TongaPilot`，日志在 `logs\launcher.log`；旧程序目录优先于 `%LOCALAPPDATA%\TongaLan` 导入；旧 `settings.json` 的 map/mode/UseProxy 迁移到房间 profile；不覆盖已有文件、保留旧文件、不复制 `Tonga.cfg`；显式便携模式保留
- 语言规范化、默认简体中文、英文字典及 `en-US.lan.json` / `en-US.online.json` / `en-US.tools.json` 叠加词典加载与格式化、地图/模式官方显示名条目、`settings.json` 语言字段
- 服务器列表刷新率映射（0/1/2→30/60/144，其他正数保持 Hz）与延迟目标 IP 字面量解析；LAN 回环握手补充 Query→Offer 延迟断言
- 房间/规则 profile：默认值、保存/读取、未知行保留、加入密码不落盘、显式旧主机默认值导入排除密码、`Tonga.cfg` RCON 凭据写入不修改无关字段
- 官方 6 类/47 项与 31 项可编辑 BFV 服务器设置：目录完整性和唯一性、分类/官方/可编辑数量、灰显占位与扩展项、运行时字段、原始键、布尔值/单位/反向极性、BF1 遗留字段移除与旧 profile 清理、211↔2.110000 与 101↔101、未知/注释/重复键往返、profile 无 BOM 保存
- 运行时结构化设置快照：`settings`、`mainsettings.settings`、未知字段、布尔/反向极性和百分比转换；`RconClient` 认证阶段 greeting 处理器不丢失设置消息
- `ServerSettingsStore` 缺失文件、UTF-8 无 BOM 保存和文本往返
- `RotationText` 空输入、行号错误、非法回合数和合法文本规范化
- 日志控制端口与运行时生成的 RCON 密码提取
- Steam `libraryfolders.vdf` / `appmanifest` 解析
- 公共 API 分页、去重、部分失败、详情和首页失败
- `TcpListenerTable` 的本地 listener 发现
- mock RCON：认证、greeting、console、keepalive、autherror
- 注入参数校验
- 当前进程的 `Tonga.dll` 模块状态、`kernel32.dll` 存在性与 `Tonga.dll` 缺失检测，以及一次读取多个模块状态的组合探测
- `PendingLaunchRequest`：空状态、UTC 记录、窗口内复用与年龄、窗口边界、超窗重新发起和清理
- EAAC 临时改名/恢复：正常改名、覆盖旧 `.bak`、已禁用、未安装、冲突等分支（使用临时目录，不触碰真实 BFV 文件）
- LL1 局域网房间协议、查房码、网段/主机校验和房间归属测试
- LAN 运行时会话文件：派生材料大小与非零 server id、房间 ID 大小写归一、host/client 角色与目标、15 分钟过期、清理、运行时标记检测及非法输入拒绝
- `RconRoomRoster`：`playerstats` 初始加入与部分字段保留、`switchteam` 大小写不敏感更新队伍、`removeplayer` 删除、非玩家推送与空名称忽略
- 本机回环 UDP 局域网目录 Q→R→A→C 握手；不访问真实 BFV 或外部网络

### 8.3 真实环境验证与修复记录

- 0.6.0 的 Debug 与 Release 构建均为 0 警告、0 错误；23 项自动化测试在 Debug 与 Release 下均通过。0.3.2 历史记录中的真实 BFV/EAAC 验证仍保留；0.3.3、0.4.0、0.5.0、0.6.0、0.6.1、0.7.0 和 0.7.1 未重新执行真实 BFV 启动链。
- 0.6.1（2026-12-21，移除 `tonga://` 处理程序注册 UI 与 `TongaUriRegistration`）：Debug 与 Release 构建均为 0 警告、0 错误；23 项自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的 `--ui-smoke-test`（默认启动页与 `--ui-smoke-tab=1` 设置页）均退出码 0。发布可执行文件版本为 0.6.1，两个发布目录的 `Tonga.dll` 哈希与 `runtime/Tonga.dll` 一致。
- 0.7.0（2026-12-21，无页签按钮导航、内部标题栏、BFV 官方地图/模式显示名、语言切换优化）：Debug 与 Release 构建均为 0 警告、0 错误；23 项自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的 `--ui-smoke-test`（默认启动页与 `--ui-smoke-tab=1` 设置页）均退出码 0。发布可执行文件版本为 0.7.0；框架依赖版 3,406,432 字节（SHA-256 `63700B09BE7DD71681D11AFA262EC98B580D6F220D63076522DCDA648F72C166`），自包含版 164,857,461 字节（SHA-256 `D7059F97346C8FD2268B273E7440DFB2DFCD82F13AAE5CAF318CAA29B7445DFB`）；两个发布目录的 `Tonga.dll` 哈希与 `runtime/Tonga.dll` 一致。
- 0.7.0 本机 UI 自动化核对：启动页→“设置与诊断”→返回启动页；内部最小化/最大化/还原/关闭；最大化到当前工作区；窗口外框左右上下及四角命中 `WM_NCHITTEST`；状态栏语言选择器切换中文/English 并保持设置页下拉同步；语言切换后隐藏设置页再显示时完整布局；UI 自动化还通过真实“关闭”按钮退出。系统日志实测语言切换约 0.09–0.24 秒（旧实现最坏约 3.2 秒）。主菜单、在线房间设置、在线房间列表的中英文外观和地图/模式官方显示名曾用未纳入仓库的临时 QA 入口截图核对，该入口已移除；常规代码仍要求 RCON 认证才显示功能页。本轮未运行真实 BFV、EAAC 改名、RCON、Host/Join 或真实双机局域网探针。
- 0.7.1（2026-12-21，HUD / Sci-Fi FUI 视觉重构）：Debug 与 Release 构建均为 0 警告、0 错误；23 项自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的 `--ui-smoke-test`（默认启动页与 `--ui-smoke-tab=1` 设置页）均退出码 0。发布可执行文件版本为 0.7.1；框架依赖版 3,422,304 字节（SHA-256 `BE32250A28583689EE28DA24CB5878F96D12798FC70D6C34674E6A4BF125F257`），自包含版 164,873,333 字节（SHA-256 `336DEB433BC587A981B4413CCF13706251EDA4E9C0168134DDED2A09284A3A5D`）；两个发布目录的 `Tonga.dll` 哈希与 `runtime/Tonga.dll` 一致。启动页、主菜单、设置页、在线房间设置、在线房间列表、局域网设置/列表、地图轮换、服务器设置、控制台和管理页的中英文外观通过未纳入仓库的临时离屏预览（150% DPI）核对，预览入口已移除；本轮同时移除了启动页/主菜单的占位遥测图表，并核对了行内标签/输入/按钮的垂直居中和按钮 margin。启动确认框已移除，其余消息/确认/输入弹窗改用 HUD 弹窗并精简文案；临时离屏预览核对了一个 HUD 确认弹窗的布局并确认可正常关闭，预览入口已移除；其余弹窗沿用同一 `HudDialog`/`UiMessageBox` 布局，未逐一通过真实操作触发。常规代码仍要求 RCON 认证后才显示功能页。未重新运行真实 BFV、EAAC、RCON、Host/Join 或局域网双机探针。
- 0.8.0（2026-12-21，页面/功能模块化与在线/LAN 解耦）：Debug 与 Release 构建均为 0 警告、0 错误；25 项自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的 `--ui-smoke-test`（默认启动页与同时传入 `--ui-smoke-tab=1` 的设置页）均退出码 0。发布可执行文件版本为 0.8.0；框架依赖版 3,429,984 字节（SHA-256 `BB1E78286F4D0A5FEE572D1150979D5FBEC64BCF0E6DA7E45B49C00456F0A617`），自包含版 164,881,013 字节（SHA-256 `2F9134CF5516C9872FAD97C4E8C5C98DA85306217242253C3409A189E9290E12`）；两个发布目录的 `Tonga.dll` 哈希与 `runtime/Tonga.dll` 一致。本轮只做架构重构与离线/UI 冒烟验证，未重新运行真实 BFV、EAAC、RCON、Host/Join 或局域网双机探针。
- 0.8.1（2026-12-21，PR/开发版本，尚未发布为稳定版；版本号/发布协同规则）：Debug 与 Release 构建均为 0 警告、0 错误；26 项自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的 `--ui-smoke-test`（默认启动页与同时传入 `--ui-smoke-tab=1` 的设置页）均退出码 0。程序集 `ProductVersion` 为 0.8.1，四种产物的启动日志均记录 `Tonga-Pilot started (independent rewrite 0.8.1 ...)`；本轮未单独执行界面版本截屏核对。框架依赖版 3,936,864 字节（SHA-256 `C0D1E4CBE080DEBAB6E114CBD9C298643D4CB8EDCEC07589F06FD72461C53E11`），自包含版 165,391,989 字节（SHA-256 `8938366E5F24A9111364C526B46A49E8F0835B1206C3B60CFF183B9127307E4A`）；两个发布目录的 `Tonga.dll` 哈希与 `runtime/Tonga.dll` 一致。构建/发布在 SHA-256 Git 工作区中使用了 `-p:EnableSourceControlManagerQueries=false -p:IncludeSourceRevisionInInformationalVersion=false`，以绕过本机 .NET SDK 8.0.423 的 Git 任务不支持 `objectformat` 扩展的问题。本轮未重新运行真实 BFV、EAAC、RCON、Host/Join 或局域网双机探针。
- 0.8.2（2026-12-21，PR/开发版本，尚未发布为稳定版；渲染修复）：Debug 与 Release 构建均为 0 警告、0 错误；26 项自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的 `--ui-smoke-test`（默认启动页与同时传入 `--ui-smoke-tab=1` 的设置页）均退出码 0。程序集 `ProductVersion` 为 0.8.2，四种产物的启动日志均记录 `Tonga-Pilot started (independent rewrite 0.8.2 HUD, modular pages)`；框架依赖版 3,936,864 字节（SHA-256 `C05338EA484C2B2EBDCC5CB5908560A48CEF722CA83B66207DA8865B5948E8C3`），自包含版 165,391,989 字节（SHA-256 `760799BBABAA9387E1B18A9DF13A29EA8A2BB057F30E7ABE643EF98AA1E3836D`）；两个发布目录的 `Tonga.dll` 均为 9,426,944 字节，SHA-256 `B0B155E1554CAB009686973AEA4D479A4BF5E4B1A21AABB69D99AA421F935DC8`，与 `runtime/Tonga.dll` 一致。构建/发布在 SHA-256 Git 工作区中使用了 `-p:EnableSourceControlManagerQueries=false -p:IncludeSourceRevisionInInformationalVersion=false`，以绕过本机 .NET SDK 8.0.423 的 Git 任务不支持 `objectformat` 扩展的问题。另用未纳入仓库的临时渲染探针（不修改生产代码；不连接真实 BFV/RCON；将目录客户端指向本机不可达地址以避开公共 API）在 144 DPI 下验证页面切换与真实 `SetFeatureUi(true)` 路径，主菜单在 50/300/1300 ms 截屏中均已完整；在手动页面切换路径下，保留 `WS_EX_COMPOSITED` 时修复后的主菜单成图与修复前基线成图逐字节一致，临时关闭该样式时可观察到逐控件中间帧，因此最终保留该样式并优化背景绘制与失效范围。本轮未重新运行真实 BFV、EAAC、RCON、Host/Join 或局域网双机探针。
- 0.8.3（2026-12-21，PR/开发版本，尚未发布为稳定版；列表刷新/列头/日志节流修复）：Debug 与 Release 构建均为 0 警告、0 错误；26 项自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的 `--ui-smoke-test`（默认启动页与同时传入 `--ui-smoke-tab=1` 的设置页）均退出码 0。程序集 `ProductVersion` 为 0.8.3，四种产物的启动日志均记录 `Tonga-Pilot started (independent rewrite 0.8.3 HUD, modular pages)`；框架依赖版 3,940,960 字节（SHA-256 `901E0D2CB79A3049E0713A7097310BDD432FEE136FCD5DA023AF3BF1373E6876`），自包含版 165,396,085 字节（SHA-256 `1500F7EEE649F5CCFFBCCA2564B45AD3895D75FFE8A007D968AE1C4FEA152E53`）；两个发布目录的 `Tonga.dll` 均为 9,426,944 字节，SHA-256 `B0B155E1554CAB009686973AEA4D479A4BF5E4B1A21AABB69D99AA421F935DC8`，与 `runtime/Tonga.dll` 一致。构建/发布同样使用 `-p:EnableSourceControlManagerQueries=false -p:IncludeSourceRevisionInInformationalVersion=false`。另用未纳入仓库的临时 WinForms 探针（仅使用主题公开/内部方法，不修改生产代码、不连接真实 BFV/RCON）验证：ListView 主题附加的填充列在无滚动条时宽度等于 `ClientSize.Width - 其他列宽`，在 40 行触发垂直滚动条时仍按可见客户区宽度收窄且不出现横向滚动条；本机 22:31:45–22:38:53 的日志中观测到 494 条 `clientstate`/`modlist` 重复推送（约每 2 秒一对），新节流逻辑改在真实 RCON 连接下的日志量尚未单独复测。该轮未运行真实 BFV、EAAC、RCON、Host/Join 或局域网双机探针。
- 0.9.0（2026-12-21，PR/开发版本，尚未发布为稳定版；新增 RCON 认证超时设置项）：Debug 与 Release 构建均为 0 警告、0 错误；26 项自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的 `--ui-smoke-test`（默认启动页与同时传入 `--ui-smoke-tab=1` 的设置页）均退出码 0；`scripts/verify.ps1` 完整验证通过。产物校验显示版本为 0.9.0；框架依赖版 3,941,472 字节（SHA-256 `1894B296B349022326CEDCBB604011B8E4ACF34B2B08F80958B2D5D089920F3F`），自包含版 165,396,597 字节（SHA-256 `C4C52128A9FBD3FDD424148663AD96C6DC674C4E4D338BD9151E1F5410638D67`）；两个发布目录的 `Tonga.dll` 均为 9,426,944 字节，SHA-256 `B0B155E1554CAB009686973AEA4D479A4BF5E4B1A21AABB69D99AA421F935DC8`，与 `runtime/Tonga.dll` 一致。自动化测试补充了 `rconAuthTimeoutSeconds` 的往返、缺失字段默认 10 秒、越界/损坏回退默认值，以及 150 ms 可配置认证超时的 mock 校验；本轮未运行真实 BFV、EAAC、RCON、Host/Join 或局域网双机探针。
- 0.9.1（2026-12-22，PR/开发版本，尚未发布为稳定版；主菜单/语言选择器样式与局域网列表闪烁修复）：`scripts/verify.ps1` 完整验证通过：Debug/Release 构建均 0 警告 0 错误；26 项离线自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的默认/设置页 `--ui-smoke-test` 均退出码 0；产物校验显示版本为 0.9.1；框架依赖版 3,945,568 字节（SHA-256 `F93373027437DB535967BA78F6C6FE5C762C5F3919339FA97438C2B0F52FE5CF`），自包含版 165,400,693 字节（SHA-256 `C4F59726C56A3FAF6B8BD85927849D253D95BF35E48E028AFC8B11152FA92B8A`）；两个发布目录的 `Tonga.dll` 均为 9,426,944 字节，SHA-256 `B0B155E1554CAB009686973AEA4D479A4BF5E4B1A21AABB69D99AA421F935DC8`，与 `runtime/Tonga.dll` 一致。构建/发布同样使用 `-p:EnableSourceControlManagerQueries=false -p:IncludeSourceRevisionInInformationalVersion=false` 绕过 SHA-256 Git 工作区的 SDK Git 任务限制。另用未纳入仓库的临时预览/诊断探针（反射调用 `SetFeatureUi(true)` 进入功能页，不修改生产代码、不连接真实 BFV/RCON）在 150% DPI 下核对：主菜单顶部不再显示“打开 TONGA 链接…”和“刷新目录”，更多工具按钮放大，状态栏与设置页语言选择器为 HUD 自绘下拉框；局域网房间列表在发现停止后连续 3 秒内 `Paint` 事件为 0（修复前同场景约为数千次并可见整页闪烁）；空输入框仍通过原生 cue banner 显示提示文案并随 `UiLocalization` 翻译。临时探针和截图未纳入仓库；本轮未运行真实 BFV、EAAC、RCON、Host/Join 或局域网双机探针。
- 0.9.2（2026-12-22，PR/开发版本，尚未发布为稳定版；全部下拉框透明切角与文字内边距）：`scripts/verify.ps1` 完整验证通过：Debug/Release 构建均 0 警告 0 错误；26 项离线自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的默认/设置页 `--ui-smoke-test` 均退出码 0；产物校验显示版本为 0.9.2；框架依赖版 3,945,568 字节（SHA-256 `65F47A94D6209A07D34CA796AB989995E9F2A7BFCBB8E5B35834E8946562C780`），自包含版 165,400,693 字节（SHA-256 `19D980B869552E5493CC4020B7F846B96E4845EB034A524517789CA1EE56D94A`）；两个发布目录的 `Tonga.dll` 均为 9,426,944 字节，SHA-256 `B0B155E1554CAB009686973AEA4D479A4BF5E4B1A21AABB69D99AA421F935DC8`，与 `runtime/Tonga.dll` 一致。构建/发布同样使用 `-p:EnableSourceControlManagerQueries=false -p:IncludeSourceRevisionInInformationalVersion=false`。另用未纳入仓库的临时预览探针（反射调用 `SetFeatureUi(true)`，不修改生产代码、不连接真实 BFV/RCON）在 150% DPI 下核对设置页、在线房间设置、地图轮换、局域网房间列表：所有下拉框为 HUD 深色切角字段并以窗口区域透出页面背景，语言/网卡/地图/模式/轮换下拉框内部文字均有左侧内边距（地图可编辑下拉框的文字起始偏移由 6 px 增至 20 px，验证 `EM_SETMARGINS` 生效）；下拉列表仍使用原来的原生列表与自动补全路径。临时探针和截图未纳入仓库；本轮未运行真实 BFV、EAAC、RCON、Host/Join 或局域网双机探针。
- 0.9.3（2026-12-22，PR/开发版本，尚未发布为稳定版；在线房间列表滚动与刷新优化）：`scripts/verify.ps1` 完整验证通过：Debug/Release 构建均 0 警告 0 错误；26 项离线自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的默认/设置页 `--ui-smoke-test` 均退出码 0；产物校验显示版本为 0.9.3；框架依赖版 3,945,568 字节（SHA-256 `58EE30DFDB6CDFF75C3E742BE8ED3E758067B797997BA3F58BCADC178C8C391D`），自包含版 165,400,693 字节（SHA-256 `A43D92CF8F1180653151CA27EA2D524D532F8C8932B75E83135FB3D12465903E`）；两个发布目录的 `Tonga.dll` 均为 9,426,944 字节，SHA-256 `B0B155E1554CAB009686973AEA4D479A4BF5E4B1A21AABB69D99AA421F935DC8`，与 `runtime/Tonga.dll` 一致。构建/发布同样使用 `-p:EnableSourceControlManagerQueries=false -p:IncludeSourceRevisionInInformationalVersion=false`。另用未纳入仓库的临时 WinForms 探针（加载构建输出、不连接真实 BFV/RCON）验证：`HudListView` 的 `LVS_EX_DOUBLEBUFFER` 为开启状态，ListView 详情视图的 `DrawItem` 边界覆盖整行；在线房间列表以 140 行数据完成首次填充、同序刷新后行对象复用且仅变化的单元格更新、顺序变化重建后顶部房间保持不变、筛选清空后恢复 140 行。临时探针没有执行真实滚轮主观流畅度测量，也未修改 `WS_EX_COMPOSITED`（该样式继续用于避免透明页面切换中间帧）；本轮未运行真实 BFV、EAAC、RCON、Host/Join 或局域网双机探针。
- 0.9.4（2026-12-22，PR/开发版本，尚未发布为稳定版；原生输入控件风格统一与聚焦/文字修复）：`scripts/verify.ps1` 完整验证通过：Debug/Release 构建均 0 警告 0 错误；26 项离线自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的默认/设置页 `--ui-smoke-test` 均退出码 0；产物校验显示版本为 0.9.4；框架依赖版 3,961,952 字节（SHA-256 `A2575E920EFB694F19BA0A98896C60DBC5B0633ED75FEE2041D769427B78152D`），自包含版 165,417,077 字节（SHA-256 `3084F0D0D9E6AD0E32990FDBAE3FF26F223779A247FBEE1A51D97D3922281473`）；两个发布目录的 `Tonga.dll` 均为 9,426,944 字节，SHA-256 `B0B155E1554CAB009686973AEA4D479A4BF5E4B1A21AABB69D99AA421F935DC8`，与 `runtime/Tonga.dll` 一致。构建/发布同样使用 `-p:EnableSourceControlManagerQueries=false -p:IncludeSourceRevisionInInformationalVersion=false`。另用未纳入仓库的临时 WinForms 探针（加载构建输出、不连接真实 BFV/RCON）验证：`UiTextBox` 的输入子控件前景色为 White、背景为 `UiTheme.InputSurface`（聚焦为 `InputSurfaceFocus`），聚焦后整段文本的 `SelectionLength` 为 0（不再默认全选）；多行 `UiTextBox` 使用深色滚动条且前景保持 White；`UiNumericUpDown` 的步进、范围钳制、白色文字和焦点后 `SelectionLength` 为 0 均正常；`HudComboBox` 下拉列表与 AutoScroll 面板滚动条应用深色系统主题。150% DPI 的设置页截图核对确认输入框为切角 HUD 边框、文字白色、微调按钮为自绘上下三角。临时探针和截图未纳入仓库；本轮未运行真实 BFV、EAAC、RCON、Host/Join 或局域网双机探针。
- 0.10.0（2026-12-22，PR/开发版本，尚未发布为稳定版；LAN 运行时模式）：`scripts/verify.ps1` 完整验证通过：Debug/Release 构建均 0 警告 0 错误；27 项离线自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的默认/设置页 `--ui-smoke-test` 均退出码 0；两个发布产物版本为 0.10.0。框架依赖版 3,968,610 字节（SHA-256 `7706B3A071744EDCD9339385164C4BCED3F831741D808F784EF181FBE5D231AC`），自包含版 165,423,735 字节（SHA-256 `6C7B49070E49AEDAF828A3F5E5B21A2F78524A1DA54C763B828A353C8AA6BE6F`）；两个发布目录的 `Tonga.dll` 均为 9,427,968 字节，SHA-256 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`，与 `runtime/Tonga.dll` 一致。`tools/TongaLanPatch` 的离线 C 桩测试输出 `runtime LAN stub tests passed`；PE 补丁构建校验基线 Tonga-Admin-V9 并生成当前运行时。LAN 运行时补丁仅在离线测试与 PE 结构检查中验证，未运行真实 BFV/EAAC/RCON、Host/Join 或双机进图，未修改本机原始 `Tonga.dll`。
- 0.11.0（2026-12-22，PR/开发版本，尚未发布为稳定版；局域网房间控制、下拉框选区与导航修复）：Debug/Release 构建均 0 警告 0 错误；28 项离线自动化测试在 Debug 与 Release 下均通过（新增房间推送解析测试）；使用 `-p:EnableSourceControlManagerQueries=false -p:IncludeSourceRevisionInInformationalVersion=false` 构建和发布。为不关闭用户正在游玩的 BFV 与旧启动器，未运行标准的 `--ui-smoke-test`（单实例会转发到运行中的 0.10.0 实例）；改用不启动 BFV、不连接 RCON、不触发 EAAC 的临时 WinForms 探针验证：绑定后与离开后下拉框选区长度为 0、显式 Ctrl+A 后选区保留、滑块不再创建 0% 下限标签、局域网房间页能构造并显示 `playerstats`/`switchteam` 推送、选中玩家后换边/踢出按钮启用、活动局域网房间顶部为“关闭房间”且隐藏“返回主菜单/返回启动页”、空闲局域网设置页则保留“返回主菜单”且隐藏“返回启动页”和“关闭房间”。临时探针未纳入仓库，运行中的 BFV 与启动器进程未被关闭；真实 BFV/EAAC/RCON、真实玩家名单和换边/踢出效果未执行。框架依赖版 3,992,162 字节（SHA-256 `14CC0DBF228E5434F4050258C85952C90172DA4C4ED07DA953307BB9FEC5F28E`），自包含版 165,447,287 字节（SHA-256 `51D6F18DA0650AC47593D512B2F0C7E03CD4F821F44A9D2414AC832905EEC1AD`）；两个发布目录的 `Tonga.dll` 均为 9,427,968 字节，SHA-256 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`，与 `runtime/Tonga.dll` 一致。标准 UI 冒烟需在旧启动器关闭后补跑。
- 0.12.0（2026-12-22，PR/开发版本，尚未发布为稳定版；在线/LAN 房间控制统一）：Debug/Release 构建均 0 警告 0 错误；28 项离线自动化测试在 Debug 与 Release 下均通过；使用 `-p:EnableSourceControlManagerQueries=false -p:IncludeSourceRevisionInInformationalVersion=false` 构建和发布。抽取共享 `RoomPlayerControl`，在线房间控制台右侧上方与局域网房间控制右侧都使用同一玩家面板，均解析 `RconRoomRoster` 并发送 `switchteam`/`kickplayer`；创建在线/局域网房间、开始地图、结束在线房主会话和 RCON 重连时清理旧玩家缓存。隔离 WinForms 探针（不启动 BFV、不连接 RCON、不触发 EAAC）验证两类控制页都渲染同一 `ProbePlayer` 行和 `队伍` 列、选中后两枚操作按钮均启用，主窗口活动房间导航状态保持正确；用户正在运行的 BFV/旧启动器未关闭，标准 `--ui-smoke-test` 仍未运行。真实 BFV/EAAC/RCON、真实玩家名单与换边/踢出效果未执行。框架依赖版 3,996,258 字节（SHA-256 `3B5E47BB6BEB532C22575031D0F5B8BBF27008FA1A679C34A2342FB8DFB00336`），自包含版 165,451,383 字节（SHA-256 `B5824F85761CC24C1863A16A9227DD117E29288226DD540C1C762676E51445C5`）；两个发布目录的 `Tonga.dll` 均为 9,427,968 字节，SHA-256 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`，与 `runtime/Tonga.dll` 一致。
- 0.12.1（2026-12-22，PR/开发版本，尚未发布为稳定版；移除局域网加入二次确认）：Debug/Release 构建均 0 警告 0 错误；28 项离线自动化测试在 Debug 与 Release 下均通过；使用 `-p:EnableSourceControlManagerQueries=false -p:IncludeSourceRevisionInInformationalVersion=false` 构建和发布。源码确认 `JoinSelectedLanRoomAsync` 在密码确认后不再弹出版本/登录二次确认框，保留运行时 LAN 模式检查、密码输入和失败提示；已移除不再使用的英文条目。用户正在运行的 BFV/旧启动器未关闭，标准 `--ui-smoke-test` 仍未运行，真实双机加入未验证。框架依赖版 3,995,746 字节（SHA-256 `E60A54DCF185ACA725F51BE3DC69FD19448810B01126A78F3D27DE3E11E98EC7`），自包含版 165,450,871 字节（SHA-256 `E371D85E59D6EC9206FC5E82D908632A9F146C6E90A8BF10ACF7FF956B5F58C6`）；两个发布目录的 `Tonga.dll` 均为 9,427,968 字节，SHA-256 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`，与 `runtime/Tonga.dll` 一致。
- 0.13.0（2026-12-22，PR/开发版本，尚未发布为稳定版；两队伍玩家面板、局域网控制按钮与大厅返回）：Debug/Release 构建均 0 警告 0 错误；28 项离线自动化测试在 Debug 与 Release 下均通过；使用 `-p:EnableSourceControlManagerQueries=false -p:IncludeSourceRevisionInInformationalVersion=false` 构建和发布。共享玩家面板改为两个队伍左右并列，按 `clientstate` 的 `m_Level`/`m_Mode` 映射队伍标记；局域网控制页增加设置编辑器和服务器按钮，关闭房间发送 `consolecmd` `disconnect`。本轮开始前用户保留了正在游玩的 BFV 和旧启动器，结束时已由用户自行关闭，主流程期间未主动关闭它们。随后 Debug、Release、框架依赖发布版和自包含发布版的 `--ui-smoke-test` 默认页与 `--ui-smoke-tab=1` 设置页均退出码 0；另使用不启动 BFV、不连接 RCON、不触发 EAAC 的临时 WinForms 探针在 1893×1020 和 1040×680 下验证：Iwo Jima 解析为 `US/JP`，22 个已知地图在 Conquest0 下均无通用回退，Bunker 为 `UK/DE`、Libya 为 `US/DE`、Twisted Steel/Panzerstorm 在 Conquest0 为 `US/DE` 且在 GrandOperations0 为 `UK/DE`；LAN 与在线页面各渲染两名玩家、两个队伍、UK/DE 标记、只保留单侧选择，LAN 的开始地图/更新/重启/禁用/保存/轮换/服务器设置按钮均存在；活动 LAN 房间、LAN 工具页和空闲局域网设置页的主窗口导航状态正确。临时探针未纳入仓库，未执行真实 BFV/EAAC/RCON 的房间控制、换边/踢出、运行中设置/开始地图和关闭房间返回大厅验证。框架依赖版 4,013,666 字节（SHA-256 `4CA14A489470D9E381A1EC38D129CFDFA429DC7FA3ABC1894F2636E7A575E4BE`），自包含版 165,468,791 字节（SHA-256 `9D61EF34B228416B4DBA06964E8613261C0DA7EE8866CD9CBECDA4C4497BEFB2`）；两个发布目录的 `Tonga.dll` 均为 9,427,968 字节，SHA-256 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`，与 `runtime/Tonga.dll` 一致。
- 0.13.1（2026-12-22，PR/开发版本，尚未发布为稳定版；窗口拉伸渲染/性能修复）：`scripts/verify.ps1` 完整验证通过：Debug/Release 构建均 0 警告 0 错误；28 项离线自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的默认页/设置页 `--ui-smoke-test` 均退出码 0；两个发布产物版本为 0.13.1。框架依赖版 4,017,762 字节（SHA-256 `1378FA8F277A77CD8FD8BDDC0C36F1F97B62D48697EB411D9A7930C9BD5A590A`），自包含版 165,472,887 字节（SHA-256 `C3BFD7B7A45FB374EA56A067F846B165B13ABE5D2BF488A9DA76E53C436EC267`）；两个发布目录的 `Tonga.dll` 均为 9,427,968 字节，SHA-256 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`，与 `runtime/Tonga.dll` 一致。另用未纳入仓库的 DPI 感知 WinForms/桌面探针在 144 DPI、窗口约 1920×1230 下以相同脚本循环改变尺寸（1560×1020 至 1920×1230）：基线 `fa35527` 的 30 次 `SetWindowPos` 平均 590.72 ms（p95 758.64 ms、最大 762.28 ms），0.13.1 为平均 41.96 ms（p95 56.43 ms、最大 65.59 ms）；单次 1280×820 背景生成离线基准由约 277 ms 降至约 30 ms。开始页和设置页在 144 DPI 下以 `PrintWindow` 截图核对切角输入框、布局与双缓冲后无缺失控件。此轮仅离线构建、测试、UI 冒烟和桌面性能探针验证，未执行真实 BFV/EAAC/RCON、Host/Join、局域网双机或带真实会话数据的功能页交互验证；在线/局域网房间等页面沿用同一共享控件、双缓冲和背景路径，本轮对其渲染的检查基于源码核对。
- 0.13.2（2026-12-22，PR/开发版本，尚未发布为稳定版；启动等待/取消重试/重连优化）：`scripts/verify.ps1` 完整验证通过：Debug/Release 构建均 0 警告 0 错误；29 项离线自动化测试在 Debug 与 Release 下均通过（新增启动请求复用窗口测试，并在当前进程模块状态测试中增加组合模块探测断言）；Debug、Release、框架依赖发布版、自包含发布版的默认页和设置页 `--ui-smoke-test` 均退出码 0；两个发布产物版本为 0.13.2。框架依赖版 4,030,050 字节（SHA-256 `31B8367003D309DBE6382AC405C07DA97E079290896AB1C86C18757FF72D384D`），自包含版 165,485,175 字节（SHA-256 `9DA007BA7ADECA2656D063AC3343B0120D9E3540C4E3DD7693879C47706EC1AD`）；两个发布目录的 `Tonga.dll` 均为 9,427,968 字节，SHA-256 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`，与 `runtime/Tonga.dll` 一致。本轮只验证了离线构建、测试、UI 冒烟和发布产物；未在真实 BFV/EAAC/RCON 启动链中验证取消等待后的启动请求复用、三阶段进度、90 秒提示或“连接游戏”附加路径，也未验证 Steam/EA 预热，也未执行局域网双机操作。
- 0.13.3（2026-12-22，PR/开发版本，尚未发布为稳定版；移除等待秒数并移除不可靠的“连接游戏”承诺）：`scripts\verify.ps1` 完整验证通过：Debug/Release 构建均 0 警告 0 错误；29 项离线自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的默认页和设置页 `--ui-smoke-test` 均退出码 0；两个发布产物版本为 0.13.3。框架依赖版 4,030,562 字节（SHA-256 `533EFC8A949078830B32AC90A03575BAE7C701D28864ED3893A3085DA5B11FA8`），自包含版 165,485,687 字节（SHA-256 `F1D1602A35BF87C70B038AA8832FFC17CF4EED593888F0C506D97D96DD9CD983`）；两个发布目录的 `Tonga.dll` 均为 9,427,968 字节，SHA-256 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`，与 `runtime/Tonga.dll` 一致。真实 BFV 测试（本机，经用户明确要求）：初始启动、取消等待后约 6 秒复用原启动请求、三阶段进度（三阶段均在 UI/日志出现）和 EAAC 恢复/再次禁用均通过，UI 未出现已等待秒数；关闭已连接启动器后重新打开时，TONGA 未再接受新的 RCON 连接（不同轮次分别观察到认证 10 秒超时、认证被拒绝，以及 11790 监听在关闭后 2 秒仍在而另一轮 3 秒后已消失），因此复连不可靠，已移除“连接游戏”按钮和直接连接承诺。一次真实测试中关闭启动器后 BFV 模块列表变为不可读，启动页状态与底部游戏状态出现不一致，需后续单独排查。未验证成功复连、Steam/EA 预热或局域网双机操作。
- 0.14.0（2026-12-22，PR/开发版本，尚未发布为稳定版；地图缩略图富行与 LL1 v2 Offer）：`scripts\verify.ps1` 完整验证通过：Debug/Release 构建均 0 警告 0 错误；29 项离线自动化测试在 Debug 与 Release 下均通过（LAN 协议测试补充 v2 Offer 的元数据往返和异常额外字段拒绝，回环握手补充地图/模式/玩家元数据）；Debug、Release、框架依赖发布版、自包含发布版的默认页和设置页 `--ui-smoke-test` 均退出码 0；两个发布产物版本为 0.14.0。框架依赖版 4,322,402 字节（SHA-256 `9D1CA9E0CFDA0F7759C252DDF117E80688843122DA3B00217F90D481CC6093E1`），自包含版 165,777,527 字节（SHA-256 `0EA5032CC332E0FBC80EC0058DB97139965B922208BB4CA92B912957E7E6ABEB`）；两个发布目录的 `Tonga.dll` 均为 9,427,968 字节，SHA-256 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`，与 `runtime/Tonga.dll` 一致。另用未纳入仓库的临时 WinForms 富行渲染探针（不连接真实 BFV/RCON；已移除）在 150% DPI、约 1600×700 物理像素下核对 4 个示例房间：地图缩略图、两行标题、地图/模式、状态徽标、玩家列、选中行与未知地图占位牌均正常，未出现横向滚动。未运行真实 BFV/EAAC/RCON、Host/Join、真实目录解锁页面展示或局域网双机操作；局域网玩家数仍依赖房主端推送缓存，真实准确性和旧版互操作均未验证。
- 0.15.0（2026-12-22，PR/开发版本，尚未发布为稳定版；41 项服务器设置、配置隔离与运行时回读）：`scripts\verify.ps1` 完整验证通过：Debug/Release 构建均 0 警告 0 错误；33 项离线自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的默认页与 `--ui-smoke-tab=1` 设置页 UI 冒烟均退出码 0；两个发布产物版本为 0.15.0。框架依赖版 4,366,434 字节（SHA-256 `4CCC40E31D030BCD7936F4D8D0B83052C0A3B24B39AF75D1ADA06C1A837D4FFC`），自包含版 165,821,559 字节（SHA-256 `A7790424B9DFD5CADAD53BA233984D1577822273F123A3C6D05211C7CD3D052F`）；两个发布目录的 `Tonga.dll` 均为 9,427,968 字节，SHA-256 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`，与 `runtime/Tonga.dll` 一致。另用不启动 BFV、不连接 RCON 的临时服务器设置页预览核对高级/规则/原始文本分类：页面在 144 DPI、1920×1230 窗口截图下布局可见，原始文本按行显示，切换规则分类和勾选复选框后未保存状态正确；临时预览入口已从提交前代码移除（不属于交付功能）。离线测试覆盖 41 项目录与运行时字段、单位/极性、`settings`/`mainsettings` 候选形状、认证阶段 greeting 处理器、房间/规则 profile、旧主机默认值导入排除密码及新数据路径迁移。未执行真实 BFV/EAAC/RCON、Host/Join、局域网双机或真实运行时探针；`scripts\verify.ps1` 之外仅做了上述不连接 RCON 的 UI 预览。`serversettings`/`consolecmd` 的真实生效时机、逐项效果、实际 `mainsettings` 消息形状，以及设置页“导入 Tonga.cfg 主机默认值/旧 ServerSettings.txt”按钮的真实点击路径仍未验证。
- 0.16.0（2026-12-22，PR/开发版本，尚未发布为稳定版；列表刷新率、延迟与 NAT 显示）：`scripts\verify.ps1` 完整验证通过：Debug/Release 构建均 0 警告 0 错误；34 项离线自动化测试在 Debug 与 Release 下均通过（新增服务器列表刷新率映射/延迟目标解析测试，LAN 回环握手补充 Query→Offer 延迟断言）；Debug、Release、框架依赖发布版、自包含发布版的默认页与 `--ui-smoke-test --ui-smoke-tab=1` 设置页 UI 冒烟均退出码 0；两个发布产物版本为 0.16.0。框架依赖版 4,377,698 字节（SHA-256 `01BD9FF1903E5031004E00D238AEF423AEF03278D33E3328A30B8CF7FF4746BB`），自包含版 165,832,823 字节（SHA-256 `57F9A4CFF221191657196C472FC232FA16D4376E47FF3781AEF60450EEA246F7`）；两个发布目录的 `Tonga.dll` 均为 9,427,968 字节，SHA-256 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`，与 `runtime/Tonga.dll` 一致。另用不启动 BFV、不连接 RCON 的临时 WinForms 预览（已从提交前代码移除）在 1920×1230 窗口下核对：在线列表显示刷新率（60/144 Hz）、延迟和 NAT 列，真实公共目录返回的部分可见行取得 ICMP 延迟（如 17 ms、215 ms），无响应/未返回行显示 `—`，`natType=1` 显示绿色三格、`natType=3` 显示红色一格；局域网列表用模拟房间核对 60/144/30 Hz、延迟 6/24/—/78 ms 和 5 列布局。NAT 只在线显示（局域网 LL1 Offer 无该字段）。临时预览代码和截图未纳入仓库；未执行真实 BFV/EAAC/RCON、Host/Join 或双机局域网验证；在线 ICMP 只证明主机近似往返，不代表游戏端口可达或房间可加入。
- 0.17.0（2026-12-22，PR/开发版本，尚未发布为稳定版；房间/服务器设置、固定下拉、轮换预览与 BFV 设置精简）：`scripts\verify.ps1` 完整验证通过：Debug/Release 构建均 0 警告 0 错误；34 项离线自动化测试在 Debug 与 Release 下均通过（新增默认房间名格式、默认禁用准备阶段、31 项 BFV 目录计数/分组、已移除 BF1 键与旧 profile 清理、`disconnect 1` 命令形状及新英文文案断言）；Debug、Release、框架依赖发布版、自包含发布版的默认页与 `--ui-smoke-test --ui-smoke-tab=1` 设置页 UI 冒烟均退出码 0；两个发布产物版本为 0.17.0。框架依赖版 4,385,890 字节（SHA-256 `9580FB254D86F6D0C7BDFA100032337D3823A77DAE99E147A27315ED490BB4FD`），自包含版 165,841,015 字节（SHA-256 `F565FA272D918BD613DEE17959EAB063521E4FAF26C595CB01985AE3620BEA05`）；两个发布目录的 `Tonga.dll` 均为 9,427,968 字节，SHA-256 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`，与 `runtime/Tonga.dll` 一致。另用不连接真实 BFV/RCON、未纳入仓库的临时 WinForms 探针（通过反射展示功能页，非交付路径）核对：在线/局域网房间设置页左右布局正常，右侧服务器设置显示 31 项 BFV 目录中的高级 12 项与两列复选框；地图/模式只显示固定下拉，语言切换后显示英文名并保留有效内部地图/模式；默认服务器名为 `TongaPilot` 加四位数字；禁用准备阶段默认勾选；滑块绑定 1.41 显示为 140%；地图轮换页在三条示例轮换下绘制下一张地图缩略图及后续队列；服务器设置页仅有 5 个分类且无原始文本入口。未执行真实 BFV/EAAC/RCON、Host/Join、`updateserver`、`restartround`、`consolecmd`、`serversettings`、地图轮换或局域网双机验证；`disconnect`/`disconnect 1` 的返回大厅效果仍待真实 BFV 确认。
- 0.17.1（2026-12-22，PR/开发版本，尚未发布为稳定版；房间设置布局比例调整）：`scripts\verify.ps1` 完整验证通过：Debug/Release 构建均 0 警告 0 错误；34 项离线自动化测试在 Debug 与 Release 下均通过（包含 0.17.0 之后的独立服务器设置页房主门禁测试）；Debug、Release、框架依赖发布版、自包含发布版的默认页与 `--ui-smoke-test --ui-smoke-tab=1` 设置页 UI 冒烟均退出码 0；两个发布产物版本为 0.17.1。框架依赖版 4,385,890 字节（SHA-256 `95CE74E255114A4E73CB41827E29D317B7BB30451577A74FFD4EDCFE8FC5B014`），自包含版 165,841,015 字节（SHA-256 `53BC6043D3250605B5D83F0902424827DDD5837AB978FC80443203600249D86E`）；两个发布目录的 `Tonga.dll` 均为 9,427,968 字节，SHA-256 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`，与 `runtime/Tonga.dll` 一致。另用不连接真实 BFV/RCON、未纳入仓库的临时 WinForms 探针对照在线与局域网房间设置页：左右比例调整为约 54%/46%，左侧参数区（服务器名、地图/模式、滑块与操作按钮）不再局促；右侧服务器设置面板的 5 个分类按钮保持单行，复选框仍为两列，未出现裁切或横向滚动；临时探针与截图未纳入仓库。未执行真实 BFV/EAAC/RCON、双机局域网或游戏内命令效果验证。
- 0.18.0（2026-12-22，PR/开发版本，尚未发布为稳定版；服务器设置按 BFV 官方分类重组）：`scripts\verify.ps1` 完整验证通过：Debug/Release 构建均 0 警告 0 错误；34 项离线自动化测试在 Debug 与 Release 下均通过（补充官方 6 类/47 项与 31 项可编辑数量、21 项灰显占位、5 项扩展、映射待验证项、`Supported` 唯一性与格式化不包含占位项等断言）；Debug、Release、框架依赖发布版、自包含发布版的默认页与 `--ui-smoke-test --ui-smoke-tab=1` 设置页 UI 冒烟均退出码 0；两个发布产物版本为 0.18.0。框架依赖版 4,396,642 字节（SHA-256 `9416F53A320FEE1D3A4F0927092D518ACE816F03CEEFBC5CB87AE7FA0A33C039`），自包含版 165,851,767 字节（SHA-256 `FD5660469FD2351A6A24E49EBD7563522C03BC539DBFA29A9F71F4F73D1B35A4`）；两个发布目录的 `Tonga.dll` 均为 9,427,968 字节，SHA-256 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`，与 `runtime/Tonga.dll` 一致。本轮未用临时布局探针逐一截图核对 52 个控件，也未执行真实 BFV/EAAC/RCON、Host/Join、`serversettings`、`consolecmd` 或双机局域网验证；UI 冒烟覆盖页面构造与初始布局，真实 BFV 内逐项效果及 Recon/self-loading/minimap spotting/class gadgets/explosives 的映射仍需实测。
- 0.18.1（2026-12-22，PR/开发版本，尚未发布为稳定版；主菜单“更多工具”精简）：`scripts\verify.ps1` 完整验证通过：Debug/Release 构建均 0 警告 0 错误；34 项离线自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的默认页与 `--ui-smoke-test --ui-smoke-tab=1` 设置页 UI 冒烟均退出码 0；两个发布产物版本为 0.18.1。框架依赖版 4,396,642 字节（SHA-256 `CB5DBF28A966F8D10F1743E026C2D46DCD11DD70C336040C4A41DF7F41E1C734`），自包含版 165,851,767 字节（SHA-256 `1A98D648B7D13715A833E8322E8D4CA1D05AF1960FB3FD314A2CA133F38B2A91`）；两个发布目录的 `Tonga.dll` 均为 9,427,968 字节，SHA-256 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`，与 `runtime/Tonga.dll` 一致。另用不连接真实 BFV/RCON、未纳入仓库的临时 WinForms 反射探针构造主菜单页，确认“更多工具”工具面板只包含“控制台”“设置与诊断”两个按钮，主菜单共 6 个按钮（4 个对战入口 + 2 个工具按钮）；临时探针已删除。本轮未改变协议、服务器规则或局域网运行时，未执行真实 BFV/EAAC/RCON、Host/Join 或双机局域网验证。
- 0.18.2（2026-12-22，PR/开发版本，尚未发布为稳定版；服务器规则面板文案与扩展区精简）：`scripts\verify.ps1` 完整验证通过：Debug/Release 构建均 0 警告 0 错误；34 项离线自动化测试在 Debug 与 Release 下均通过（仍覆盖官方 6 类/47 项、31 项可编辑、21 项灰显和 5 项扩展目录；更新英文条目断言）；Debug、Release、框架依赖发布版、自包含发布版的默认页与 `--ui-smoke-test --ui-smoke-tab=1` 设置页 UI 冒烟均退出码 0；两个发布产物版本为 0.18.2。框架依赖版 4,392,546 字节（SHA-256 `A069D419BF90E62099AEA23F85AA96083C4342561A88ED9D7E75207C970F6EC9`），自包含版 165,847,671 字节（SHA-256 `1F228B46838124B5712E2B32163604147BDC3A09BD8F7C6063A4DBDE08BC4456`）；两个发布目录的 `Tonga.dll` 均为 9,427,968 字节，SHA-256 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`，与 `runtime/Tonga.dll` 一致。本轮未执行真实 BFV/EAAC/RCON、Host/Join 或双机局域网验证；UI 冒烟覆盖页面构造与初始布局，未逐一截屏核对所有分类和 47 个官方项。
- 0.8.4（2026-12-21，PR/开发版本，尚未发布为稳定版；本地 RCON 认证首响应超时延长）：Debug 与 Release 构建均为 0 警告、0 错误；26 项自动化测试在 Debug 与 Release 下均通过；Debug、Release、框架依赖发布版、自包含发布版的 `--ui-smoke-test`（默认启动页与同时传入 `--ui-smoke-tab=1` 的设置页）均退出码 0；`scripts/verify.ps1` 完整验证通过。产物校验显示版本为 0.8.4；框架依赖版 3,940,960 字节（SHA-256 `8010FF9F95ED8F6DC9F8717CE6532E95786BD8C0125E090E75D95DFA490C1602`），自包含版 165,396,085 字节（SHA-256 `81A1ABA2C003B93DCE5E10B3232BD124B7FE8645E90766CD8E1304D11E494361`）；两个发布目录的 `Tonga.dll` 均为 9,426,944 字节，SHA-256 `B0B155E1554CAB009686973AEA4D479A4BF5E4B1A21AABB69D99AA421F935DC8`，与 `runtime/Tonga.dll` 一致。`RconClient.ConnectAsync` 的认证首响应等待由 4 秒改为 10 秒，超时文案同步更新；本轮未运行真实 BFV、EAAC、RCON、Host/Join 或局域网双机探针。
- CI/发布验证接入（2026-12-21，代码版本保持 0.8.3，无产品行为变更）：新增 GitHub Actions 的 `CI` 离线验证和 `vX.Y.Z` 发布构建工作流；`scripts/common.ps1` 固定校验 `runtime/Tonga.dll` 大小与 SHA-256 并在构建、测试入口、发布和 CI 中执行。Windows PowerShell 5.1 下 `scripts/verify.ps1` 完整通过：Debug/Release 构建 0 警告 0 错误，两套配置各 26 项离线测试通过，Debug、Release 和两个发布版的默认/设置页 UI 冒烟均退出码 0，两个发布产物版本为 0.8.3 且 `Tonga.dll` 与固定哈希一致；`scripts/check-environment.ps1` 通过。workflow YAML 本地语法解析通过；GitHub 托管 runner 的实际执行、`main` 分支保护中的必需检查 `verify` 和签名/线性历史规则仍需负责人在合入后配置并观察首次运行。该轮未运行真实 BFV、EAAC、RCON、Host/Join 或局域网双机探针。
- UI 冒烟测试（`--ui-smoke-test`，设置页冒烟需同时传入 `--ui-smoke-test --ui-smoke-tab=1`）在 Debug、Release、框架依赖发布版、自包含发布版上均退出码 0；初始界面只有“启动 / 设置与诊断”，且不会自动刷新服务器目录。0.4.0 曾核对启动页、主菜单、在线房间设置、局域网房间设置和设置页的布局；0.5.0 通过临时离屏绘制核对启动页、设置页和主要功能页在 150% DPI 下的布局（未把该工具加入仓库）；0.6.0 另核对设置页的 Tonga.dll 来源/哈希、默认版本按钮和打开启动器目录按钮，并确认日志中的 Tonga.dll 路径来自启动器目录；0.6.1 核对设置页已无“注册 tonga:// 处理程序”按钮、处理程序状态行，诊断信息不含 tonga:// handler 行。中英文界面均核对。
- 原版 TONGA 真实启动验证（2026-12-21）：
  - 在首页点击“启动 TONGA”后，EAAC 活动文件被改名为 `.bak`；欢迎页点击“开始游戏”后，发出隐藏的 `ShellExecuteA` 请求。
  - 14:59:29 Steam 收到 `steam://run/1238810//`；`EASteamLauncher.exe` 于 14:59:40 启动 BFV（PID 98800，父进程 EASteamLauncher，祖进程 steam.exe）。14:59:44 TONGA 运行时写出 `Remote control is listening on port 11790`，随后原版 UI 解锁；启动过程未出现发行平台错误对话框。
  - 该注入成功后，本启动器以“BFV 已运行且 Tonga.dll=Loaded”附加到该游戏，RCON 认证成功并解锁功能页（已运行游戏的附加路径）。
- 本启动器 0.3.1 真实端到端验证（2026-12-21）：
  - **Debug 版**：15:15:49 启动；15:15:51 禁用 EAAC 并发出隐藏启动请求；隐藏的初始 bfv.exe（PID 59724）退出后，最终 BFV（PID 464，父进程 EASteamLauncher）于 15:17:14 由 Steam 链启动；15:17:16 检测到 `Extension.Twinkle.Codec.dll`，15:17:17 注入 `Tonga.dll` 并恢复 EAAC；15:17:20 RCON 认证成功；15:17:21 功能页解锁；15:17:22 测试成功，监视器记录 `errorWindow=False`。
  - **框架依赖发布版**（`dist\Tonga-Pilot\TongaPilotLauncher.exe`）：15:19:18 启动；15:19:20 禁用 EAAC 并发出隐藏请求；最终 BFV（PID 5104，父进程 EASteamLauncher）于 15:20:40 由 Steam 链启动；15:20:43 EAAC 已恢复；15:20:47 功能页出现；测试在 86 秒时成功，监视器记录 `errorWindow=False`。
  - 两次测试的最终 BFV 窗口均为 `Battlefield™ V`，模块表包含 `Extension.Twinkle.Codec.dll` 与 `Tonga.dll`；本启动器日志记录 RCON 已连接 `127.0.0.1:11790`。Debug 测试中服务器目录刷新为 128 个房间。
- 本启动器 0.3.2 运行时滚动验证（2026-12-21）：
  - App 项目保持 `TargetFramework=net8.0-windows`，增加 `<RollForward>LatestMajor</RollForward>`。生成的运行配置仍以 `8.0.0` 为目标版本，并包含 `"rollForward": "LatestMajor"`。
  - 框架依赖发布版 `--ui-smoke-test` 默认运行在 **.NET 10.0.8**（退出码 0）；设置 `DOTNET_ROLL_FORWARD=Minor` 时运行在 **.NET 8.0.29**（退出码 0）；自包含发布版使用内置的 .NET 8.0.29（退出码 0）。
  - 框架依赖发布版在 **.NET 10.0.8** 下完成完整端到端：15:30:35 启动日志记录 `Runtime: .NET 10.0.8`；15:30:36 禁用 EAAC；15:30:37 发出隐藏启动请求；最终 BFV（PID 61140，父进程 EASteamLauncher）于 15:32:00 启动；15:32:03 检测到 Twinkle；15:32:04 注入并恢复 EAAC；15:32:07 RCON 认证；15:32:08 功能页解锁；15:32:09 测试成功（约 92 秒），`errorWindow=False`。
  - 说明：测试机已安装 .NET 10.0.8 与 .NET 8.0.29；实际选择最新主版本，.NET 9 或其他未来主版本未在该环境单独验证。
- 0.3.0 问题现象与 0.3.1 修复：
  - 0.3.0 实现以可见窗口、游戏目录作为工作目录调用 `Process.Start`，只跟踪一个 BFV 进程，并设置了固定的启动/注入等待上限。真实测试中 BFV 显示了 `Please launch the game from your distribution platform` 对话框，未完成注入。
  - 0.3.1 改为与原版 TONGA 相同的 `ShellExecuteA(0, "open", bfv.exe, "", "", SW_HIDE)`；监视线程每 200 ms 扫描所有 `bfv.exe`，检测到 Twinkle 后立即注入并恢复 EAAC；移除了固定总超时，并提供“取消等待”。上述 Debug 与发布版端到端验证均未再出现该错误窗口。
  - 原版在 mods=1 时会增加 `-dataPath "ModData\..."` 参数，在 useMaxima=1 时走 Maxima；本机原版这两项均为 0，因此本次只对齐默认客户端启动路径。
- **注入器自测**：用 [TongaPilotInjectTest.c](../../tests/TongaPilotInjectTest.c) 编译无害 DLL，运行
  `TongaPilot.Tests.exe --inject-selftest <dll>`，向同用户、无保护的 `cmd.exe` 注入成功；结果为 `Injected` 且目标模块列表出现测试 DLL。这说明 `DllInjector` 的 Win32 代码本身在普通进程上有效。
- 0.6.0 随附的 `runtime/Tonga.dll`（来自当前 `%APPDATA%\TONGA\Tonga.dll`，9,426,944 字节）SHA-256 为 `B0B155E1554CAB009686973AEA4D479A4BF5E4B1A21AABB69D99AA421F935DC8`；启动器只复制/读取，未修改其内容。
- 测试后 EAAC 活动文件（`EAAntiCheat.GameServiceLauncher.exe`）SHA-256 与测试前一致：`50B14DB983FCD4DD4240065694A31B31A77959B5E48BF8600AC17E07C7019BA6`。`Tonga.cfg` 修改时间仍为 2026-12-21 11:01:27，未被启动器改写；测试用启动器和 BFV 进程均已关闭。

### 8.4 真实验证范围与仍未确认的操作

- 真实启动、注入、EAAC 恢复、RCON 认证和功能页解锁已由本轮 Debug 与发布版端到端验证确认；“已有 Tonga.dll 加载时只附加 RCON”的路径也已通过原 TONGA 启动的游戏验证。
- 真实会话中曾从本启动器的 UI 发送过一次 Join（房间 #52481，15:03:48），运行时记录 `Launcher: join ...` 后随即 `Client: left the game (lost the connection)`；未确认成功入房。Host、updateserver、restartround、consolecmd、管理、地图轮换与服务器设置未在本次验证中确认真实游戏内效果；这些命令的命令结构与字符串类型已有 builder/mock 测试覆盖，实际效果仍取决于 TONGA 运行时状态、Rendezvous、BFV 版本和反作弊环境。
- 本实现不包含原版的 Maxima、mod（`-dataPath`）和 Frosty 启动路径；当前本机原版配置中 `useMaxima`/mods 均为 0，默认客户端路径已对齐。
- 显式只读 RCON 探测仍可用于事后检查（需 BFV + Tonga.dll 正在运行；只发送 authenticate 与客户端 keepalive，不发送游戏状态命令）：

```powershell
tests\TongaPilot.Tests\bin\Debug\net8.0-windows\TongaPilot.Tests.exe --rcon-probe
```

## 9. 已知边界和后续工作

1. **EAAC**：已按 TONGA 的方式实现临时改名处理，并完成本机真实启动/注入/恢复链路验证。仍存在的限制：BFV 已在 EAAC 保护下运行时无法对已启动进程补做；EAAC 文件被占用/权限不足时改名失败；启动器崩溃或断电时可能留下 `.bak`。
2. **真实操作范围**：启动、注入、EAAC 恢复、RCON 认证和功能页解锁已验证；Join、Host、更新/重启、控制台、管理、地图轮换与服务器设置未在本次验证中确认实际游戏内效果。
3. **运行时版本**：不同 TONGA 版本可能修改命令字段或 greeting 形状；`RconClient` 会记录被拒绝/不可解析的回复，但不会自动适配字段。
4. **主机和加入的真实行为**：本实现发送的字段与当前启动器匹配，但实际切换房间/开局还取决于运行时状态、Rendezvous、BFV 版本和反作弊环境。
5. **管理与设置**：已实现 `switchteam`、`banplayer`、`kickplayer` 的输入/确认/发送，使用手动玩家名称；地图轮换与 `ServerSettings.txt` 文本编辑也已加入，但都未在真实 TONGA 主机验证。`banlist`、`dedicated` 等未实现，没有在线玩家列表，也没有结构化的所有服务器设置控件。
6. **插件/Mod**：没有插件部署、Frosty 集成、Mod 校验或自动服务端文件同步。
7. **自更新**：没有自动更新或从官方服务下载运行时文件；使用 `Tonga.dll` 需要用户自行确认信任。
8. **链接房间解析**：依赖公共 API 的详情接口；离线/未公开房间无法解析。
9. **未签名**：发布的可执行文件没有 Authenticode 签名；Windows SmartScreen 可能提示。
10. **许可**：`Tonga.dll`、BFV、TONGA 官方服务和既有联机工具的许可仍需单独确认；本实现没有复制这些运行时文件或既有工具的源码。
11. **.NET 运行时**：框架依赖版最低目标为 .NET 8 Desktop Runtime，`LatestMajor` 会使用本机已安装的最新主版本；已验证 .NET 8.0.29 与 .NET 10.0.8，未单独验证 .NET 9 或未来版本。自包含版固定内置 .NET 8.0.29，不依赖本机 .NET，也不会随机器上安装的更高版本切换运行时。
12. **界面语言**：目前支持简体中文与 English，尚未覆盖 TONGA 支持的全部语言；语言设置只影响启动器界面，不改变 TONGA 运行时语言。底部状态栏最右侧和设置页的选择会同步。后续扩展语言时需补充内嵌字典、测试和界面文案核对。
13. **局域网路径**：LL1 目录协议依据对参考工具的公开消息观察实现，UDP 42618/游戏端口 25200；需要 Windows 防火墙允许专用网络。0.10.0 使用随附运行时补丁和 `lan-mode.bin` 绕过 Rendezvous，双方必须使用同版启动器和支持 LAN 模式的运行时。仅支持同一私有 IPv4 子网，不支持 IPv6、跨子网、绕过 EA/Steam 的完全离线模式或私有 TUN/中继。真实双机 BFV 主机/加入和进图效果尚未验证。
14. **系统原生控件外观**：0.9.4 起所有可见输入框使用 `UiTextBox` 的 HUD 切角边框（内部保留无边框原生 EDIT、cue banner、输入法与滚动），数字输入使用 `UiNumericUpDown` 的自绘微调按钮，聚焦不默认全选且文字为白色；全部下拉选择器继续使用 `HudComboBox`（透明切角、HUD 字段/箭头和文字内边距，保留原生下拉列表和可编辑字段的自动补全）；多行文本框、页面/卡片、ListView 与下拉列表滚动条在系统支持时使用深色主题。系统文件对话框、下拉列表本身和原生 EDIT 的文本输入/选择行为保留为系统行为。
15. **启动器数据位置**：`settings.json` 与 `launcher.log` 默认在启动器目录；若启动器目录不可写（例如安装在 `Program Files` 下）会回退 `%LOCALAPPDATA%\TongaPilot`，此时不会导入或写入启动器目录。旧 `%LOCALAPPDATA%\TongaLan` 的启动器文件只为迁移保留并作为备份；`Tonga.cfg`、`ServerSettings.txt`、`api-identity.pem`、`Profiles` 和 TONGA 日志属于 TONGA 运行时，继续固定在 `%APPDATA%\TONGA`，迁移启动器数据不会改变这些运行时文件。
16. **Tonga.dll 分发**：静态 `Tonga.dll` 随启动器目录附带（`runtime/Tonga.dll` -> exe 同目录），默认优先启动器目录副本，`%APPDATA%\TONGA\Tonga.dll` 仅作回退。若启动器目录缺少该文件或用户手动指定其他路径，回退行为生效；旧 AppData 副本不自动删除。启动器不修改、替换或自动下载 Tonga.dll；0.10.0 随附副本为 Tonga-Admin-V9 + LAN 补丁的维护者构建，升级必须通过 `tools/TongaLanPatch` 并同步哈希与文档。Tonga.dll 的再分发/修改许可仍需单独确认。

## 10. 参考

- [MARNE Launcher API 文档](https://marne.io/wiki/launcher-api)（页面包含旧的 `password` 字段说明；当前运行时实际使用 `m_Password`，以实现和测试为准）
- 公共目录：`https://api.marne.io/v2/games/bfv/servers`
- 运行时接口与行为约束：[TONGA 运行时接口与行为约束](../TONGA运行时接口与行为约束.md)
- 项目说明：[README](../../README.md)


## 0.19.0 Bot 行为控制开发版

基于 0.18.2 增量加入随附 Bot 插件、20 项可视化参数、双方和分队调节、插件确认应用、默认居中及恢复默认。保留既有 HUD 美术和启动流程。版本尚未发布为稳定版，真实 BFV 局内验证待完成，离线验证范围见 ../Bot行为控制.md。

## 0.20.0 Bot 上游更新与房间数量管理开发版

以 MarneBF/Tonga-Bots `main` 提交 `01304ca2a5b014244a95e9f971097a87c18716ac` 更新随附插件。两个源仓库有共同 Git 历史，行为参数增量与上游改动采用三方合并，对交火姿态和掩体偏好两处重叠改动进行组合。上游更新器按 GitHub 返回的提交号下载归档，拒绝路径穿越和超大归档，并在集成源码与上游同时改同一区域时保持原版本。

加入房间玩家面板的“新增 Bot”和“移除 Bot”。运行中的插件通过既有本机 data 目录桥接回报 Bot 名单，新增时调用现有逐个排队和目标人数维护逻辑，移除时使用当前游戏 Bot ID，并将自动目标减少一个。在线和 LAN 页面共用相同组件与认证门禁。

Debug、Release 构建、40 项离线测试、74 个 Lua 文件编译、Bot 行为模拟、桥接测试、更新下载模拟、归档穿越拒绝、合并冲突回滚和 Bot 管理对话框测试通过。真实 BFV/TONGA 房主实测尚未执行。上游 Bot 源码没有独立 LICENSE，公开分发授权仍待确认。

## 0.20.7 分队增减 Bot 开发版

新增与移除统一按数量和阵营操作，均衡分配按两队总人数选择目标。手动操作后分别维护两队人数，新增前检查含真人在内的每队 32 人上限。详见 [Bot 上游与数量管理验证记录](Bot上游与数量管理验证记录.md)。

## 0.20.8 旧版 Bot 插件升级

按数量移除前检查游戏目录的桥接及 BotManager。旧版仅支持单个 ID 时停止发送并提示退出游戏更新。启动页为此类安装提供联网更新和安装随附版两种选择。部署前校验暂存插件，避免用缺少分队移除逻辑的文件替换旧插件。
