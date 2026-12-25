<h1 align="center">
  <img src="src/TongaPilot.App/Assets/launcher-icon.svg" alt="Tonga-Pilot 项目图标" width="78" height="78"> <img src="src/TongaPilot.App/Assets/tonga-pilot-wordmark.svg" alt="TONGA PILOT" width="600">
</h1>

<p align="center">
  面向《战地 5》（Battlefield V）TONGA 运行时的独立开源启动器，适用于 <strong>Windows 10 / 11 x64</strong>
</p>

<p align="center">
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/releases"><img src="https://img.shields.io/badge/version-1.3.18-blue?style=flat" alt="version 1.3.18"></a>
  <a href="https://dotnet.microsoft.com/zh-cn/download"><img src="https://img.shields.io/badge/.NET-%E2%89%A58.0-f97316?style=flat" alt=".NET ≥8.0"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/OldCat-CN/Tonga-Pilot?label=license&amp;style=flat&amp;color=2ea44f" alt="license GPL-3.0"></a>
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/stargazers"><img src="https://img.shields.io/github/stars/OldCat-CN/Tonga-Pilot?label=stars&amp;style=flat&amp;color=dfb317" alt="GitHub stars"></a>
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/issues"><img src="https://img.shields.io/badge/issue-welcome-8b5cf6?style=flat" alt="Issue welcome"></a>
</p>

<p align="center">
  简体中文 | <a href="README.en.md">English</a>
</p>

Tonga-Pilot 不再依赖原版 `TongaLauncher.exe`：用一个「启动游戏」入口完成启动、加载运行时并连接，随后即可浏览和加入在线服务器、创建并管理在线或局域网房间、调整服务器设置和使用管理工具。在线功能兼容原版 `Tonga.dll` 与 TONGA 官方公共目录；局域网联机则使用随附运行时。界面为暗色 HUD 风格，支持简体中文与 English。

> [!NOTE]
> **版本状态**：最新 release 版本 `1.3.18`（详见 [版本更新说明](docs/releases/版本更新说明.md)）。启动器自动更新自 `1.1.7` release 起提供。
>
> 本项目仅为启动器外壳。运行仍需本机已安装《战地 5》及 Steam / EA 启动环境，并遵守各自原有许可。

---

## 使用限制与禁止条例

> **使用前必读：本启动器及其全部功能仅允许用于 TONGA 服务器和局域网私有服务器；严禁用于《战地 5》官方服务器和官方社区服务器。**

- **允许范围**：本启动器及相关功能（包括但不限于启动与注入、EAAC 临时处理、RCON 连接、房间创建/加入、房间控制台、控制台、管理命令、地图轮换、服务器设置以及局域网发现/直连）仅允许用于：
  - 通过 TONGA 运行时接入的 TONGA 服务器；
  - 同一私有 IPv4 子网内、由使用者自行搭建或已获得服务器所有者明确授权的局域网私有服务器。
- **禁止范围**：严禁在《战地 5》官方服务器、官方社区服务器，以及除上述允许范围外未经服务器所有者明确授权的服务器上使用本启动器或其任何功能。不得借助本启动器规避 EA、Steam、服务器或 TONGA 的服务条款、反作弊规则和社区准则。
- 上述限制不改变 Battlefield V、`Tonga.dll`、TONGA 及其服务的原有许可和条款；本项目的许可或分发不构成对任何官方服务器、官方社区服务器或第三方服务器的使用授权。

---

## 核心特性

- **上游 Bot 行为**　随附版保留上游战斗、寻路和目标选择流程，20 项行为控制调节原有参数。手动人数管理可覆盖本局自动补员目标。

随附运行时为 TONGA 房间接入游戏原生禁用界面的状态输入，由游戏自身计算装备列表、槽位锁和部署限制。步兵请求保留禁用品供服务器校验，避免移除后空槽部署。载具和乘员请求独立处理无关的步兵禁用品。名单保留原有显示、拥有和装备状态，兵种规则使用 BFV 本体编号，并保留旧配置的界面含义。各客户端均需加载新版运行时。独立船只与运输列表及任意全禁组合属于部分覆盖，详见 [装备禁用与部署修复](docs/装备禁用与部署修复.md)。自动保存的旧发布目录路径不会覆盖当前随附运行时，用户手工指定的路径继续优先。

