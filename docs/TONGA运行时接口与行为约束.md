# TONGA 运行时接口与行为约束

当前代码版本为 1.5.2（最新 release 为 1.5.1）。本文只保留 Tonga-Pilot 与 TONGA 运行时对接所需的行为结论和开发约束，不记录过程细节、定位地址或历史材料。LAN 流程与边界见 [局域网运行时模式](局域网运行时模式.md)，地址与构建细节见 [TongaLanPatch](../tools/TongaLanPatch/README.md)。项目整体设计见 [整体设计与实现](整体设计与实现.md)。

## 1. 运行时组成与边界

随附运行时在四条已确认的步兵网络提交路径保留禁用品，供原生服务器校验。载具部署、乘员回退与额外装备沿用独立过滤。1.3.17 修正名单输出层级，将禁用状态写入原生 LockedByRules 属性并禁止选择，保留条目原有显示、拥有和已装备状态。同时为 TONGA 会话补齐原生限制界面的状态输入，让原生资源逻辑决定列表、槽位及部署提示。该输入不授予管理员身份，不修改 EA presence、服务器校验或磁盘库存。各客户端需加载此阶段运行时。具体覆盖、界面绑定和固定游戏版本限制见 [装备禁用与部署修复](装备禁用与部署修复.md)。

- TONGA 启动器界面与 `Tonga.dll` 运行时是两个独立部分；Tonga-Pilot 替代的是启动器外壳，不替代 `Tonga.dll`。
- 运行仍依赖本机 BFV、`Tonga.dll`、Steam/EA 官方启动链（或玩家自定义的协议处理程序）和 TONGA 官方服务；启动器不包含可独立运行的服务器运行时。
- 启动器读取、展示路径并注入随发布包提供的 `Tonga.dll` 静态副本。普通启动/运行不修改运行时文件；自动更新只允许在 BFV 未运行、完整发布包和清单哈希校验通过后替换启动器安装目录中随附的 `Tonga.dll`，不得修改 `%APPDATA%\TONGA\Tonga.dll`、用户显式选择的运行时路径或 BFV 游戏目录，也不能单独下载运行时。0.10.0 起的随附副本是 Tonga-Admin-V9 加 LAN 运行时补丁的维护者构建，0.25.2 起另有专长重置修复，1.2.7 起加入 GameSettings 写入钩子，1.2.9 起加入 mainsettings 回读钩子，当前回读按六类输出 49 个独立原生字段；用户改为未打补丁的副本时在线功能仍可用，但 LAN 页会检测到缺少运行时标记并拒绝 LAN 创建/加入。
- 启动器与已注入的运行时通过本机控制连接通信；用户可见的功能入口必须在本地 RCON 认证成功后解锁。
- 启动器不依赖 TONGA 源码或符号文件，也不提供 Maxima、mods、Frosty 等启动分支。

## 2. 启动与 EAAC 时序

