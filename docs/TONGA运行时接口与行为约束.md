# TONGA 运行时接口与行为约束

当前代码版本为 1.3.15，最新 release 为 1.2.11。本文只保留 Tonga-Pilot 与 TONGA 运行时对接所需的行为结论和开发约束，不记录过程细节、定位地址或历史材料。LAN 流程与边界见 [局域网运行时模式](局域网运行时模式.md)，地址与构建细节见 [TongaLanPatch](../tools/TongaLanPatch/README.md)。项目整体设计见 [整体设计与实现](整体设计与实现.md)。

## 1. 运行时组成与边界

1.3.6 随附运行时在四条已确认的步兵网络提交路径及载具部署路径中过滤禁用品，包含乘员回退与额外装备列表。名单钩子解析通用 unlock 基类与独立武器分类，同时收紧两个原生布尔输出。两个输出不构成原生管理员锁定界面的完整实现。服务器校验和磁盘库存保持原样，各客户端需加载此阶段运行时。具体覆盖、界面绑定和固定游戏版本限制见 [装备禁用与部署修复](装备禁用与部署修复.md)。

- TONGA 启动器界面与 `Tonga.dll` 运行时是两个独立部分；Tonga-Pilot 替代的是启动器外壳，不替代 `Tonga.dll`。
- 运行仍依赖本机 BFV、`Tonga.dll`、Steam/EA 官方启动链（或玩家自定义的协议处理程序）和 TONGA 官方服务；启动器不包含可独立运行的服务器运行时。
- 启动器读取、展示路径并注入随发布包提供的 `Tonga.dll` 静态副本。普通启动/运行不修改运行时文件；自动更新只允许在 BFV 未运行、完整发布包和清单哈希校验通过后替换启动器安装目录中随附的 `Tonga.dll`，不得修改 `%APPDATA%\TONGA\Tonga.dll`、用户显式选择的运行时路径或 BFV 游戏目录，也不能单独下载运行时。0.10.0 起的随附副本是 Tonga-Admin-V9 加 LAN 运行时补丁的维护者构建，0.25.2 起另有专长重置修复，1.2.7 起加入 GameSettings 写入钩子，1.2.9 起加入 mainsettings 回读钩子，1.2.11 起回读按官方分类输出全部 47 项；用户改为未打补丁的副本时在线功能仍可用，但 LAN 页会检测到缺少运行时标记并拒绝 LAN 创建/加入。
- 启动器与已注入的运行时通过本机控制连接通信；用户可见的功能入口必须在本地 RCON 认证成功后解锁。
- 启动器不依赖 TONGA 源码或符号文件，也不提供 Maxima、mods、Frosty 等启动分支。

## 2. 启动与 EAAC 时序

