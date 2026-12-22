# Tonga-Pilot

面向《战地 5》（Battlefield V）TONGA 运行时的独立开源启动器，适用于 **Windows 10 / 11 x64**。

Tonga-Pilot 不再依赖原版 `TongaLauncher.exe`：用一个「启动游戏」入口完成启动、加载运行时并连接，随后即可浏览和加入在线服务器、创建并管理在线或局域网房间、调整服务器设置和使用管理工具。在线功能兼容原版 `Tonga.dll` 与 TONGA 官方公共目录；局域网联机则使用随附的 LAN 补丁版运行时。界面为暗色 HUD 风格，支持简体中文与 English。

> [!NOTE]
> **版本状态**：当前源码版本 `0.16.0`（开发版，尚未发布稳定版）；最新稳定版 `0.8.0`（详见 [版本与开发记录](doc/development/Route-B-实现说明.md)）。
>
> **0.16.0 开发版重点**：在线与局域网房间列表新增延迟列，在线列表另显示 NAT 指示；地图/模式行显示 30 / 60 / 144 Hz 刷新率。在线延迟近似为服务器主机的网络延迟，局域网延迟显示房主对查房请求的响应时间，无响应统一显示 `—`。局域网目录没有服务器上报的 NAT 分类，因此局域网列表不显示 NAT 列。
>
> 本项目仅为启动器外壳。运行仍需本机已安装《战地 5》、`Tonga.dll` 及 Steam / EA 启动环境，并遵守各自原有许可。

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

- **一键启动与功能解锁**：点击「启动游戏」自动完成启动前准备、启动 BFV、加载随附 `Tonga.dll` 并连接控制端口；连接成功后解锁房间、控制台、设置与管理功能，连接断开后自动重新锁定。等待时显示「等待 Steam/EA 拉起 BFV」「等待 BFV 初始化」「等待控制端口/RCON 认证」三个阶段，可随时取消等待；短时间再次启动会继续等待原请求。若 BFV 已运行并加载运行时，点击「启动游戏」只会尝试连接而不会重启游戏；关闭启动器或断开控制连接后，当前运行时可能不再接受新的连接，此时需完全退出 BFV 后重新启动。
- **在线服务器浏览**：自动加载 TONGA 公共服务器目录，支持关键词搜索；列表显示地图缩略图、地图/模式、刷新率、房间状态、玩家数量、延迟与 NAT 指示，并支持双击加入或旁观，以及解析或打开 `tonga://` 房间链接。
- **在线房间控制台**：创建在线房间后可进入专属控制台，修改房间设置、调整兵力值和回合时间、发送更新设置、重启回合、禁用准备阶段，查看实时房间日志和玩家列表，并进行换边、踢出或关闭房间（尝试返回大厅）。另提供地图轮换、控制台与管理命令入口。
- **结构化服务器设置**：按高级/规则/武器/载具/兵种分组编辑原版 TONGA 的 41 项服务器设置；规则保存在启动器配置中，可应用到当前在线或局域网房间，并可与游戏内回读值对照。发送成功仅表示请求已发出，实际生效以游戏内为准；旧 `ServerSettings.txt` 与主机默认值可通过显式导入读取。
- **局域网联机**：在同一私有 IPv4 子网内创建、发现和加入局域网房间，房间列表显示地图、模式、刷新率、状态、玩家数量和对房主查房请求的响应延迟。房主和成员都可进入局域网房间控制页，调整运行中设置、开始地图、重启回合、管理玩家（换边/踢出）和关闭房间。双方必须使用相同版本的 Tonga-Pilot 和随附的 LAN 补丁版 `Tonga.dll`，并登录 EA/Steam；当前尚未完成真实双机进图验证。
- **HUD 界面与双语**：暗色 HUD 主题、无页签导航；支持简体中文（默认）与 English 实时切换；地图与模式显示 BFV 官方中英文名，房间列表内嵌地图缩略图，缺失地图显示占位牌。
- **随附运行时与数据隔离**：发布包附带 `Tonga.dll` 并默认优先使用，不覆盖或下载用户文件；启动器设置、房间默认值、服务器规则与日志存放在 `%LOCALAPPDATA%\TongaPilot`，TONGA 运行时文件仍位于 `%APPDATA%\TONGA`；旧启动器数据可自动迁移，原版主机设置与规则需显式导入。

---

## 功能支持与验证状态

> 以下区分「已实现」「部分实现」「未实现」，并说明哪些已在真实游戏环境验证、哪些仅通过离线测试，便于了解当前可用边界。