- 只有 BFV 尚未运行时，启动器才在启动前临时禁用 EAAC：将 `EAAntiCheat.GameServiceLauncher.exe` 改名为 `.exe.bak`。
- BFV 已在 EAAC 保护下运行时，提示用户先完全退出 BFV，不对运行中的游戏追做改名。
- 启动请求通过 Steam/EA 官方协议或玩家自定义的 ASCII 协议 URI 发出：默认使用 Steam 的 `steam://run/1238810`，玩家可切换到 EA 的 `origin://launchgame/196216`，或在菜单“自定义”项输入 `customLaunchUri`（`launchMethod=custom`，要求含 `://` 协议头、无空白、拒绝 `file://`）。由 `ShellExecuteA(open, <协议 URI>, SW_SHOWNORMAL, 空参数, 空工作目录)` 交给协议处理程序创建最终游戏窗口。菜单选择只保存启动方式，必须再点击“启动游戏”才会发起协议请求。选择保存在 `settings.json` 的 `launchMethod`；安装类型按路径匹配 Steam 库、EA 注册表/常见目录与 Epic 启动器清单，分别归为 Steam、EA、Epic（未命中为 Unknown）；检测到 EA 或 Epic 安装且保存为 Steam 时实际使用 EA 启动（Epic 版同样通过 EA 协议启动），但保留已保存的默认值，EA/Epic 安装下 Steam 不可选；自定义 URI 无效时按安装类型回退 Steam/EA。启动器不再直接执行 `ShellExecuteA(bfv.exe)`，启动方式细节不改变 EAAC 临时改名、注入和控制连接时序。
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
- 运行时对 `consolecmd`/`serversettings` 的回复包含 `command=consoleval` 或 `command=error` 及 `m_Value`。回复仅保存在内存中，不记录完整负载。启动器的规则请求只发送 49 个选定的 `GameSettings.*` 键，未知导入行仅供导出。随附运行时将它们写入已有节点，并通过 `official/{classes,gadgets,other,rules,vehicles,weapons}` 分类返回 49 项。旧分组保留用于显示，不能补足严格确认。房间创建和“开始下一回合”共用 `HostStartSequence`，先捕获、校验和保存快照，再随 `server` 请求发送。运行时在服务器初始批次导出前应用快照。随后 `serversettings` 更新与核对同一份规则，等待新的完整 `mainsettings`。默认等待 10 秒，缺失、不同值、超时和断线都不能通过确认。开图后失败会保留房间控制并说明请求已经发送，不自动撤销设置。
- 房间及地图轮换共用 [BattlefieldModeCatalog](../src/TongaPilot.Core/BattlefieldModeCatalog.cs)。按游戏数据版本 3635338 的 `Gameplay/MP/GameModeConfig` 和各关卡 `description` 中 `LevelDescriptionInclusionCategory` 的 `GameMode` 列表，核对启动器支持的 24 条关卡路径与 17 个模式标识，共 151 个组合。两个阵营版本分别计数。仅出现于模式总表的名称、每周活动的轮换子集和 `OverallGameMode` 分类均不能单独证明某个组合可用。
- `GrandOperation` 是上层分类。六份行动配置里的 `OperationsBattle` 逐日指定关卡和具体模式。启动器按单局选择空降、最终之战或最终孤战，其他阶段的征服、突破模式、前线和突袭从各自分类进入。不开启自动多日流程，也不发送 `GrandOperations0`。汉努行动专用阿拉斯使用 `MP_GOps_Chapter2_Arras`，普通阿拉斯不能代替它。
- 玩法名称取模式 `NameSID` 对应的 `Localization/fs_cn_loc` 和 `fs_us_loc` 文本，地图名取关卡的 `LevelDescription.Name`。同名的前线按配置人数区分。普罗旺斯关卡额外声明的 `Conquest1` 没有对应的随附运行时模式条目，选择器使用 `Conquest0`。

| 分类 | 具体模式与支持的关卡路径数 |
| --- | --- |
| 大规模行动 | 空降 `Airborne0` 7，最终之战 `FinalStand0` 6，最终孤战 `FinalStandAlone0` 4 |
| 前哨 | `Outpost0` 7 |
| 前线 | 32 人 `FrontlinesMedium0` 11，64 人 `Frontlines0` 3 |
| 抢攻 | `Domination0` 16 |
| 突破模式 | `Breakthrough0` 21 |
| 突袭 | `Rush0` 9，突袭模式（大型）`RushLarge0` 1 |
| 团队死斗 | `TeamDeathMatch0` 22 |
| 小队征服 | `SquadConquest0` 17，小队征服锦标赛 `SquadConquestTMNT0` 3 |
| 征服 | `Conquest0` 21 |
| 火线风暴 | `DakarSolo0`、`DakarDuo0`、`DakarSquad0` 各 1，均为半岛 `DK_Norway` |

