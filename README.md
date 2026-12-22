# Tonga-Pilot

面向《战地 5》（Battlefield V）TONGA 运行时的独立开源启动器，基于 **C# / .NET 8 WinForms** 编写，适用于 **Windows 10 / 11 x64**。

Tonga-Pilot 不再依赖原版 `TongaLauncher.exe`，提供统一的 HUD 风格界面、一键启动与注入流程、全页在线服务器浏览、在线房主控制台及基于随附运行时补丁的局域网联机入口；在线功能仍兼容未打补丁的原版 `Tonga.dll`、本地配置与 TONGA 官方公共目录。

> [!NOTE]
> **版本状态**：当前源码版本 `0.15.0`（开发版，尚未发布稳定版）；最新稳定版 `0.8.0`（详见 [版本与开发记录](doc/development/Route-B-实现说明.md)）。
>
> 0.15.0 开发版说明：服务器设置页升级为原版 TONGA 41 项结构化配置（高级/规则/武器/载具/兵种）并保留原始文本入口；保存到启动器自己的规则配置，应用时发送 `serversettings`。多语言标签、值转换（兵力值/刷新率等）、运行时结构化 `settings`/`mainsettings` 回读和差异提示已实现。启动器配置默认迁至 `%LOCALAPPDATA%\TongaPilot`，房间默认值、服务器规则、全局偏好和日志分别存放；主机页与房间控制页不再读写 `Tonga.cfg` 主机字段，原版内容只通过“导入 Tonga.cfg 主机默认值”和原始设置导入按钮显式读取。RCON 密码仍作为运行时凭据保留窄写入路径。真实 BFV 内应用时机和逐项效果待验证；0.14.0 的地图缩略图富行、LL1 v2 目录和 LAN 控制功能继续保留。
> 本项目仅为启动器外壳，运行仍需本机已安装《战地 5》、`Tonga.dll` 及 Steam / EA 启动环境，并遵守各自原有许可。

---

## 使用限制与禁止条例

> **使用前必读：本启动器及其全部功能仅允许用于 TONGA 服务器和局域网私有服务器；严禁用于《战地 5》官方服务器和官方社区服务器。**

- **允许范围**：本启动器及相关功能（包括但不限于启动与注入、EAAC 临时处理、RCON 连接、房间创建/加入、房间控制台、控制台、管理命令、地图轮换、服务器设置以及局域网发现/直连）仅允许用于：
  - 通过 TONGA 运行时接入的 TONGA 服务器；
  - 同一私有 IPv4 子网内、由使用者自行搭建或已获得服务器所有者明确授权的局域网私有服务器。
- **禁止范围**：严禁在《战地 5》官方服务器、官方社区服务器，以及除上述允许范围外未经服务器所有者明确授权的服务器上使用本启动器或其任何功能。不得借助本启动器规避 EA、Steam、服务器或 TONGA 的服务条款、反作弊规则和社区准则。
- **不确定时**：如果不确定目标服务器是否属于允许范围，请勿使用本启动器，或先取得服务器运营方的明确许可。
- **误用时**：如发现已连接或操作禁止使用的服务器，应立即断开连接、退出该服务器并停止相关功能。
- 上述限制不改变 Battlefield V、`Tonga.dll`、TONGA 及其服务的原有许可和条款；本项目的许可或分发不构成对任何官方服务器、官方社区服务器或第三方服务器的使用授权。

---

## 核心特性