| 功能模块 | 支持情况 | 验证状态 |
| --- | --- | --- |
| 启动 BFV、准备运行环境、加载 `Tonga.dll`、连接本地控制端口并解锁功能页 | 已实现 | 基础启动链已在本机真实 BFV 验证；取消等待后复用原请求的流程已验证；关闭启动器后可能需要重启 BFV 的限制已实测 |
| TONGA 公共服务器目录加载、搜索、列表展示与 `tonga://` 房间链接 | 已实现 | 真实公共目录可加载；地图缩略图、刷新率、延迟与 NAT 显示通过本机预览核对，解锁后的真实页面展示待验证 |
| BFV 路径自动发现（进程 / Steam / EA / Epic / 常见目录）与 `Tonga.dll` 校验 | 已实现 | 已验证 |
| 启动器配置隔离（全局偏好、房间默认值、服务器规则、日志）与旧数据迁移 | 已实现 | 离线自动化测试通过 |
| HUD 界面、主菜单、无页签导航、中英双语实时切换、地图/模式官方显示名 | 已实现 | UI 冒烟测试通过；真实游戏内展示与双机联机未重跑 |
| 在线主机控制（创建房间、更新设置、重启回合、禁用准备阶段、房间控制台、兵力/回合调整） | 已实现 | 协议与自动化测试通过；真实游戏内效果待验证 |
| 局域网房间发现与直连联机 | 已实现（需随附支持 LAN 的运行时） | 离线协议、回环握手与房主响应延迟显示通过离线测试；真实双机进图与玩家数准确性待验证 |
| 在线/局域网房间控制页玩家面板：队伍显示、运行时玩家状态、换边、踢出 | 已实现 | 解析与界面离线测试通过；真实房间效果待验证 |
| 局域网房间控制：运行中设置、开始地图、重启回合与关闭房间返回大厅 | 已实现 | 命令与界面离线测试通过；真实游戏内效果待验证 |
| 41 项服务器设置、规则保存、游戏内回读对比与旧配置导入 | 已实现 | 离线测试通过；真实游戏内应用与生效时机待验证 |
| 管理命令与地图轮换 | 部分实现 | 命令构建与文本解析已测试；真实对局待验证（管理页不含玩家列表 / 封禁列表界面） |
| 自动更新、DLL 下载器、插件/Mod 安装器 | 未实现 | 不在当前计划内 |

---

## 快速开始

### 环境要求

- **操作系统**：Windows 10 / 11 x64
- **游戏本体**：已安装《战地 5》（启动器会自动探测，也可在「设置与诊断」中手动指定 `bfv.exe`）
- **运行时环境**：
  - **框架依赖版**（`Tonga-Pilot`）：需安装 x64 的 **.NET Desktop Runtime 8 或更高版本**（会使用本机已安装的最高主版本）
  - **自包含版**（`Tonga-Pilot-selfcontained`）：已内置 .NET 8 运行时，开箱即用
- **权限说明**：启动前需要对 BFV 目录中的 `EAAntiCheat.GameServiceLauncher.exe` 做临时重命名；若目录权限不足，请以管理员身份运行启动器

### 使用步骤

1. **完全退出游戏与反作弊进程**：确保当前没有正在运行的 `bfv.exe` 或 EAAC 进程；启动器无法对已受保护运行的游戏补做处理。
2. **检查路径（首次使用推荐）**：打开 `TongaPilotLauncher.exe`，点击「设置与诊断」，确认 `bfv.exe` 与 `Tonga.dll` 路径无误；语言可在底部状态栏最右侧或设置页切换。
3. **启动游戏**：回到启动页点击「启动游戏」。启动器会自动完成运行前准备、拉起 Steam/EA 启动链、加载 `Tonga.dll` 并连接控制端口；等待时会依次显示「等待 Steam/EA 拉起 BFV」「等待 BFV 初始化」「等待控制端口/RCON 认证」。Steam/EA 启动链通常需要 1–2 分钟。等待期间可点击「取消等待」；取消或关闭会恢复反作弊文件，但不会撤销已发出的启动请求，3 分钟内再次点击会显示「继续等待」并复用原请求。若 BFV 已运行并加载 `Tonga.dll`，启动页只会尝试连接而不会重启游戏；关闭启动器或断开连接后，当前运行时可能不再接受新的连接，此时会连接失败或提示需要完全退出 BFV 后重新启动。
4. **使用功能页**：连接成功后可进入主菜单：
   - 左侧 2×2 命令甲板进入「创建在线对战」「加入在线对战」「创建局域网对战」「浏览局域网对战」；
   - 右侧「更多工具」进入地图轮换、服务器设置、控制台、管理与设置页；
   - 房主开服后可进入「房间控制台」；创建局域网对战成功后会进入「局域网房间控制」页。