- 在线和局域网房间控制页的共用玩家面板解析以下推送字段：`playerstats` 的 `m_Name`、`m_Rank`、`m_Kills`、`m_Deaths`、`m_Score`、`m_Latency`；`switchteam` 的 `m_Name`、`m_TeamId`；`removeplayer` 的 `m_Name`。观察不到同步查询完整玩家名单的命令，因此名单只依赖推送；`playerstats` 不携带队伍，队伍只在收到 `switchteam` 后更新。随附运行时对只发送 `playerstats` 的两条路径补发同一玩家当前的 `switchteam`，因此自动和手动进入下一回合后的统计更新也会刷新队伍，而不再只依赖原生换边回调触发消息。面板还读取 `clientstate` 的 `m_Level`、`m_Mode` 和可选的 `m_Team1Faction`、`m_Team2Faction`。随附运行时在关卡加载后从 `LevelData.LevelDescription` 的 `VeniceGameplayLevelDescriptionComponent` 读取真实 `DefaultTeam1Faction` / `DefaultTeam2Faction`，仅当缓存关卡路径与当前 `m_Level` 一致时才附带这两个整数字段。启动器按数值映射阵营（1 日军、2 英军、3 德军、4/5 美军），不按地图名推断；缺失、非法或未知值只显示中性的“队伍 1/队伍 2”，不得跨运行时版本把这些字段当作固定契约。
- 房间参数卡的地图预览以已提交的房间目标为主来源，只有归一化后与目标关卡一致的 `clientstate` 才确认“当前地图”；进图或开始下一回合后的大厅/加载阶段值（如 `FrontEnd`）不得覆盖目标缩略图、地图名和模式。
- 协议字段、命令集合和 greeting 形态可能随 TONGA 版本变化；不要把固定地址、固定端口或固定消息形态当成跨版本契约。
- 在线加入命令没有与 `client` 一一对应的成功回复。启动器显示“已发送加入请求”或“已发送观战请求”，保持本地会话用于退出和控制台导航，不据此宣称游戏已经连接。

### 开图与规则确认的边界

- 项目通过 TONGA 本机控制传递规则，随附运行时调用 BFV 的原生设置覆盖函数。房主权限保持不变。项目没有实现 EA 社区游戏管理员服务 API。
- `server` 携带 `m_TPRulesV1`，由目录生成 49 个独立键。布尔值使用正向的 `"0"` / `"1"`，数值使用整数百分比字符串。随附运行时仅在服务器初始与刷新批次导出、房主初始化、服务器接收设置及服务器刷新绑定的路径应用快照。`serversettings` 更新同一份 49 项快照并发送 49 行原生文本，旧别名与未知行不会由规则面板发送。`client` 清除快照，普通服务器和专用服务器的流程独立。
- 无房间时执行完整规则曾触发 BFV 闪退，历史记录见 1.2.11 开发说明。当前完整规则发布器包含直接解引用多个设置对象的路径，因此不将两条命令简单交换顺序。
- 确认只接受本次订阅后收到的完整 `mainsettings`，不使用缓存 greeting 或普通 `settings`。数值比较保留原始精度并容忍浮点表示误差，显示层仍按整数百分比展示。缺失或不同值会继续等待至超时。 官方字段缺失时，旧别名仅用于展示。运输载具的陆上与水上节点都存在且相同时才输出统一值。
- 这是本机设置值核对。协议没有请求编号，迟到的旧同值消息不能与新消息严格区分。未知自定义行、远端复制、引擎消费时机、客户端列表锁和游戏内实际效果不由此确认。
- 中心外壳通过中立服务串行化开图与规则应用，期间拒绝其他页面控制命令交错，返回大厅等待该操作结束。运行时 keepalive 不受此锁影响。断线后的延续流程不得重新建立房主界面状态。

## 4. 公共目录与外部服务