- **一键启动**：点击「启动游戏」通过Steam/EA启动游戏；启动成功后解锁房间、控制台、设置与管理功能，连接断开后自动重新锁定。
- **在线服务器浏览**：自动加载 TONGA 公共服务器目录；列表显示地图缩略图、地图/模式、刷新率、房间状态、玩家数量、延迟与 NAT 指示。详情页在可见时每 30 秒刷新公开规则和名单，分别显示在线人数与名单人数，保留最近一次成功读取的数据。加入命令发送后明确显示请求状态。
- **房间与服务器设置**支持在线和局域网开房，可按《战地 5》社区游戏的兵种、配备、其他、规则、载具、武器 6 类编辑 49 个独立原生 GameSettings 字段。创建房间和开始下一回合时先保存配置，随开图请求发送游戏规则。规则请求兼容 TONGA 的原有格式，禁用项目不会以触发解析异常的格式发送。随附运行时在房主初始化时应用对应设置，启动器随后核对本机返回值。保存失败会停止开图，回读不完整会提示。回合时限最高可设为 500%。陆上与水上运输载具分别控制，手榴弹只保留一个开关。准备阶段设置随房间保存。导入时保留的未知自定义行仅供导出，不会发送执行。
- **房间控制台**：创建房间后可进入房间控制台，修改房间设置、调整兵力值和回合时间，通过“开始下一回合”应用当前参数和已保存规则，或重启当前回合。模式标志保留“禁用准备阶段”。可查看玩家列表，并进行换边、踢出或关闭房间。服务器设置提供“保存规则”“载入当前配置”和“恢复默认”。房间控制台提供地图轮换、服务器设置和控制台入口，日志统一在控制台查看。
- **地图轮换预览**：可选 20 张地图，扭曲钢铁和战车风暴还可单独选择美军版。地图轮换页用内嵌地图缩略图显示下一张地图和后续轮转队列。
- **局域网联机**：在同一私有 IPv4 子网内创建、发现和加入局域网房间。房主可编辑房间参数、开始下一回合、重启当前回合、管理玩家（换边/踢出）和关闭房间。
- **Bot 数量管理**支持均衡或指定阵营新增、移除多个 Bot，并把操作结果设为本局新的补员目标，旧目标不会撤销手动调整。真人腾位继续生效，换图恢复自动人数配置。
- **Bot 插件状态与更新**在启动页显示游戏目录中已安装插件的本地提交和远端最新提交。本地版本较旧时显示绿色“发现更新”和向上箭头，状态卡的“检查更新”会变为“一键更新”，点击后直接联网更新并安装，无需再进入“更新人机插件”的选择框。检查完成后若未安装，按钮显示“一键安装”，可直接安装最新版。本次启动器运行中只要检查过更新，一键更新时就会复用最近一次检查得到的固定提交和来源，直接下载该固定提交并校验、生成和安装，不预先核对本地基线，也不重复请求远端引用；重启启动器后需重新检查。卸载后游戏插件被移除，“本地”显示“未安装”、状态显示“已卸载”。仍可在“安装人机插件”/“更新人机插件”入口选择“联网更新”或“使用随附版”，后者直接从本地基线生成并安装，无需联网。适配仅包含行为指令、滑块桥接和新增/移除 Bot，支持自定义仓库、备份及卸载。
- **Tonga启动器修复**：在原版启动器基础上，新增局域网联机、配置本地持久化存储等功能，修复房间设置修改失效、移除战地一遗留设置项、武器列表加载失效、换边失效、踢除人机闪退等问题。
- **Bot 行为调节**提供 20 项双方或分队控制，每次重启启动器后恢复全部上游默认值并清除分队覆盖，同一次启动期间的已应用调整继续有效。进入房主对局后回读局内值并保留未应用草稿。参数作用于上游原有算法，默认保留原阈值和规则。安装或更新插件后，下次启动游戏并进入房主对局，可在局内确认调节或恢复默认。详见 [Bot 行为控制](docs/Bot行为控制.md)。
- **语言支持**支持简体中文与 English，统一从底部语言选择器即时切换。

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