- 只有 BFV 尚未运行时，启动器才在启动前临时禁用 EAAC：将 `EAAntiCheat.GameServiceLauncher.exe` 改名为 `.exe.bak`。
- BFV 已在 EAAC 保护下运行时，提示用户先完全退出 BFV，不对运行中的游戏追做改名。
- 启动请求通过 Steam/EA 官方协议或玩家自定义的 ASCII 协议 URI 发出：默认使用 Steam 的 `steam://run/1238810`，玩家可切换到 EA 的 `origin://launchgame/196216`，或在菜单“自定义”项输入 `customLaunchUri`（`launchMethod=custom`，要求含 `://` 协议头、无空白、拒绝 `file://`）。由 `ShellExecuteA(open, <协议 URI>, SW_SHOWNORMAL, 空参数, 空工作目录)` 交给协议处理程序创建最终游戏窗口。菜单选择只保存启动方式，必须再点击“启动游戏”才会发起协议请求。选择保存在 `settings.json` 的 `launchMethod`；检测到 EA 安装且保存为 Steam 时实际使用 EA 启动，但保留已保存的默认值；自定义 URI 无效时按安装渠道回退 Steam/EA。启动器不再直接执行 `ShellExecuteA(bfv.exe)`，启动方式细节不改变 EAAC 临时改名、注入和控制连接时序。
- 启动后每 200 ms 扫描所有 `bfv.exe`，等待 `Extension.Twinkle.Codec.dll` 后注入 `Tonga.dll`；注入失败每 500 ms 重试，等待流程不设置固定总超时。
- 取消等待会立即恢复 EAAC，但不会撤销已发出的启动请求。3 分钟复用窗口内以相同启动方式再次启动时，启动器重新临时处理 EAAC 并继续等待原请求，不重复发起启动协议请求；待复用请求记录启动方式，切换启动方式（包括切到或切出 `custom`）后不能复用旧请求，需切回原方式或等待窗口过期。复用窗口只控制是否重新发起，不是等待超时。
- 启动等待进度只显示“等待 Steam/EA 拉起 BFV、等待 BFV 初始化、等待控制端口/RCON 认证”三个阶段，不显示已等待秒数；可附加 90 秒后的非阻塞提示，不得自动取消等待。
- 注入成功、发现 `Tonga.dll` 已加载、找到已有控制 listener、取消等待、启动失败、返回启动页、断开 RCON 和关闭启动器时，都必须尝试恢复 EAAC。
- 0.31.0 起启动等待达到 90 秒、启动/连接失败或取消等待后，启动页状态卡可按需显示“清理后台进程”；只有用户明确确认后才执行。该操作结束当前会话中的 BFV、EADesktop、EASteamLauncher、EASteamAuthHelper、EALaunchHelper 和 EALauncher，并通过 Windows 服务控制管理器停止 EABackgroundService；不得结束 Steam 或 EAAC 服务，不修改或删除游戏文件。清理前取消等待、恢复 EAAC、断开 RCON/关闭功能页并清除待复用启动请求，清理后不自动重新启动游戏。
- BFV 已运行且 `Tonga.dll` 已加载时，启动器会尝试跳过注入并通过本地 RCON 附加，不关闭或重启 BFV；启动页仍只显示“启动游戏”并提示将尝试连接，不再提供“连接游戏”按钮或直接复连承诺。仅有 `Tonga.dll` 已加载但无法发现 listener 时，必须提示需要重启 BFV，不能把“已注入”当作“可重新连接”。
- 当前 TONGA 运行时在最后一个本地控制连接断开后，可能停止接受新的控制连接；关闭启动器、断开 RCON 或最后一个控制客户端退出都会触发该行为。真实测试中即使系统仍显示 11790 处于监听，新客户端也可能收不到认证响应或被拒绝，因此重新打开启动器只能尝试附加，失败后必须完全退出 BFV 后重新启动。
- 原版启动器在连接成功后才允许主机和服务器浏览器入口；Tonga-Pilot 以本地 RCON 认证成功作为等价门禁，且把原版“开始 TONGA → 开始游戏”合并为“启动游戏”。
- 原版 EAAC 恢复入口包括返回欢迎页、返回服务器浏览器、返回主机页和退出；Tonga-Pilot 保持相同语义。
- 不自动重试认证失败；本地控制连接丢失会重新锁定功能页。

## 3. 本地控制协议约束