- **一键启动与安全门禁**：将原版多步启动整合为单个「启动游戏」入口，自动完成 EAAC 临时重命名、调用官方 Steam/EA 启动链、扫描 BFV 进程注入 `Tonga.dll`、恢复 EAAC 及本地 RCON 认证；等待期间显示三阶段进度，取消等待不会撤销已发出的启动请求，短时间重试会继续等待原请求而不是重复启动；BFV 已注入时点击「启动游戏」会尝试附加已有运行时，但关闭启动器或断开控制连接后 TONGA 可能不再接受新的 RCON 连接，此时会提示需要完全退出 BFV 后重新启动，不再提供“连接游戏”按钮或直接连接承诺；认证通过后解锁主菜单与全部功能页，断线自动重新锁定。
- **全页在线服务器浏览器**：支持 TONGA 公共目录自动分页加载与去重、关键词搜索（200 ms 防抖）、双击加入/旁观，以及 `tonga://` 房间链接解析；列表以地图缩略图、地图/模式、状态徽标和玩家计数富行显示，使用原生双缓冲与原地增量刷新，减少滚动和自动刷新时的卡顿。
- **在线房间控制台与管理工具**：创建房间开服后可进入专属「房间控制台」，支持编辑房间设置、0–300% 1% 精度滑块（兵力值 / 回合时间）、`updateserver`、`restartround`、禁用准备阶段与实时房间日志；在线与局域网房间控制页共用两队伍并列玩家面板，可读取运行时推送的玩家、显示队伍标记并执行换边/踢出。“关闭房间”会先发送 BFV 控制台命令 `disconnect` 尝试返回大厅。另提供地图轮换、结构化服务器设置、控制台与基础管理命令入口。
- **结构化服务器设置与运行时回读**：原版 TONGA 的 41 项设置按高级/规则/武器/载具/兵种分组，使用复选框、1% 精度滑块和数值输入编辑；规则保存到启动器 `profiles/server-settings.json`，未知/自定义行与原始文本入口保留，可从旧 `ServerSettings.txt` 显式导入。认证和后续状态消息中的运行时 `settings`/`mainsettings` 结构会被解析为只读快照，并与本地已保存值对照显示差异；页面不会把“发送成功”表述为游戏内已生效。刷新率、兵力值和回合时间在主机表单与规则配置之间共用同一份值。
- **局域网运行时直连与房主控制**：支持同一私有 IPv4 子网内的房间广播、LL1 v2 目录发现（`UDP 42618`，Offer 携带地图/模式/玩家/状态元数据）、查房码复制与随附运行时 LAN 模式；房间列表显示地图缩略图、地图/模式、状态和玩家数量，元数据由房主从当前设置和运行时玩家推送生成；房主开房成功后进入专属“局域网房间控制”页，读取运行时玩家推送并可换边、踢出。局域网控制页提供与在线页一致的运行中设置编辑器和开始地图、更新设置、重启回合、禁用准备阶段等服务器控制按钮，开始地图前会刷新 `lan-mode.bin`。“关闭房间”会先发送 BFV 控制台命令 `disconnect` 尝试返回大厅。房主和成员使用相同房间会话密钥，绕过 TONGA Rendezvous 直连游戏端口 `25200`。双方必须使用相同版本的 Tonga-Pilot 和支持 LAN 运行时模式的 `Tonga.dll`，游戏仍需登录 EA/Steam。
- **HUD 风格界面与中英双语**：无边框暗色 HUD 主题、无页签按钮导航；支持简体中文（默认）与 English 实时切换；语言、网卡、地图/模式与轮换下拉框均为透明切角 HUD 自绘样式，地图与模式显示 BFV 官方中/英文名并保留底层原始路径值；服务器列表内嵌 BFV 地图缩略图，缺失地图自动回退到占位牌。
- **静态运行时与配置隔离**：随发布包附带 `Tonga.dll`（优先使用启动器目录版本，不覆写或下载原版文件）；启动器全局偏好、房间默认值、服务器规则和日志存放在 `%LOCALAPPDATA%\TongaPilot`，TONGA 运行时文件继续使用 `%APPDATA%\TONGA`。旧启动器在程序目录或 `%LOCALAPPDATA%\TongaLan` 的自有数据可迁移；原版 `Tonga.cfg` 主机字段和 `ServerSettings.txt` 只通过显式导入读取。零第三方 NuGet 依赖。

---

## 功能支持与验证状态

> 以下明确区分「真实环境已验证」「仅完成离线/协议测试」与「未实现」，便于了解当前稳定边界。