- 公共目录基址为 `https://api.marne.io/`，服务器列表接口为 `/v2/games/bfv/servers`，支持分页；房间详情按房间号查询。启动器通过 `TongaApiClient.GetServerPageAsync` 按页读取并校验分页元数据：`DefaultPageSize=50`，先显示第 1 页（50 项、按房间号去重），再在后台顺序加载后续页直到 `hasNext=false`，每页到达都合并到本地已加载集合并更新筛选项/分页；本地不设页数上限，只有服务端分页结束或请求失败才停止。当前详情响应的顶层 `settings`/`playerList` 可能也在 `details` 中重复出现；`playerList` 条目只有 `name` 和 `team`，已知 1/2 分列，其他队伍单独显示；顶层与 `details` 的 `playerList` 可能是空字符串（无名单）或数组，非数组形状按无名单处理，空字符串不会导致详情解析失败。详情顶层 `rotation` 与 `modList` 可能是对象数组、旧字符串或缺失，`ServerInfo` 以 `JsonElement` 原样接收而不参与业务消费，避免详情反序列化因数组形状失败；列表接口不带二者。`settings` 使用公共字段名，子弹伤害、兵力、重生和载具重生为倍率，回合时限直接使用百分比；准备阶段键为 `misc/disable pre-round`（旧 `preround` 不作为当前字段）。详情页可见时每 30 秒刷新并保留最近成功数据；点击参战或观战时先按房间号重新读取最新详情并按最新 `password` 状态询问，读取失败或房间已下线时停止加入。切换房间时取消上一房间的在途详情请求，响应还必须匹配当前请求版本和房间号，避免旧房间详情覆盖新房间。`RoomRulePresentation` 以启动器 49 项 BFV 定义、分组和单位发起读取：`PublicRoomSettingsCatalog` 只把 31 条已确认旧版别名映射到对应 BFV 键（含套件交叉命名和 `weapons/class gadgets`→`Gadgets_EnableGadgets`、`weapons/explosives`→`Gadgets_EnableExplosives` 的分组迁移），不得仅按 Tonga 分组同名猜值；未映射或无值的项显示 `——`，不用本地 profile 推断。加入后公共目录不会因此补充击杀、阵亡或延迟字段。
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
- `Tonga.cfg` 的 `preround` 兼容视图继续按 `NO_PREROUND` 语义解析，1 表示禁用准备阶段。当前准备阶段默认值保存于 `LauncherRoomProfile.DisablePreRound`。创建在线或局域网房间以及开始下一回合时，统一流程先通过 `consolecmd` 发送 `Game.DisablePreRound 1/0`，再发送包含相同 `m_DisablePreRound` 的开图请求，显式覆盖同一游戏进程保留的值。所有请求在首个异步等待前捕获本次输入。仅保存本地设置不发送该指令，同步指令发送失败或取消时不继续开图。该值不占用 49 项规则字段，规则回读结果不代表独立房间参数的确认。
- 服务器规则保存于 `%LOCALAPPDATA%\TongaPilot\profiles\server-settings.json`，schema 2 只保存 49 个原生键。六类数量为 4、10、12、5、5、13，44 项布尔与 5 项数值。旧 JSON 和文本别名仅用于输入迁移。启动器不自动读写旧 `ServerSettings.txt`，Core 保留文件兼容 API。未知自定义行仅供导出。`Tonga.cfg` 主机字段可在设置页显式导入，不导入加入密码和 RCON 密码。配置仅保留 RCON 凭据的窄写入，运行时数据根继续使用 `APPDATA`。
- 规则目录没有机械巨兽、精英兵种、制式步枪、地图投票等战地一遗留项。旧运行时分组只供兼容显示，严格确认仅采用原生分类。运输载具使用陆上、水上两个独立节点，不合并为逻辑与。手榴弹仅占一个节点。配备总开关与爆炸物位于配备分类。旧两项 spotting 扩展从规则目录移除，小地图显示字段保留。完整键、类型、单位和迁移优先级见 [服务器设置字段映射](服务器设置字段映射.md)。
- 在线和局域网房主“关闭房间”在清理启动器会话前发送 `consolecmd` `disconnect`，并等待运行时返回 `error`；若被拒绝则重试 TONGA 的 `Key Value` 形式 `disconnect 1`。两种命令形状都有离线测试；发送失败不会阻止启动器关闭房间。
- 原版 TONGA 启动器的 `ticketcount` 与 `roundtime` 都使用 0–300% 的滑块；`ticketcount` 为 0 时界面显示 `UNLIMITED`，`roundtime` 为 0 时显示 `0 %`。1.2.0 起 `roundtime` 按 BFV 官方 Toolbox 扩展到 0–500%，其余规则仍为 0–300%；房间设置页和服务器规则页拖动按 10% 吸附，规则页保留 1% 数值输入。`RuntimeSettingsSnapshot` 接受回合时限的 500 回读。兵力值与回合时限通过 `HostSettingsRuleSync` 在主机表单与规则 profile 间共用。
- 只有 RCON 凭据窄写入等明确操作会更新 `Tonga.cfg`，必须保留未知字段及其原 JSON 类型；只更新明确修改的键。
- 启动器自有数据默认位于 `%LOCALAPPDATA%\TongaPilot`：`settings.json`、`profiles\room.json`、`profiles\server-settings.json` 和 `logs\launcher.log`；不再探测程序目录写权限，显式便携数据目录仅作为 API/调用方选项保留。
- 首次启动可从旧程序目录和 `%LOCALAPPDATA%\TongaLan` 导入缺失的启动器文件，并保留旧文件；旧 `settings.json` 的 map/mode/UseProxy 迁移到房间 profile。不复制 `Tonga.cfg`、`ServerSettings.txt` 或运行时身份/状态文件。
- 日志不得记录 RCON 密码、完整认证帧或完整 RCON JSON 负载。