- 帧格式：4 字节小端长度前缀 + JSON 字节，长度包含末尾 NUL；回复兼容带或不带 NUL。
- 认证字段：`m_Password`，值为 `rcon_pass + "w1@f._KDSFXV"` 的 UTF-8 SHA-256 小写十六进制。
- 公开接口文档中的旧字段 `password` 不再作为实现依据；以当前实现和测试为准。
- 请求命令中所有标量值使用 JSON 字符串，包括嵌套的房主规则快照。布尔标志使用 `"0"` / `"1"`，百分比使用十进制整数字符串。随附 TONGA 的原生 JSON 解析器对 `false` 字面量抛出异常，不能直接发送 JSON 布尔值来禁用规则。回复的布尔值和数值保持原格式。
- 主机加入密码使用 `server` 命令的 `m_Password`，不是 `m_ServerPassword`。
- 当前 BFV Tonga-Admin-V9 没有可用的 `lanclient` 命令；0.10.0 的 LAN 模式通过随附 `Tonga.dll` 的 LAN 运行时补丁和 `lan-mode.bin` 实现，启动器仍发送原有 `client` / `server` 命令。不要把 BF1/MARNE 的 `lanclient` 字段套到 BFV 运行时上。
- 本地控制端口优先使用配置中的显式端口；否则按最近日志的控制端口、`lanip` 末尾端口、BFV 唯一 LISTEN 端口的顺序发现。`rcon_port` 不作为本地控制端口。
- 认证后每 10 秒发送 keepalive；认证失败不自动重试。
- 认证首响应等待超时默认 10 秒，可在“设置与诊断”中配置为 1–60 秒；超时按连接失败处理，不自动重试。
- 运行时还会周期性主动推送 `clientstate`、`modlist`、`playerstats`、`switchteam` 等状态/事件消息（本机实测约每 2 秒一对 `clientstate`/`modlist`）。启动器不把这些重复推送当作命令回复逐条写入日志：同一摘要首次记录，之后每 60 秒最多记录一行并注明被抑制条数；控制台页面隐藏时不执行逐条 UI 追加。
- 认证初期/后续的 `settings` 与 `mainsettings` 结构化状态由 `RconClient.ConnectAsync` 接受的消息处理器在认证等待完成前交付；启动器解析 `settings`、`mainsettings.settings` 和顶层分组三种已观察候选形状，未知字段保留为差异/未知项，不用本地配置覆盖正在编辑的草稿，也不把未收到消息当成“当前为空”。
- 运行时对 `consolecmd`/`serversettings` 的回复包含 `command=consoleval` 或 `command=error` 及 `m_Value`。启动器把这些回复保存在内存中，服务器设置页在应用后显示最近一条；不把 `m_Value` 写入日志，避免控制台命令中的敏感内容进入日志文件。`serversettings` 会按行执行：普通 raw/console 行交给原运行时，`GameSettings.<SettingName>` 行由随附运行时的 GameSettings 钩子写入 BFV 的 GameSettings 树；运行时日志会分别记录每行成功或失败。回读方面，随附运行时在 `mainsettings` 序列化前注入 `official` 分组，按启动器官方分类 `official/{classes,gadgets,other,rules,vehicles,weapons}` 返回全部 47 个官方设置（布尔和规则数值）；旧版 `misc`/`scales`/`weapons`/`vehicles`/`kits` 分组保留，供旧运行时兼容。房间创建和开始地图共用 `HostStartSequence`，在发送开图请求前捕获、校验并保存完整规则。保存失败或 LAN 准备失败时不发送 `server`。运行时仍按 `server`、`serversettings` 的顺序执行，随后等待新的完整 `mainsettings`，逐项比较全部 52 个定义。默认等待 10 秒，超时、缺失、不同值和断线会产生明确失败结果。已经发送开图请求后，规则失败不会撤销该请求，也不会仅因回读失败丢弃房间控制和 LAN 广播。地图加载是异步的，该流程没有进图前完整应用保证。
- 在线和局域网房间控制页的共用玩家面板解析以下推送字段：`playerstats` 的 `m_Name`、`m_Rank`、`m_Kills`、`m_Deaths`、`m_Score`、`m_Latency`；`switchteam` 的 `m_Name`、`m_TeamId`；`removeplayer` 的 `m_Name`。观察不到同步查询完整玩家名单的命令，因此名单只依赖推送；`playerstats` 不携带队伍，队伍只在收到 `switchteam` 后更新。面板还读取 `clientstate` 的 `m_Level`、`m_Mode` 作为当前地图/模式，用于映射队伍标记（`TeamId=1` 为同盟国，`TeamId=2` 为轴心国；具体阵营由关卡资源决定，普通路径与美军变体分别映射）。未收到或无法识别时只显示中性的“同盟国/轴心国”，不得跨运行时版本把这些字段当作固定契约。
- 协议字段、命令集合和 greeting 形态可能随 TONGA 版本变化；不要把固定地址、固定端口或固定消息形态当成跨版本契约。
- 在线加入命令没有与 `client` 一一对应的成功回复。启动器显示“已发送加入请求”或“已发送观战请求”，保持本地会话用于退出和控制台导航，不据此宣称游戏已经连接。

### 开图与规则确认的边界

- 项目通过 TONGA 本机控制传递规则，随附运行时调用 BFV 的原生设置覆盖函数。房主权限保持不变。项目没有实现 EA 社区游戏管理员服务 API。
- `server` 携带 `m_TPRulesV1`，由目录生成 49 个独立键。布尔值使用正向的 `"0"` / `"1"`，数值使用整数百分比字符串。随附运行时仅在服务器初始与刷新批次导出、房主初始化、服务器接收设置及服务器刷新绑定的路径应用快照。`serversettings` 更新快照并保留兼容文本，未知行和没有对应节点的扩展项只走原路径。`client` 清除快照，普通服务器和专用服务器的流程独立。
- 无房间时执行完整规则曾触发 BFV 闪退，历史记录见 1.2.11 开发说明。当前完整规则发布器包含直接解引用多个设置对象的路径，因此不将两条命令简单交换顺序。
- 确认只接受本次订阅后收到的完整 `mainsettings`，不使用缓存 greeting 或普通 `settings`。数值比较保留原始精度并容忍浮点表示误差，显示层仍按整数百分比展示。缺失或不同值会继续等待至超时。 官方字段缺失时，旧别名仅用于展示。运输载具的陆上与水上节点都存在且相同时才输出统一值。
- 这是本机设置值核对。协议没有请求编号，迟到的旧同值消息不能与新消息严格区分。未知自定义行、远端复制、引擎消费时机、客户端列表锁和游戏内实际效果不由此确认。
- 中心外壳通过中立服务串行化开图与规则应用，期间拒绝其他页面控制命令交错，返回大厅等待该操作结束。运行时 keepalive 不受此锁影响。断线后的延续流程不得重新建立房主界面状态。