1. **完全退出游戏进程**：确保当前没有正在运行的 `bfv.exe` 或 EAAC 进程。
2. **检查路径（首次使用推荐）**：打开 `TongaPilotLauncher.exe`，点击「设置与诊断」，确认 `bfv.exe` 与 `Tonga.dll` 路径无误；语言可在底部状态栏最右侧或设置页切换。不确定怎么操作时，可点击底部状态栏的「帮助」查看各模块的按钮与功能说明。
3. **启动游戏**：回到启动页。点击右侧箭头选择启动方式：Steam、EA，或在“自定义”项中输入带协议头的 ASCII URI（例如 `steam://...`，不能使用 `file://`）；输入后点击该项前的圆圈选中。菜单选择只保存启动方式，不会自动启动。确认启动方式后，点击左侧「启动游戏」开始。启动器会自动完成运行前准备、拉起启动链、加载 `Tonga.dll` 并连接控制端口；启动成功后解锁房间、控制台、设置与管理功能，连接断开后自动重新锁定。如果启动长时间无进展或连续失败，状态卡会按需显示「清理后台进程」；确认清理后重新点击「启动游戏」。
4. **使用功能页**：连接成功后可进入主菜单：
   - 左侧 2×2 命令甲板进入「创建在线对战」「加入在线对战」「创建局域网对战」「浏览局域网对战」；
   - 在线和局域网房间设置页右侧会直接显示服务器规则，可在创建房间前调整。房主开图时，随附运行时会在游戏生成本房间的初始规则批次前应用对应的规则。地图和游戏模式只能从下拉列表选择。
   - 在线房间列表中单击房间可查看详情并参战或观战；加入后停留在详情页，顶部提供“控制台”入口，返回或返回主菜单会先确认退出房间。
   - 房主开服后可进入「房间控制台」；创建局域网对战成功后会进入「局域网房间控制」页。
   - 如需调整 Bot，从主菜单或房间控制页进入“Bot 行为”；在启动页安装或更新插件后，下次启动游戏并进入房主对局即可调节。游玩中调节后点击“确认并应用”，等待游戏插件确认。“恢复默认”后同样需要确认。
5. **更新启动器**：启动页右侧更新卡会按设置自动检查最新 Release，也可点「检查更新」；有新版本时点「立即更新」。更新前必须完全退出 Battlefield V。启动器会下载并校验更新，然后关闭当前窗口、替换程序文件和随附 `Tonga.dll` 后自动重新启动。设置页的「启动器更新」可更换 GitHub 更新仓库和关闭启动时自动检查。更新不会修改游戏目录、`%APPDATA%\TONGA`、启动器设置/日志或 `bots\` 人机插件目录。
6. **结束与退出**：在非主菜单页面先用顶部「返回」逐级回到主菜单，再点击主菜单顶部的「返回启动页」或关闭启动器，均会断开控制并恢复反作弊文件；除用户在启动页确认「清理后台进程」外，启动器不会强制关闭正在运行的《战地 5》。

> [!TIP]
> **局域网模式提示**：房主和所有成员必须使用同一版本的 Tonga-Pilot，以及随启动器分发、支持 LAN 模式的 `Tonga.dll`。仅支持同一私有 IPv4 子网；Windows 防火墙首次弹窗时请允许专用网络访问。游戏仍需登录 EA/Steam。

---

## 功能支持与规划

- [x] TONGA 公共服务器目录加载、搜索与连接
- [x] 局域网房间创建与直连联机 
- [x] 房间设置修改失效修复
- [x] 武器列表加载失效修复
- [x] 局内换边失效修复
- [x] 踢除人机闪退修复
- [x] 房间设置同步战地五官方配置，移除战地一残留设置项
- [x] 20 项人机行为调节与分队应用
- [x] 启动器自动更新
- [ ] 局内状态控制
- [ ] 指定人机下载具
- [ ] 禁用指定武器/载具
- [ ] 载具列表加载失效
- [ ] 人机载具让位
- [ ] Mod 支持

---

## 文件布局与数据位置

### 发布包结构与数据目录

```text
<启动器目录>/
├── TongaPilotLauncher.exe   # 启动器主程序
├── Tonga.dll                # 随附 TONGA 运行时（Tonga-Admin-V9 + LAN 补丁 + 专长重置修复；默认优先加载）
└── bots\\Tonga-Bots\\       # 随附 Bot 插件，显式安装后可在房主对局中调节