| 功能模块 | 支持情况 | 验证状态 |
| --- | --- | --- |
| 启动 BFV、EAAC 临时改名/恢复、等待 `Extension.Twinkle.Codec.dll` 注入 `Tonga.dll`、本地 RCON 认证与功能页解锁 | 已实现 | 基础启动链已在本机真实 BFV 端到端验证；0.13.3 的取消等待复用与三阶段进度（不显示已等待秒数）已在本机真实 BFV 验证；关闭启动器后 TONGA 可能停止接受新的 RCON 连接、需要重启 BFV 的限制已实测；启动器已移除“连接游戏”按钮和直接连接承诺 |
| TONGA 公共目录分页拉取、去重、搜索筛选、富行显示与 `tonga://` 房间链接解析 | 已实现 | 真实公共 API 实测可加载；富行与地图缩略图通过离线渲染核对，真实解锁页面展示待验证 |
| BFV 路径自动发现（运行进程 / Steam / EA / Epic / 常见目录）与 `Tonga.dll` SHA-256 校验 | 已实现 | 已验证 |
| 启动器配置隔离（`%LOCALAPPDATA%\TongaPilot` 下全局偏好、房间默认值、规则、日志）与旧数据迁移 | 已实现 | 离线自动化测试通过 |
| HUD 主题、主菜单命令甲板、无页签导航、中英双语实时切换、地图/模式官方显示名 | 已实现 | UI 冒烟测试通过（新近 UI 重构未重跑真实双机） |
| 在线主机控制（`server`、`updateserver`、`restartround`、禁用准备阶段、房间控制台、兵力/回合滑块） | 已实现 | 协议与单元测试通过；真实游戏内效果待验证 |
| 局域网广播、LL1 v2 目录发现（`UDP 42618`，含地图/模式/玩家/状态元数据）、查房码与运行时 LAN 直连（默认游戏端口 `25200`，绕过 TONGA Rendezvous） | 已实现（需要 LAN 运行时补丁）；v2 Offer 不兼容旧版启动器 | 离线协议（含元数据）、回环握手、运行时会话文件与 C 桩测试通过；真实双机进图与玩家数准确性待验证 |
| 在线/LAN 房主房间控制页共用玩家面板：两队伍并列、当前地图/模式队伍标记、运行时推送玩家状态、换边、踢出 | 已实现 | 推送解析与隔离 UI 探针通过；真实房间内的即时玩家列表、队伍映射与房主命令效果待验证 |
| 局域网房间控制页服务器按钮、运行中设置编辑和关闭房间返回大厅（`consolecmd disconnect`） | 已实现；开始地图前刷新 LAN 会话文件 | 命令形状、UI 探针与离线测试通过；真实运行中设置、开始地图和返回大厅效果待验证 |
| 41 项结构化服务器设置、单位/极性映射、运行时 `settings`/`mainsettings` 回读、原始文本兼容与未知行保留 | 已实现 | 目录/单位/极性/文件/解析的离线测试通过；页面在未接 RCON 的临时预览中检查；真实游戏内应用与生效时机待验证 |
| 管理员命令（`switchteam`、`kickplayer`、`banplayer`）与地图轮换编辑 | 部分实现 | 命令构建与文本解析已测；真实对局待验证（管理页不含玩家列表 / `banlist` UI） |
| 自动更新、DLL 下载器、插件/Mod 安装器 | 未实现 | 不在当前计划内 |

---

## 快速开始

### 环境要求

- **操作系统**：Windows 10 / 11 x64
- **游戏本体**：已安装《战地 5》（启动器会自动探测，也可在「设置与诊断」中手动指定 `bfv.exe`）
- **运行时环境**：
  - **框架依赖版**（`Tonga-Pilot`）：需安装 **.NET 8 或更高主版本的 .NET Desktop Runtime (x64)**（支持向前兼容至已安装的最新主版本，如 .NET 10）
  - **自包含版**（`Tonga-Pilot-selfcontained`）：内置 .NET 8 运行时，开箱即用，无需额外安装
- **权限说明**：启动前需要能够重命名 BFV 目录中的 `EAAntiCheat.GameServiceLauncher.exe`；若目录权限不足，请以管理员身份运行启动器。

### 使用步骤