5. **结束与退出**：点击顶部「返回启动页」或关闭启动器，均会断开控制并恢复反作弊文件；启动器不会强制关闭正在运行的《战地 5》。

> [!TIP]
> **局域网模式提示**：房主和所有成员必须使用同一版本的 Tonga-Pilot，以及随启动器分发、支持 LAN 模式的 `Tonga.dll`。仅支持同一私有 IPv4 子网；Windows 防火墙首次弹窗时请允许专用网络访问。游戏仍需登录 EA/Steam，当前尚未完成真实双机进图验证。

---

## 文件布局与数据位置

### 发布包结构与数据目录

```text
<启动器目录>/
├── TongaPilotLauncher.exe   # 启动器主程序
└── Tonga.dll                # 随附 TONGA 运行时（Tonga-Admin-V9 + LAN 补丁；默认优先加载）

%LOCALAPPDATA%\TongaPilot\   # 启动器自有数据
├── settings.json            # 全局偏好（不含主机密码和 RCON 密码）
├── profiles\
│   ├── room.json            # 房间默认值（房间名称、地图、模式、人数、刷新率等；不含加入密码）
│   └── server-settings.json # 41 项服务器规则及未知/自定义行
└── logs\launcher.log        # 启动器诊断日志（不含密码与完整 RCON 负载）

%APPDATA%\TONGA\             # TONGA 运行时自有数据（位置固定，启动器不迁移）
├── Tonga.cfg                # 原 TONGA 配置；主机默认值仅在显式导入时读取
├── ServerSettings.txt       # 原 TONGA 规则文本；仅作为显式导入来源
├── lan-mode.bin             # 局域网运行时会话文件（临时）
├── logs\*-TONGA.log         # 运行时日志
└── Profiles\, api-identity.pem, crashdumps\
```

- **数据位置与迁移**：启动器默认使用 `%LOCALAPPDATA%\TongaPilot`。首次启动时会从旧程序目录和前代 `%LOCALAPPDATA%\TongaLan` 导入缺失的启动器数据，旧文件保留；旧版设置中的地图/模式/代理选项会迁移到房间默认值。TONGA 运行时数据不会复制到启动器目录，`Tonga.cfg` 主机默认值和 `ServerSettings.txt` 需在界面中显式导入，不导入加入密码或 RCON 密码。
- **`Tonga.dll` 加载优先级**：`用户手动指定路径` > `启动器同目录 Tonga.dll` > `%APPDATA%\TONGA\Tonga.dll`。当前随附副本基于 Tonga-Admin-V9 并加入 [TongaLanPatch](tools/TongaLanPatch/README.md) 局域网补丁，来源、大小与 SHA-256 校验值见 [runtime/README.md](runtime/README.md)。启动器不会自动删除或覆盖旧副本。

---

## 重要边界与注意事项

- **EAAC 临时改名**：启动前仅将 BFV 目录下的 `EAAntiCheat.GameServiceLauncher.exe` 临时改名为 `.exe.bak`，加载成功、取消等待、断线或退出时恢复原名；不修改文件内容、不终止系统服务，也不保证在所有 EA / Steam 更新后持续有效。若因强制结束进程或断电残留 `.bak`，下次启动或退出时会再次尝试恢复。
- **不修改系统协议关联**：启动器不会写入或修改系统的 `tonga://` 关联，仍可通过在线房间列表页的「打开 TONGA 链接…」或启动参数解析房间链接。
- **局域网模式范围**：局域网联机依赖随附的 LAN 补丁版 `Tonga.dll`，仅支持同一私有 IPv4 子网；**不支持 IPv6、跨子网、绕过 EA/Steam 登录的完全离线模式或私有 TUN/中继**，也不依赖其他外部联机工具。未使用随附运行时无法使用局域网直连，且当前尚未完成真实双机进图验证。
- **不自动覆写外部文件**：不会覆盖原版 `TongaLauncher.exe` 或 `%APPDATA%\TONGA\Tonga.dll`，也不包含自动更新功能。

---

## 开发者指南：构建与测试

### 仓库结构

```text
TongaPilot.sln
├── src/
│   ├── TongaPilot.Core/          # 与界面无关的核心逻辑
│   └── TongaPilot.App/           # WinForms 外壳与功能页面
│       ├── Pages/Online/         # 在线开房、房间控制台与服务器列表
│       ├── Pages/Lan/            # 局域网开房与房间浏览
│       └── Pages/Tools/          # 地图轮换、服务器设置、控制台与管理
├── runtime/                      # 随发布包附带的 Tonga.dll 及说明
├── scripts/                      # 构建、测试、发布等 PowerShell 脚本
├── tests/TongaPilot.Tests/       # 离线自动化测试
├── tools/TongaLanPatch/          # 局域网运行时补丁源码与构建工具
└── doc/                          # 设计文档与开发记录
```