## 4. 公共目录与外部服务

- 公共目录基址为 `https://api.marne.io/`，服务器列表接口为 `/v2/games/bfv/servers`，支持分页；房间详情按房间号查询。当前详情响应的顶层 `settings`/`playerList` 可能也在 `details` 中重复出现；`playerList` 条目只有 `name` 和 `team`，已知 1/2 分列，其他队伍单独显示。`settings` 使用公共字段名，子弹伤害、兵力、重生和载具重生为倍率，回合时限直接使用百分比。详情页可见时每 30 秒刷新并保留最近成功数据。公共规则映射使用 `PublicRoomSettingsCatalog`，不得直接套用 RCON 运行时字段的极性或单位；详情未提供的字段不得用本地 profile 推断。加入后公共目录不会因此补充击杀、阵亡或延迟字段。
- 运行时或官方工具还可能使用 `rendezvous.marne.io`、服务器身份文件和请求签名等机制；启动器自身只实现公共目录读取和本地控制，不实现私有会合、私有中继或请求签名。0.10.0 LAN 模式由随附运行时补丁使用本地会话密钥绕过 Rendezvous，不是启动器实现了 Rendezvous 协议。
- `tonga://<房间号>/<0 或 1>` 由启动器解析为房间链接；启动器不注册系统协议处理程序，也不读写 `HKCU\Software\Classes\tonga`。
- Longa/LongaLocal/Friends 等外部工具只作为兼容性背景：它们仍依赖 TONGA 官方会合或服务，不代表离线运行方式；启动器不复用其私有 TUN/路由代码。
- TongaFriends、Tonga-Bots、AllPages 等是独立工具或插件，不属于启动器运行时依赖，也不作为本项目的插件/Mod 部署机制。
- 公共目录的 `tickRate` 在原版启动器中按 0/1/2 显示为 30/60/144 Hz；启动器列表沿用该映射，其他正数按 Hz 显示，不改变本地主机设置或发送的协议值。本地房间设置的刷新率为固定下拉选项 30/60/144 Hz，发送的 `m_Tickrate` 为对应数值；局域网 LL1 Offer 的 tickRate 范围为 0–144。
- 公共目录的 `natType` 在原版启动器中显示为信号格：0/1 为绿色三格、2 为橙色两格、3 为红色一格。启动器在线列表沿用该显示，只呈现目录返回值，不把 NAT 列当作本地 NAT 检测或可加入保证；局域网 LL1 Offer 没有 NAT 字段，不显示 NAT 列。
- 服务器列表延迟由启动器本地测量，不是公共目录字段：在线为可见行主机的近似 ICMP 往返（1 秒超时、30 秒缓存），局域网为现有 LL1 Query→Offer 往返；无结果/无响应显示 `—`，不附加防火墙/代理屏蔽提示，也不作为游戏端口可达性或可加入保证。

## 5. 配置文件与数据约束