1. **完全退出游戏与反作弊进程**：确保当前没有正在运行的 `bfv.exe` 或 EAAC 进程（启动器无法对已经受保护运行的游戏补做处理）。
2. **检查路径（首次使用推荐）**：打开 `TongaPilotLauncher.exe`，点击「设置与诊断」，确认 `bfv.exe` 与 `Tonga.dll` 路径无误；界面语言可在底部状态栏最右侧或设置页中随时切换。
3. **一键启动游戏**：回到启动页点击「启动游戏」。启动器会依次完成 EAAC 临时重命名、触发 Steam/EA 官方启动链、等待游戏加载并注入 `Tonga.dll`、恢复 EAAC 并连接本地 RCON。Steam/EA 启动链通常需要 1–2 分钟；等待时会依次显示“等待 Steam/EA 拉起 BFV”“等待 BFV 初始化”“等待控制端口/RCON 认证”。期间可点击「取消等待」（取消或关闭均会恢复 EAAC）；取消不会撤销已发出的启动请求，3 分钟内再次点击会显示为「继续等待」，复用原请求并继续等待。若 BFV 已运行并加载 `Tonga.dll`，启动页会提示点击「启动游戏」将尝试连接，但不会重启游戏；关闭启动器或断开控制连接后，当前 TONGA 运行时可能停止接受新的 RCON 连接，此时会连接失败或直接提示需要完全退出 BFV 后重新启动游戏。启动器不提供“连接游戏”按钮，也不保证关闭后可以直接附加。
4. **使用功能页**：RCON 认证通过后自动进入主菜单：
   - 左侧 2×2 命令甲板进入「创建在线对战」「加入在线对战」「创建局域网对战」「浏览局域网对战」；
   - 右侧「更多工具」进入地图轮换、服务器设置、控制台、管理与设置页；
   - 房主开服后可通过专属入口进入「房间控制台」；创建局域网对战成功后会进入「局域网房间控制」页。
5. **结束与退出**：点击顶部「返回启动页」或直接关闭启动器，均会断开 RCON 并尝试恢复 EAAC（启动器不会强制关闭正在运行的《战地 5》）。

> [!TIP]
> **局域网模式提示**：房主和所有成员必须使用同一版本的 Tonga-Pilot 以及随启动器分发、支持 LAN 运行时模式的 `Tonga.dll`；加入方使用房间 ID 派生的会话密钥绕过 TONGA Rendezvous 直连游戏端口。仅支持同一私有 IPv4 子网；Windows 防火墙首次弹窗时请允许专用网络访问。游戏仍需登录 EA/Steam，当前尚未完成真实双机进图验证。

---

## 文件布局与数据位置

### 发布包结构与数据目录

```text
<启动器目录>/
├── TongaPilotLauncher.exe   # 启动器主程序
└── Tonga.dll                # 随附静态 TONGA 运行时（V9 + LAN 运行时补丁；默认优先加载）

%LOCALAPPDATA%\TongaPilot\   # 启动器自有数据
├── settings.json            # 全局偏好（不含主机密码和 RCON 密码）
├── profiles\
│   ├── room.json            # 房间默认值（房间名称、地图、模式、人数、刷新率等；不含加入密码）
│   └── server-settings.json # 41 项服务器规则及未知/自定义行
└── logs\launcher.log        # 启动器诊断日志（不含密码与完整 RCON 负载）

%APPDATA%\TONGA\             # TONGA 运行时自有数据（位置固定，启动器不迁移）
├── Tonga.cfg                # 原 TONGA 配置；启动器只保留 RCON 凭据窄写入，主机默认值仅在显式导入时读取
├── ServerSettings.txt       # 原 TONGA 规则文本；仅作为显式导入来源，启动器不再直接保存
├── lan-mode.bin             # 启动器写入的短期 LAN 运行时会话（15 分钟有效）
├── logs\*-TONGA.log         # 运行时日志（用于自动发现控制端口与 RCON 密码）
└── Profiles\, api-identity.pem, crashdumps\
```