### 载具自定义

- **列表恢复**。机鼻图案、涂装、炮塔装饰和底盘装饰共用载具外观列表。随附运行时沿用武器列表的失败处理，只在当前请求失败且页面、类型和绑定仍然匹配时，调用游戏原有筛选逻辑重新处理该页候选。筛选为空或请求已替换时交回原逻辑。该过程不读取或写入配装存档。
- **本地保存**。运行时确认库存更新后，按载具资产和外观槽位记录选择或清除操作。存档在 `%LOCALAPPDATA%\TongaPilot\VehicleAppearance-A.bin` 和 `VehicleAppearance-B.bin` 之间轮写，写后回读校验。两个文件独立于 `%APPDATA%\TONGA\Profiles\LoadoutV6-*.bin`，不改变士兵存档的字段和格式。
- **恢复条件**。库存重建时读取最新有效副本，按资产重新匹配当前库存，保留房间中已有的选择。已清除、缺失、无法唯一匹配或槽位已满时跳过。恢复只更新本地库存元数据，不提交网络保存请求，也不改变服务器限制或物品解锁状态。

## 6. 版本兼容与开发约束

- 运行时版本、公开目录结构、登录/会合状态和游戏版本都可能变化；协议相关的修改必须保留命令构建测试和 mock RCON 测试。
- 不要把历史定位地址、函数名、固定端口或内部标志位写入新代码；版本适配应通过显式字段、可配置路径和日志诊断完成。
- 地图轮换、服务器设置、管理命令等文本/字段格式以当前运行时接口和命令构建代码为准。
- 公共目录可能返回部分页或房间下线；列表实现必须保留分页、去重、部分失败提示和详情刷新。
- 局域网运行时模式面向 IPv4：物理网卡要求 RFC1918 私有地址，已识别的虚拟局域网网卡（如 Radmin VPN）可使用自身地址段；需要房主和所有成员使用同一版本 Tonga-Pilot 与支持 LAN 模式的运行时，掩码长度为 1–30（`/31`、`/32` 不支持）。普通物理网卡且前缀长度不小于 `/24` 以及已识别的虚拟/覆盖网卡默认自动发现；更大的物理网段默认仅手动查询，用户切换后的选择按网卡接口 ID 记忆在 `settings.json` 的 `lanDiscoveryModes`。自动发现使用所选网卡子网广播地址和 TTL 1（没有地址段扫描），手动查询只向输入的单个私网/覆盖网 IPv4 或完整查房码目标发送 UDP 42618 单播 Query（TTL 64），可跨子网，不做地址段枚举；查询/详情同样加载 LL1 v3 Offer 的地图、模式、人数、刷新率、密码/旁观标记和规则快照，玩家名单和地区不在 LL1 中提供。房主默认只接受同子网 Query；启用 `allowCrossSubnetLanQueries`（默认关闭）后接受私网/覆盖网来源，单播回复使用 TTL 64，房主仍为被动应答、不主动广播。跨子网要求两端可双向路由私网地址并放行 UDP 42618/25200；成员侧 NAT 由成员先发起、房主回复即可，房主无需访问成员私网，也无需为 NAT 配置端口转发。会话密钥由 LL1 Offer 的房间 ID 派生，不构成秘密交换。0.14.0 起 LL1 Offer 带版本号；1.5.0 相对 1.4.0 的 LL1 v2 升级至 v3，两者互不兼容，无法互相发现或加入；字段、限制与旧版不兼容边界见 [局域网运行时模式](局域网运行时模式.md)。不要把它描述为完全离线或完整的 LAN 路由/中继方案。
- 专长重置属于随附运行时的本地配装流程。0.25.3 只处理游戏专长页发出的重置请求。关闭弹窗、预览装备和刷新列表均不触发重置。转交原请求前后须核对同一棵树、资产和实例，无法唯一定位时跳过本地清空。等级、解锁、存档格式与原有刷新回调保持不变。
- 与官方运行时交互的功能，优先使用公开 API、本地 RCON 和明确的本机文件。除随附的 [TongaLanPatch](../tools/TongaLanPatch/README.md) 外，不要通过注入修改运行时内部状态来实现启动器功能；LAN 补丁依赖 Tonga-Admin-V9 的固定 RVA，升级基线时必须重新逆向确认并更新文档与哈希，不能在未知版本上直接套用偏移。