- `%APPDATA%\TONGA\Tonga.cfg`、`%APPDATA%\TONGA\logs\*-TONGA.log`、`%APPDATA%\TONGA\ServerSettings.txt`、`%APPDATA%\TONGA\Profiles`、`api-identity.pem` 等属于 TONGA 运行时，位置固定，不随启动器数据目录迁移。启动器的规则、房间默认值和日志不依赖迁移这些运行时文件。
- `%APPDATA%\TONGA\lan-mode.bin` 是 0.10.0 启动器与 LAN 补丁运行时共享的 312 字节短期会话文件：启动器写入（15 分钟过期），运行时在工作线程启动时读取；在线 Rendezvous 路径不会读取或写入该文件。
- `Tonga.cfg` 的 `preround` 兼容视图仍按原版 `NO_PREROUND` 语义解析（`1` 表示禁用准备阶段），但不再是启动器主机默认值的来源。启动器使用 `ServerSettingsProfile` 中的 `Game.DisablePreRound`，通过 `HostSettingsRuleSync` 映射到 `HostSettings.DisablePreRound`；原版切换运行中的准备阶段时会发送 `consolecmd` 的 `Game.DisablePreRound 1/0`。
- 启动器不再自动读写 `ServerSettings.txt`；服务器规则保存在 `%LOCALAPPDATA%\TongaPilot\profiles\server-settings.json`。0.18.0 起界面按 BFV 官方社区游戏 6 类展示 47 个官方项并全部可编辑；1.2.11 起 47 项均有官方分类回读；profile 共保存 52 项（47 官方 + 5 扩展），目录和 profile 仍保留 5 个 Tonga 扩展项；0.18.2 起右侧面板不再显示扩展区，1.2.0 起仅 `SyncedBFSettings.EnableGadgets` 作为配备总开关例外显示，`Game.DisablePreRound` 由房间设置左侧复选框维护，其余扩展字段只能通过 profile JSON 修改。所有官方设置通过 BFV 官方 GameSettingNode 的 `GameSettings.*` 镜像键发送，并由官方分类字段回读；指南针、运输载具、水上载具以及此前 17 个仅有 raw/GameSettings 键的项都已纳入。旧 TONGA 字段保留为兼容别名，legacy 行仍继续发送。0.17.0 起移除原始文本分类、原始文本编辑和旧 `ServerSettings.txt` 导入入口；`ServerSettingsStore`/`ServerSettingsDocument` 仅保留为 Core 兼容 API。`Tonga.cfg` 主机字段仍可在设置页显式导入，且不导入加入密码或 RCON 密码。`Tonga.cfg` 仅保留 RCON 凭据窄写入（保留未知字段）。`Tonga.dll` 的文件位置与运行时数据根无关；运行时数据仍使用 `APPDATA`，日志的 `TONGA_LOG_DIR` 覆盖不属于配置隔离方案。
- 0.17.0 从服务器设置目录移除机械巨兽、精英兵种、制式步枪、单动式步枪、无上限弹匣、永久迷雾、地图投票、延迟锁定、观战延迟和队伍平衡等战地一遗留项；旧 profile 在加载时会清理这些键，运行时若仍上报这些字段只作为未知字段保留。0.18.0 的官方分类只是启动器展示模型；1.2.11 起来自运行时的官方分类字段按 `official/{classes,gadgets,other,rules,vehicles,weapons}` 输出，旧 `misc`/`scales`/`weapons`/`vehicles`/`kits` 五组字段继续存在并作为兼容别名。`RuntimeSettingsSnapshot` 按 `ByRuntimeKey` 解析当前 52 个有结构化字段的可编辑项（47 官方 + 5 扩展），不再有官方 raw-only 项。1.2.0 实测确认旧版 `weapons/self-loading rifles` 字段跟随 `SyncedBFSettings.EnableSemiAutoRifle`，`weapons/single-action rifles` 跟随 `EnableSingleActionRifle`，`weapons/class gadgets` 跟随 `EnableGadgets`；这些旧字段在 1.2.11 起仅作为兼容别名。官方分类字段使用独立的 GameSettingNode 名称（如 `Generic_EnableSemiAutoRifles`、`Generic_EnableSelfLoadingRifles`），可区分半自动步枪和自动装填步枪。`recon/scouts` 等尚存疑的映射保留标注。`Game.DisablePreRound` 默认启用，房间名称缺省为 `TongaPilot` + 四位随机数字。
- 在线和局域网房主“关闭房间”在清理启动器会话前发送 `consolecmd` `disconnect`，并等待运行时返回 `error`；若被拒绝则重试 TONGA 的 `Key Value` 形式 `disconnect 1`。两种命令形状都有离线测试；发送失败不会阻止启动器关闭房间。
- 原版 TONGA 启动器的 `ticketcount` 与 `roundtime` 都使用 0–300% 的滑块；`ticketcount` 为 0 时界面显示 `UNLIMITED`，`roundtime` 为 0 时显示 `0 %`。1.2.0 起 `roundtime` 按 BFV 官方 Toolbox 扩展到 0–500%，其余规则仍为 0–300%；房间设置页和服务器规则页拖动按 10% 吸附，规则页保留 1% 数值输入。`RuntimeSettingsSnapshot` 接受回合时限的 500 回读。三个重叠值通过 `HostSettingsRuleSync` 在主机表单与规则 profile 间共用。
- 只有 RCON 凭据窄写入等明确操作会更新 `Tonga.cfg`，必须保留未知字段及其原 JSON 类型；只更新明确修改的键。
- 启动器自有数据默认位于 `%LOCALAPPDATA%\TongaPilot`：`settings.json`、`profiles\room.json`、`profiles\server-settings.json` 和 `logs\launcher.log`；不再探测程序目录写权限，显式便携数据目录仅作为 API/调用方选项保留。
- 首次启动可从旧程序目录和 `%LOCALAPPDATA%\TongaLan` 导入缺失的启动器文件，并保留旧文件；旧 `settings.json` 的 map/mode/UseProxy 迁移到房间 profile。不复制 `Tonga.cfg`、`ServerSettings.txt` 或运行时身份/状态文件。
- 日志不得记录 RCON 密码、完整认证帧或完整 RCON JSON 负载。