- **数据位置与迁移**：启动器默认使用 `%LOCALAPPDATA%\TongaPilot`，不再探测程序目录写权限；显式便携数据目录仅作为调用方选项保留。首次启动可从旧程序目录（`settings.json`、`launcher.log`）和前代 `%LOCALAPPDATA%\TongaLan` 导入缺失文件，旧数据保留作备份；旧 `settings.json` 的地图/模式/UseProxy 迁移到 `profiles/room.json`。原版 TONGA 数据不复制到启动器目录；`Tonga.cfg` 主机字段和 `ServerSettings.txt` 需在界面中显式导入，不导入加入密码或 RCON 密码。
- **`Tonga.dll` 加载优先级**：`用户手动指定路径` > `启动器同目录 Tonga.dll` > `%APPDATA%\TONGA\Tonga.dll`。当前随附 `Tonga.dll` 为 9,427,968 字节，SHA-256 为 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`；它基于 Tonga-Admin-V9（9,426,944 字节，SHA-256 `B0B155E1554CAB009686973AEA4D479A4BF5E4B1A21AABB69D99AA421F935DC8`）并由 [TongaLanPatch](tools/TongaLanPatch/README.md) 生成。详见 [runtime/README.md](runtime/README.md) 与 [局域网运行时模式](doc/局域网运行时模式.md)。

---

## 重要边界与注意事项

- **EAAC 临时改名机制**：沿用原版 TONGA 方式，仅在启动前将 BFV 目录下的 `EAAntiCheat.GameServiceLauncher.exe` 临时改名为 `.exe.bak`，注入成功、取消等待、断线或退出时恢复原名；不修改文件内容、不终止系统服务，也不保证在所有 EA / Steam 更新后持续有效。若因强制结束进程或断电残留 `.bak`，下次启动或退出时会再次尝试恢复。
- **不读写系统协议关联**：启动器不会写入或修改注册表中的 `HKCU\Software\Classes\tonga`；仍可通过在线房间列表页的「打开 TONGA 链接…」或启动参数解析 `tonga://` 房间链接（依赖公共目录接口 `GET /v2/games/bfv/servers/{id}`）。
- **局域网运行时模式范围**：随附 `Tonga.dll` 以 Tonga-Admin-V9 为基线加入 LAN 运行时补丁，通过 `%APPDATA%\TONGA\lan-mode.bin` 向运行时提供会话密钥并跳过 TONGA Rendezvous；房间发现仍使用 LL1（`UDP 42618`）。仅支持同一私有 IPv4 子网，**不支持 IPv6、跨子网、绕过 EA/Steam 登录的完全离线模式或私有 TUN/中继**；不复用 Longa / Friends 等外部联机工具的源码或程序文件。未使用随附补丁版运行时的局域网直连不可用。
- **不自动覆写外部文件**：不会覆盖原版 `TongaLauncher.exe` 或 `%APPDATA%\TONGA\Tonga.dll`，也不包含自动更新功能。

---

## 开发者指南：构建与测试

### 仓库结构

```text
TongaPilot.sln
├── src/
│   ├── TongaPilot.Core/          # 与 UI 无关的核心逻辑：API、配置、RCON、EAAC、注入、进程/端口发现、文本解析
│   └── TongaPilot.App/           # WinForms 外壳、HUD 主题、AppPage 模块与单实例管理
│       ├── Pages/Online/         # 在线开房、房间控制台与服务器列表（与 LAN 页面完全解耦）
│       ├── Pages/Lan/            # 局域网开房与房间浏览
│       └── Pages/Tools/          # 地图轮换、服务器设置、控制台与管理
├── runtime/                      # 随发布包附带的静态 Tonga.dll 及校验说明
├── scripts/                      # 编译、测试、UI 冒烟、发布、清理与环境检查脚本
├── tests/TongaPilot.Tests/       # 自包含离线测试运行器与本机诊断探针
├── tools/TongaLanPatch/          # 运行时 LAN 补丁的 C 源码、PE 构建脚本与测试
└── doc/                          # 架构、UI、协议设计文档及历史开发记录
```

### 构建、测试与发布命令

在仓库根目录（`TongaPilot.sln` 所在目录）使用 PowerShell 执行：

完整的环境要求、项目配置、测试/发布步骤和常见排错见 [编译与构建](doc/编译与构建.md)。常用流程也可直接使用 `scripts\` 中的 PowerShell 脚本（如 `.\scripts\verify.ps1`），脚本说明与参数见 [scripts/README.md](scripts/README.md)。

GitHub Actions 的 `CI` 工作流在 PR 和 `main` 推送时直接执行同一个 `scripts\verify.ps1`，校验构建、33 项离线测试、UI 冒烟、两种发布产物和 `runtime/Tonga.dll` 固定哈希。仅配置工作流不会自动阻止不满足条件的合并；`main` 分支保护、必需检查 `verify`、签名与线性历史设置见 [CI 与合并验证](doc/CI与合并验证.md)。稳定版构建由负责人手动创建的 `vX.Y.Z` tag 触发，只上传验证产物，不自动发布。

```powershell
# 1. 构建 Debug 与 Release
dotnet build TongaPilot.sln -c Debug
dotnet build TongaPilot.sln -c Release