## Bot 插件控制

0.20.7 的房间面板通过本机文件桥接发送 `add <数量> <队伍>` 或 `remove <数量> <队伍>`。队伍编号 0、1、2 依次对应均衡分配、队伍 1、队伍 2。移除回复为 `removed=总数|队伍 1 数量|队伍 2 数量`，启动器校验合计值与指定队伍。旧版单参数 `remove <ID>` 仅供兼容。

0.20.8 在按数量移除前检查目标插件的 LauncherBridge 和 BotManager 是否调用及实现 RemoveCount。检测到旧版时不发送请求，也不会将移除数量作为 ID 重试。该检查针对磁盘上的源码，已加载的插件仍需退出 BFV 并重新开局才能更新。

0.19.0 起 Bot 行为控制通过显式安装的 Lua 插件与当前插件 data 目录交换，不向 consolecmd 发送 !bots 聊天命令，不增加或假定 RCON 插件控制接口。0.20.0 在同一授权本机桥接上增加 Bot 列表、按队伍新增和单体移除。1.3.4 将上游更新改为先刷新纯上游基线，再按固定三类功能定义生成集成插件并安装。收到与本次请求关联的成功回复后才展示操作结果。首次安装与更新需重新创建房主对局，暂停、超时或未加载插件时提示未确认。Tonga.dll 保持原字节内容。协议及离线覆盖见 [人机插件适配](人机插件适配.md)。

## 1.3.17 服务器规则统一

当前规则目录采用 49 个独立原生字段，分组为 4、10、12、5、5、13。完整规则页提供 49 项，开房内嵌页提供 47 项并复用房间区的兵力值与时限输入。运输载具分为陆上与水上，手榴弹只保留配备中的一个开关，配备总开关和爆炸物均在配备分组。准备阶段随房间保存。旧 spotting 扩展移出，导入保留的未知行仅供导出。此前描述的旧目录、兼容发送和聚合运输方式由本节替代。写入和回读规范以 [服务器设置字段映射](服务器设置字段映射.md) 为准。