### 构建、测试与发布命令

需要 Windows 10 / 11 x64 和 **.NET SDK 8.0 或更高版本**（需包含 Windows 桌面开发组件）。在仓库根目录（`TongaPilot.sln` 所在目录）使用 PowerShell 执行；若 `dotnet` 不在 PATH 中，请使用本机 `dotnet.exe` 的完整路径。

完整的环境要求、项目配置、测试与发布细节和常见排错见 [编译与构建](doc/编译与构建.md)；也可使用 `scripts\` 中的 PowerShell 脚本（如 `.\scripts\verify.ps1`），参数说明见 [scripts/README.md](scripts/README.md)。如构建时遇到 Git 对象格式相关的报错，请按 [编译与构建](doc/编译与构建.md) 的说明追加兼容参数。

```powershell
# 1. 构建 Debug 与 Release
dotnet build TongaPilot.sln -c Debug
dotnet build TongaPilot.sln -c Release

# 2. 运行离线自动化测试（默认不访问真实游戏、EAAC、RCON 或外部网络）
tests\TongaPilot.Tests\bin\Debug\net8.0-windows\TongaPilot.Tests.exe

# 3. 可选：UI 冒烟测试（验证界面启动与渲染后自动退出，不启动游戏、不连接服务器）
src\TongaPilot.App\bin\Debug\net8.0-windows\TongaPilotLauncher.exe --ui-smoke-test
src\TongaPilot.App\bin\Debug\net8.0-windows\TongaPilotLauncher.exe --ui-smoke-test --ui-smoke-tab=1

# 4. 发布框架依赖版单文件（输出到 dist\Tonga-Pilot）
dotnet publish src\TongaPilot.App\TongaPilot.App.csproj -c Release -r win-x64 `
  --self-contained false -p:PublishSingleFile=true -o dist\Tonga-Pilot

# 5. 发布自包含版单文件（输出到 dist\Tonga-Pilot-selfcontained）
dotnet publish src\TongaPilot.App\TongaPilot.App.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -o dist\Tonga-Pilot-selfcontained
```

两个发布目录都会生成 `TongaPilotLauncher.exe` 和同目录的 `Tonga.dll`（`dist\` 不入库）。框架依赖版需要本机安装 .NET Desktop Runtime 8 或更高版本，自包含版可直接运行。完整的验证边界见 [CI 与合并验证](doc/CI与合并验证.md) 和 [编译与构建](doc/编译与构建.md)。

---

## 文档索引与参考

- **项目设计与开发文档**：
  - [整体设计与实现](doc/整体设计与实现.md) — 项目定位、分层架构、启动与协议流程
  - [UI 设计与实现](doc/UI设计与实现.md) — HUD 主题、窗口结构、交互规则与本地化
  - [架构与协同开发](doc/架构与协同开发.md) — 页面模块、在线/局域网解耦与版本协同
  - [CI 与合并验证](doc/CI与合并验证.md) — 自动化检查、分支保护与发布构建
  - [TONGA 运行时接口与行为约束](doc/TONGA运行时接口与行为约束.md) — 注入时序、控制协议与目录接口
  - [局域网运行时模式](doc/局域网运行时模式.md) — 局域网补丁、会话文件与验证边界
  - [TongaLanPatch 构建说明](tools/TongaLanPatch/README.md) — V9 基线、补丁构建与哈希
  - [文档总览](doc/README.md) · [历史开发与验证记录](doc/development/README.md) · [协作者规范 (AGENTS.md)](AGENTS.md)
- **外部参考**：
  - [MARNE / TONGA Launcher API Wiki](https://marne.io/wiki/launcher-api)（部分字段为旧接口说明）
  - [BFV-Tonga-Toolkit](https://github.com/mkswel/BFV-Tonga-Toolkit)（Tonga-Admin-V9 运行时基线与 Longa 背景参考）

---

## 开源许可

本仓库的启动器源码采用 **[GNU GPL v3.0](LICENSE)** 开源许可。  
《战地 5》、`Tonga.dll`、TONGA 官方服务及相关第三方组件各自归属其原有权利人与许可协议，本项目源码许可不自动覆盖上述第三方组件。

启动器内嵌的 BFV 地图缩略图来源于 MARNE/TONGA 官网公开的服务器浏览器地图图片，仅用于非商业社区启动器展示；地图与相关标记的权利归 Electronic Arts Inc. / DICE 所有。来源、转码和再分发边界见 [Assets/maps/SOURCE.md](src/TongaPilot.App/Assets/maps/SOURCE.md)。