%LOCALAPPDATA%\TongaPilot\   # 启动器自有数据
├── settings.json            # 全局偏好（含启动方式、人机插件仓库、启动器更新仓库与自动检查、房间列表每页数量；不含主机密码和 RCON 密码）
├── updates\                 # 启动器自动更新的下载包、暂存目录和结果文件（由启动器管理）
├── profiles\
│   ├── room.json            # 房间默认值（房间名称、地图、模式、人数、刷新率等；不含加入密码）
│   └── server-settings.json # 49 个独立原生字段及仅供导出的未知/自定义行
└── logs\launcher.log        # 启动器诊断日志（不含密码与完整 RCON 负载）

%APPDATA%\TONGA\             # TONGA 运行时自有数据（位置固定，启动器不迁移）
├── Tonga.cfg                # 原 TONGA 配置；主机默认值仅在显式导入时读取
├── ServerSettings.txt       # 原 TONGA 规则文本；启动器界面不再读取或导入
├── lan-mode.bin             # 局域网运行时会话文件（临时）
├── logs\*-TONGA.log         # 运行时日志
└── Profiles\, api-identity.pem, crashdumps\
```

- **数据位置与迁移**：启动器默认使用 `%LOCALAPPDATA%\TongaPilot`。首次启动时会从旧程序目录和前代 `%LOCALAPPDATA%\TongaLan` 导入缺失的启动器数据，旧文件保留；旧版设置中的地图/模式/代理选项会迁移到房间默认值。TONGA 运行时数据不会复制到启动器目录，`Tonga.cfg` 主机默认值和 `ServerSettings.txt` 需在界面中显式导入，不导入加入密码或 RCON 密码。
- **`Tonga.dll` 加载优先级**：`用户手动指定路径` > `启动器同目录 Tonga.dll` > `%APPDATA%\TONGA\Tonga.dll`。当前随附副本基于 Tonga-Admin-V9 并加入 [TongaLanPatch](tools/TongaLanPatch/README.md) 局域网补丁与专长重置修复，来源、大小与 SHA-256 校验值见 [runtime/README.md](runtime/README.md)。普通启动不会修改运行时文件；启动器自动更新只在 BFV 未运行且完整包校验通过后替换启动器同目录的随附副本，不会替换手动选择、`%APPDATA%\TONGA` 或游戏目录中的副本。

---

## 构建与测试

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
└── docs/                          # 设计文档与开发记录
```

### 构建、测试与发布命令

需要 Windows 10 / 11 x64 和 **.NET SDK 8.0 或更高版本**（需包含 Windows 桌面开发组件）。在仓库根目录（`TongaPilot.sln` 所在目录）使用 PowerShell 执行；若 `dotnet` 不在 PATH 中，可给脚本传入 `-DotNetPath 'C:\Program Files\dotnet\dotnet.exe'`。完整的环境要求、项目配置、测试与发布细节和常见排错见 [编译与构建](docs/编译与构建.md)，各脚本的参数说明见 [scripts/README.md](scripts/README.md)。

```powershell
# 1. 检查构建环境（只读，可随时运行）
.\scripts\check-environment.ps1

# 2. 构建 Debug 与 Release
.\scripts\build.ps1

# 3. 运行 Debug 与 Release 的离线自动化测试（默认先构建）
.\scripts\test.ps1

# 4. 可选：运行 Debug 与 Release 的 UI 冒烟测试（每个配置运行一次）
.\scripts\ui-smoke-test.ps1

# 5. 发布框架依赖版和自包含版到 dist\ 下
.\scripts\publish.ps1

# 6. 提交前/发布前的完整验证（构建、测试、UI 冒烟、发布与产物校验）
.\scripts\verify.ps1
```