## 6. 版本兼容与开发约束

- 运行时版本、公开目录结构、登录/会合状态和游戏版本都可能变化；协议相关的修改必须保留命令构建测试和 mock RCON 测试。
- 不要把历史定位地址、函数名、固定端口或内部标志位写入新代码；版本适配应通过显式字段、可配置路径和日志诊断完成。
- 地图轮换、服务器设置、管理命令等文本/字段格式以当前运行时接口和命令构建代码为准。
- 公共目录可能返回部分页或房间下线；列表实现必须保留分页、去重、部分失败提示和详情刷新。
- 局域网运行时模式当前面向同一私有 IPv4 子网，需要双方使用同版 Tonga-Pilot 与支持 LAN 模式的运行时；会话密钥由 LL1 广播的房间 ID 派生，不构成秘密交换。0.14.0 起 LL1 Offer 为 v2 格式，仅当前版本互相兼容；字段、限制与旧版不兼容边界见 [局域网运行时模式](局域网运行时模式.md)。不要把它描述为跨子网、完全离线或完整 LAN 路由方案。
- 专长重置属于随附运行时的本地配装流程。0.25.3 只处理游戏专长页发出的重置请求。关闭弹窗、预览装备和刷新列表均不触发重置。转交原请求前后须核对同一棵树、资产和实例，无法唯一定位时跳过本地清空。等级、解锁、存档格式与原有刷新回调保持不变。
- 与官方运行时交互的功能，优先使用公开 API、本地 RCON 和明确的本机文件。除随附的 [TongaLanPatch](../tools/TongaLanPatch/README.md) 外，不要通过注入修改运行时内部状态来实现启动器功能；LAN 补丁依赖 Tonga-Admin-V9 的固定 RVA，升级基线时必须重新逆向确认并更新文档与哈希，不能在未知版本上直接套用偏移。

## Bot 插件控制

0.20.7 的房间面板通过本机文件桥接发送 `add <数量> <队伍>` 或 `remove <数量> <队伍>`。队伍编号 0、1、2 依次对应均衡分配、同盟国、轴心国。移除回复为 `removed=总数|同盟国数量|轴心国数量`，启动器校验合计值与指定阵营。旧版单参数 `remove <ID>` 仅供兼容。

0.20.8 在按数量移除前检查目标插件的 LauncherBridge 和 BotManager 是否调用及实现 RemoveCount。检测到旧版时不发送请求，也不会将移除数量作为 ID 重试。该检查针对磁盘上的源码，已加载的插件仍需退出 BFV 并重新开局才能更新。

0.19.0 起 Bot 行为控制通过显式安装的 Lua 插件与当前插件 data 目录交换，不向 consolecmd 发送 !bots 聊天命令，不增加或假定 RCON 插件控制接口。0.20.0 在同一授权本机桥接上增加 Bot 列表、按队伍新增和单体移除。1.3.4 将上游更新改为先刷新纯上游基线，再按固定三类功能定义生成集成插件并安装。收到与本次请求关联的成功回复后才展示操作结果。首次安装与更新需重新创建房主对局，暂停、超时或未加载插件时提示未确认。Tonga.dll 保持原字节内容。协议及离线覆盖见 [Bot 行为控制](Bot行为控制.md)。