# 2. 运行全部 33 项离线自动化测试（无网络、不接触真实 BFV/RCON）
tests\TongaPilot.Tests\bin\Debug\net8.0-windows\TongaPilot.Tests.exe

# 3. UI 冒烟测试（验证启动、渲染并自动退出，不注入、不连 RCON）
src\TongaPilot.App\bin\Debug\net8.0-windows\TongaPilotLauncher.exe --ui-smoke-test
src\TongaPilot.App\bin\Debug\net8.0-windows\TongaPilotLauncher.exe --ui-smoke-test --ui-smoke-tab=1

# 4. 发布框架依赖单文件（输出至 dist\Tonga-Pilot，dist\ 不入库）
dotnet publish src\TongaPilot.App\TongaPilot.App.csproj -c Release -r win-x64 `
  --self-contained false -p:PublishSingleFile=true -o dist\Tonga-Pilot

# 5. 发布自包含单文件（内置 .NET 8 运行时，输出至 dist\Tonga-Pilot-selfcontained）
dotnet publish src\TongaPilot.App\TongaPilot.App.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -o dist\Tonga-Pilot-selfcontained
```

<details>
<summary>可选：本机显式诊断探针（仅开发排障时手动运行）</summary>

```powershell
# 只读环境检查：读取进程、端口、日志与配置状态（不连接 RCON）
tests\TongaPilot.Tests\bin\Debug\net8.0-windows\TongaPilot.Tests.exe --live-env

# 本地 RCON 认证探测（仅在 BFV + Tonga.dll 已运行时使用，不发送 Host/Join 命令）
tests\TongaPilot.Tests\bin\Debug\net8.0-windows\TongaPilot.Tests.exe --rcon-probe

# 注入逻辑自测：先用 gcc 编译 tests\TongaPilotInjectTest.c 得到无害测试 DLL，再向测试 cmd.exe 注入
tests\TongaPilot.Tests\bin\Debug\net8.0-windows\TongaPilot.Tests.exe --inject-selftest C:\path\to\TongaPilotInjectTest.dll
```

</details>

---

## 文档索引与参考

- **项目设计文档**：
  - [整体设计与实现](doc/整体设计与实现.md) — 项目定位、分层架构、启动/协议流程与边界
  - [UI 设计与实现](doc/UI设计与实现.md) — HUD 主题、窗口结构、交互规则与本地化机制
  - [架构与协同开发](doc/架构与协同开发.md) — `AppPage` 模块契约、在线/LAN 解耦、版本号与 PR 协同规则
  - [CI 与合并验证](doc/CI与合并验证.md) — GitHub Actions、必需检查、分支保护、发布构建与验证边界
  - [TONGA 运行时接口与行为约束](doc/TONGA运行时接口与行为约束.md) — 注入时序、RCON 帧格式与目录接口规范
  - [局域网运行时模式](doc/局域网运行时模式.md) — 运行时 LAN 补丁、会话文件协议与验证边界
  - [TongaLanPatch 构建说明](tools/TongaLanPatch/README.md) — V9 基线、PE 补丁构建、C 桩测试与哈希
  - [文档总览](doc/README.md) · [历史开发与验证记录](doc/development/README.md) · [协作者规范 (AGENTS.md)](AGENTS.md)
- **外部参考**：
  - [MARNE / TONGA Launcher API Wiki](https://marne.io/wiki/launcher-api)（部分字段为旧接口说明）
  - [BFV-Tonga-Toolkit](https://github.com/mkswel/BFV-Tonga-Toolkit)（Tonga-Admin-V9 运行时基线与 Longa 背景参考）
  - TONGA 公共服务器目录：`https://api.marne.io/v2/games/bfv/servers`

---

## 开源许可

本仓库的启动器源码采用 **[GNU GPL v3.0](LICENSE)** 开源许可。  
《战地 5》、`Tonga.dll`、TONGA 官方服务及相关第三方组件各自归属其原有权利人与许可协议，本项目源码许可不自动覆盖上述第三方组件。

启动器内嵌的 BFV 地图缩略图来源于 MARNE/TONGA 官网公开的服务器浏览器地图图片，仅用于非商业社区启动器展示；地图与相关标记的权利归 Electronic Arts Inc. / DICE 所有。来源、转码和再分发边界见 [Assets/maps/SOURCE.md](src/TongaPilot.App/Assets/maps/SOURCE.md)。