脚本会按需构建并输出 `dotnet` 的完整参数，任一命令失败时以非零退出码结束。可用 `-Configuration Debug` 或 `-Configuration Release` 选择单个配置（`build.ps1`、`test.ps1`、`ui-smoke-test.ps1`），`test.ps1` 可加 `-NoBuild`，`publish.ps1` 可用 `-Mode FrameworkDependent` 或 `-Mode SelfContained` 只发布一个版本。`verify.ps1` 还支持 `-SkipTests`、`-SkipUiSmoke`、`-SkipPublish`。若本机 PowerShell 执行策略阻止脚本，可使用 `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify.ps1`，或按 [编译与构建](docs/编译与构建.md) 的说明手动执行命令。

两个发布目录都会生成 `TongaPilotLauncher.exe` 和同目录的 `Tonga.dll`（`dist\` 不入库）。框架依赖版需要本机安装 .NET Desktop Runtime 8 或更高版本，自包含版可直接运行。完整的自动化覆盖范围见 [CI 与合并验证](docs/CI与合并验证.md) 和 [编译与构建](docs/编译与构建.md)。

---

## 文档索引与参考

- **项目设计与开发文档**：
  - [整体设计与实现](docs/整体设计与实现.md) — 项目定位、分层架构、启动与协议流程
  - [UI 设计与实现](docs/UI设计与实现.md) — HUD 主题、窗口结构、交互规则与本地化
  - [架构与协同开发](docs/架构与协同开发.md) — 页面模块、在线/局域网解耦与版本协同
  - [CI 与合并验证](docs/CI与合并验证.md) — 自动化检查、分支保护与发布构建
  - [TONGA 运行时接口与行为约束](docs/TONGA运行时接口与行为约束.md) — 注入时序、控制协议与目录接口
  - [局域网运行时模式](docs/局域网运行时模式.md) — 局域网补丁、会话文件与使用边界
  - [TongaLanPatch 构建说明](tools/TongaLanPatch/README.md) — V9 基线、补丁构建与哈希
  - [版本更新说明](docs/releases/版本更新说明.md) — 已发布 release 版本的更新内容汇总
  - [文档总览](docs/README.md) · [历史开发与验证记录](docs/development/README.md) · [协作者规范 (AGENTS.md)](AGENTS.md)

---

## 致谢
  - [MarneBF/Tonga-Bots](https://github.com/MarneBF/Tonga-Bots) — 随附人机插件与上游行为逻辑
  - [MARNE / TONGA Launcher API Wiki](https://marne.io/wiki/launcher-api) — Tonga 运行时及服务器接口说明
  - [BFV-Tonga-Toolkit](https://github.com/mkswel/BFV-Tonga-Toolkit) — Tonga-Admin-V9 运行时基线与 Longa 背景参考

---

## 开源许可

本仓库的启动器源码采用 **[GNU GPL v3.0](LICENSE)** 开源许可。  
《战地 5》、`Tonga.dll`、TONGA 官方服务及相关第三方组件各自归属其原有权利人与许可协议，本项目源码许可不自动覆盖上述第三方组件。

启动器仅用于非商业社区使用，《战地 5》相关权利归 Electronic Arts Inc. / DICE 所有。

---

## Star 历史

<a href="https://www.star-history.com/?type=date&repos=OldCat-CN%2FTonga-Pilot">
 <picture>
   <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/chart?repos=OldCat-CN/Tonga-Pilot&type=date&theme=dark&legend=top-left" />
   <source media="(prefers-color-scheme: light)" srcset="https://api.star-history.com/chart?repos=OldCat-CN/Tonga-Pilot&type=date&legend=top-left" />
   <img alt="Star History Chart" src="https://api.star-history.com/chart?repos=OldCat-CN/Tonga-Pilot&type=date&legend=top-left" />
 </picture>
</a>
