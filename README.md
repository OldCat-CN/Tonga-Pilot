<h1 align="center">
  <img src="src/TongaPilot.App/Assets/launcher-icon.svg" alt="Tonga-Pilot 项目图标" width="78" height="78"> <img src="src/TongaPilot.App/Assets/tonga-pilot-wordmark.svg" alt="TONGA PILOT" width="600">
</h1>

<p align="center">
  面向《战地 5》（Battlefield V）TONGA 运行时的独立开源启动器，适用于 <strong>Windows 10 / 11 x64</strong>
</p>

<p align="center">
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/releases"><img src="https://img.shields.io/badge/version-1.5.0-blue?style=flat" alt="version 1.5.0"></a>
  <a href="https://dotnet.microsoft.com/zh-cn/download"><img src="https://img.shields.io/badge/.NET-%E2%89%A58.0-f97316?style=flat" alt=".NET ≥8.0"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-green?style=flat" alt="license GPL-3.0"></a>
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/stargazers"><img src="https://img.shields.io/github/stars/OldCat-CN/Tonga-Pilot?label=stars&amp;style=flat&amp;color=dfb317" alt="GitHub stars"></a>
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/issues"><img src="https://img.shields.io/badge/issue-welcome-8b5cf6?style=flat" alt="Issue welcome"></a>
</p>

<p align="center">
  简体中文 | <a href="README.en.md">English</a>
</p>

Tonga-Pilot 不再依赖原版 `TongaLauncher.exe`：用一个「启动游戏」入口完成启动、加载运行时并连接，随后即可浏览和加入在线服务器、创建并管理在线或局域网房间、调整服务器设置和使用管理工具。在线功能兼容原版 `Tonga.dll` 与 TONGA 官方公共目录；局域网联机则使用随附运行时。前端以 WinUI 3 重写，保留原有深色 HUD / Sci-Fi FUI 界面、透明指令轨、切角卡片与按钮、启动加载动画、HUD 弹窗、页面布局与背景，并支持简体中文与 English。

> [!NOTE]
> **版本状态**：最新 release 版本 `1.5.0`（详见 [版本更新说明](docs/releases/版本更新说明.md)）。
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

- **一键启动**：支持通过Steam/EA启动游戏；启动成功后解锁房间、控制台、设置与管理功能。
- **在线服务器浏览**：支持 TONGA 公共服务器目录。
- **房间与服务器设置**：支持在线和局域网开房，提供 49 项社区游戏设置、可编辑的主地图与后续轮换队列，以及房间默认设置。
- **局域网联机**：支持在同一私有 IPv4 子网内创建、发现和加入局域网房间。
- **Bot 行为控制**：支持 20 项局内人机行为控制。详见 [Bot 行为控制](docs/Bot行为控制.md)。
- **Bot 插件状态与更新**：支持一键更新最新人机插件，支持自定义代码仓库和可配置的 CNB 镜像；主仓库为 GitHub 时，仅在 GitHub 不可访问后才尝试 CNB 镜像，并标明实际使用的来源；从旧版本升级时会自动把旧默认仓库切换到当前官方仓库（自定义仓库保持不变）；启动页入口会按当前安装状态显示「安装人机插件」或「更新人机插件」。
- **Tonga启动器修复**：在原版启动器基础上，新增局域网联机、配置本地持久化存储等功能，修复房间设置修改失效、移除战地一遗留设置项、武器列表加载失效、换边失效、踢除人机闪退等问题。
- **语言支持**：支持简体中文与 English。

---

## 快速开始

### 环境要求

- **操作系统**：Windows 10 / 11 x64
- **游戏本体**：已安装《战地 5》（启动器会自动探测，也可在「设置与诊断」中手动指定 `bfv.exe`）
- **运行时环境**：两个发行版都随包携带 Windows App SDK 1.8 / WinUI 3 所需的原生与托管组件，无需另装 Windows App Runtime。
  - **lite 版**（Release ZIP 文件名以 `-win-x64-lite.zip` 结尾）：需安装 x64 的 **.NET Runtime 8 或更高版本**（会使用本机已安装的最高主版本）；根目录的原生引导器会启动 `runtime\app\` 中的 WinUI 主体，不能只复制根 exe。启动时若未找到可用的 .NET，系统对话框会提供官方 .NET 下载页和 full 版发布页；安装后可直接重新检测。
  - **full 版**（Release ZIP 文件名以 `-win-x64-full.zip` 结尾）：单文件 exe 已内置 .NET 8 与 WinUI 3 / Windows App SDK 载荷，开箱即用；同目录仍需保留 `Tonga.dll` 与 `bots`。
- **权限说明**：启动前需要对 BFV 目录中的 `EAAntiCheat.GameServiceLauncher.exe` 做临时重命名；若目录权限不足，请以管理员身份运行启动器

### 使用步骤

1. **完全退出游戏进程**：确保当前没有正在运行的 `bfv.exe` 或 EAAC 进程。
2. **检查路径（首次使用推荐）**：打开 `TongaPilotLauncher.exe`，点击启动页的「设置与诊断」，确认 `bfv.exe` 与 `Tonga.dll` 路径无误；语言可在底部状态栏右侧的下拉框中即时切换，当前值始终显示且可连续选择不同语言。不确定怎么操作时，可点击底部状态栏的「帮助」查看各模块的按钮与功能说明。
3. **启动游戏**：点击启动页「启动游戏」拉起游戏。启动器会自动完成运行前准备、拉起启动链、加载 `Tonga.dll` 并连接控制端口；启动成功后解锁房间、控制台、设置与管理功能，连接断开后自动重新锁定。运行中的游戏退出或控制连接意外断开时，启动器会显示对应的确认提示、同步更新状态并返回启动页。如果启动长时间无进展或连续失败，状态卡会按需显示「清理后台进程」；确认清理后重新点击「启动游戏」。
4. **使用功能页**：连接成功后进入主菜单，通过左侧「在线对战 / 局域网对战」双战区和右侧「更多工具」进入各功能页；顶部透明 HUD 指令轨在右上角以白色文字提供返回、返回主菜单、关闭房间和返回启动页等操作：
   - 左侧双战区按联机方式分组：在线区进入「创建在线对战」「加入在线对战」，局域网区进入「创建局域网对战」「浏览局域网对战」；
   - 在线和局域网房间设置页右侧会直接显示服务器规则，可在创建房间前调整；规则按兵种、配备、其他、规则、载具、武器六组纵向展开，顶部分类标签显示项数并可直接跳到对应分组，超出卡片高度时只在规则面板内滚动。兵力值、回合时间位于“规则”，刷新率、模式标志和在线代理位于房间参数编辑区，并会保持到下一次开房。房间设置页左侧会同步显示当前房间参数卡，底部操作条把状态提示放在左侧、创建对战放在右侧，并与“游戏模式和地图”保持主次顺序；窄窗口下按钮会移到状态下方。局域网房间设置卡片不显示内部滚动条，窗口变窄时仍可滚动查看内容。启动器会为房间自动载入已保存的默认地图，没有有效默认值时回退到合法地图；“游戏模式和地图”页始终保留一个可编辑的开局/当前地图主槽位，创建对战不再要求预先加入队列。每个回合进行一局，开始下一回合时由游戏自动换边；每个轮换项可设置自己的回合数（该地图连续进行的局数）。后续轮换可以为空，非空时按顺序循环轮换，清空后只重复当前地图；房间进行中修改主槽位只在下一次“开始下一回合”生效。“游戏模式和地图”页的左右卡片保持固定高度：后续队列不足时用与真实队列等宽的空位占位，超出时只在队列视口内滚动；左侧空白使用低对比的轨道几何与 ROTATION 水印装饰，底部保留当前周期、后续队列数量和队尾行为；“修改”按钮位于主地图卡右侧，主地图状态只显示模式和回合数。地图列表中，美军阵营替换关卡（扭曲钢铁、战车风暴）会标注“（美军）”，英文界面为“(US)”，便于与同名普通关卡区分。
   - 独立“服务器设置”页把六类 49 项规则放在三列等高分栏中，布尔规则按双列显示，兵力值、回合时间等百分比规则使用滑块与带 `%` 后缀的数字框同步调节；顶部配置信息和底部操作条固定，窗口较窄时只滚动中间规则板。规则修改会即时标记为待保存，页面与分类汇总会同步更新，恢复默认、载入和保存按钮固定显示。
   - 在线房间列表中单击房间可查看详情并参战或观战；点击参战或观战前会重新读取房间最新详情，按最新密码状态询问，无法确认房间状态时不会继续加入。详情页左侧以紧凑参数卡显示地图缩略图和关键参数，并在下方以四列展示完整玩家名单；右侧按战地 5 的 49 项服务器规则分组两列展示，TONGA 公共目录未公开的项显示为「——」。窄窗口下名单改为每队单列，并可在名单区域滚动。刷新或搜索时的目录计数显示「加载中…」或已加载进度，不会先显示「未加载」；后续页在后台加载完成后自动补全筛选、计数和分页。
   - 局域网房间列表中选中房间后可打开详情并确认加入；详情页同样使用紧凑参数卡和地图缩略图，在左栏保留加入确认与广播信息，右侧显示房主广播的 49 项启动器规则。
   - 房主开服后可进入「房间控制台」；创建局域网对战成功后会进入「局域网房间控制」页。两个房间控制页采用相同的左栏布局：上方的房间参数卡显示已提交的目标地图缩略图、模式、玩家数、刷新率和密码状态，并在进图或开始下一回合后等待游戏确认期间标记「游戏加载中」；确认加载完成后标记变为「当前地图」。两页的参数卡都会横排显示当前主地图和后续轮换地图。下方控制卡紧凑显示说明和工具区，局域网页另显示网卡地址、不再显示查房码与复制按钮；服务器设置、Bot 行为和控制台收拢为三张等宽紧凑工具卡，默认窗口下保持单行。底部固定回合操作区从左到右依次是「保存为房间默认设置」「游戏模式和地图」「开始下一回合」，开始下一回合保持强调样式。房间控制页不再编辑服务器名称、加入密码、刷新率或模式标志，这些值沿用房间设置并保持到下一次开房。右侧玩家名单改为固定高度双栏，两阵营之间有中轴 VS 分隔，底部集中展示成员操作与 Bot 操作；名单随回合和运行时状态刷新，新增、移除、换队和统计数据变化会尽量原地更新，避免整张名单闪烁。两队标题采用随附运行时提供的真实阵营，无法识别时显示「队伍 1 / 队伍 2」，不按地图名推断。新增或移除 Bot 时可在同一弹窗选择数量和均衡分配、队伍 1 或队伍 2。
   - 如需调整 Bot，从主菜单或在线、局域网房间控制页进入共用同一页面的“Bot 行为”。页面顶部按四个分类切换，选中分类的项用左右两张对照卡展示：左边显示带“实时”标记的当前值，右边用滑块调整草稿；每项只保留名称、一句“提高后 / 降低后”的作用说明和数值，不再显示底层参数。顶部服务器实例目录只读展示，不能在此页修改。顶部“调整范围”可选双方或单支队伍：“双方”页只显示两队相同的当前值；两队当前值不同时该行显示“— / 双方不一致”，不显示增减量，但仍可在右侧设置统一目标，保存并应用确认后两队一起生效。单队页可单独修改队伍 1 或队伍 2，独立于全局值的行会标“本队独立”。拖动只修改草稿并出现“待保存”；“实时”标记下的当前值也不会随拖动改变，点击“保存并应用”并等待确认成功后才同步当前值。没有房间时只保存配置，下一次创建在线或局域网房间时自动应用。“恢复默认”只把与当前有效值不同的项标为待保存，数值已一致的项不算修改；“恢复默认”和“放弃更改”只修改草稿，仍需点击“保存并应用”。
5. **更新启动器**：启动页会先按当前界面语言显示上次缓存的发布更新日志，并按标题、段落、列表和行内代码排版，切换语言时立即改用对应语言的说明；再按设置自动检查最新 Release，也可点「检查更新」；日志未变化时不会重复下载，有新版本时点「立即更新」。更新前必须完全退出 Battlefield V。启动器会下载并校验更新，然后自动安装并重新启动。设置页的「启动器更新」可更换 GitHub 更新仓库、填写 CNB 镜像仓库（默认 `https://cnb.cool/OldCat-CN/Tonga-Pilot`）、留空禁用回退，并关闭启动时自动检查；GitHub 不可访问时才尝试镜像，设置页右上角可直接「保存修改」。
6. **结束与退出**：点击主菜单顶部的「返回启动页」会先弹出确认框；选择「关闭游戏并返回」后，启动器会关闭由本次启动器启动的 Battlefield V（无响应时会被强制结束），成功退出后返回启动页，不结束 Steam 或 EAAC 服务。关闭房间时会重复发送返回大厅命令，确保游戏回到大厅；关闭失败则留在当前页面并提示。关闭启动器时，如果本次启动器跟踪的 Battlefield V 仍在运行，会弹出确认框；选择「确认关闭」后先关闭游戏（无响应时会被强制结束）并等待退出，再关闭启动器；选择「取消」则留在启动器。未由本次启动器跟踪的游戏不会被关闭。

> [!TIP]
> **局域网模式提示**：1.5.0 将局域网 LL1 升级至 v3，与 1.4.0 使用的旧 v2 互不兼容，无法与旧版房主或成员互相发现或加入；房主和所有成员需要使用同一版本的 Tonga-Pilot，以及随启动器分发、支持 LAN 模式的 `Tonga.dll`。仅支持同一私有 IPv4 子网；Windows 防火墙首次弹窗时请允许专用网络访问。游戏仍需登录 EA/Steam。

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
lite（框架依赖）/
├── TongaPilotLauncher.exe   # 原生引导器（检查 .NET 后启动托管主体）
└── runtime\
    ├── Tonga.dll            # 随附 TONGA 运行时（Tonga-Admin-V9 + LAN 补丁 + 专长重置修复）
    └── app\                 # 托管 WinUI 3 主体、Windows App SDK 本地载荷与 XAML 资源

full（自包含）/
├── TongaPilotLauncher.exe   # 自包含单文件主程序
└── Tonga.dll                # 随附 TONGA 运行时

```

- **数据位置与迁移**：启动器默认使用 `%LOCALAPPDATA%\TongaPilot`。首次启动时会从旧程序目录和前代 `%LOCALAPPDATA%\TongaLan` 导入缺失的启动器数据，旧文件保留；旧版设置中的地图/模式/代理选项会迁移到房间默认值。TONGA 运行时数据不会复制到启动器目录，`Tonga.cfg` 主机默认值和 `ServerSettings.txt` 需在界面中显式导入，不导入加入密码或 RCON 密码。
- **`Tonga.dll` 加载优先级**：`用户手动指定路径` > 随启动器分发的 `Tonga.dll` > `%APPDATA%\TONGA\Tonga.dll`。lite 的随附副本位于 `runtime\Tonga.dll`，full 位于主程序同目录。当前随附副本基于 Tonga-Admin-V9 并加入 [TongaLanPatch](tools/TongaLanPatch/README.md) 局域网补丁与专长重置修复，来源、大小与 SHA-256 校验值见 [runtime/README.md](runtime/README.md)。普通启动不会修改运行时文件；启动器自动更新只在 BFV 未运行且完整包校验通过后替换安装目录中的发布载荷，不会替换手动选择、`%APPDATA%\TONGA` 或游戏目录中的副本。
- **自动更新与文件清理**：lite 更新会在新包完整校验后准备候选安装目录，再整体切换并替换引导器与 `runtime\`。Bot 插件源码由用户在启动器中下载到 `%LOCALAPPDATA%\TongaPilot\bot-plugin`，不会随启动器发布包或自动更新被覆盖。用户设置、日志、更新缓存和 Bot 数据不随安装目录替换。

---

## 构建与测试

### 仓库结构

```text
TongaPilot.sln
├── src/
│   ├── TongaPilot.Core/          # 与界面无关的核心逻辑
│   ├── TongaPilot.Application/  # 与 UI 框架无关的应用服务、会话/门禁、视图模型基类与展示模型
│   └── TongaPilot.App/           # WinUI 3 入口、窗口外壳、平台适配、ViewModel 与 XAML 页面
│       ├── Platform/             # 窗口主题/材质、对话框、文件选择、剪贴板、UI 调度适配
│       ├── ViewModels/           # 页面状态、命令、校验与生命周期
│       ├── Views/                # 启动、设置、帮助、主菜单、在线/局域网与工具页 XAML
│       └── Controls/             # 房主设置、服务器规则与玩家面板等共享 XAML 控件
├── runtime/                      # 随发布包附带的 Tonga.dll 及说明
├── scripts/                      # 构建、测试、发布等 PowerShell 脚本
├── tests/TongaPilot.Tests/       # 离线自动化测试
├── tools/TongaLanPatch/          # 局域网运行时补丁源码与构建工具
└── docs/                          # 设计文档与开发记录
```

### 构建、测试与发布命令

需要 Windows 10 1809 / 11 x64 和 **.NET SDK 8.0 或更高版本**；WinUI 3 所需的 Windows App SDK 1.8 与 Windows SDK BuildTools 由 NuGet 固定版本恢复。在仓库根目录（`TongaPilot.sln` 所在目录）使用 PowerShell 执行；若 `dotnet` 不在 PATH 中，可给脚本传入 `-DotNetPath 'C:\Program Files\dotnet\dotnet.exe'`。完整的环境要求、项目配置、测试与发布细节和常见排错见 [编译与构建](docs/编译与构建.md)，各脚本的参数说明见 [scripts/README.md](scripts/README.md)。

```powershell
# 1. 检查构建环境（只读，可随时运行）
.\scripts\check-environment.ps1

# 2. 构建 Debug 与 Release
.\scripts\build.ps1

# 3. 运行 Debug 与 Release 的离线自动化测试（默认先构建）
.\scripts\test.ps1

# 4. 可选：运行 Debug 与 Release 的 UI 冒烟测试（默认 core 档，每个配置运行一次）
.\scripts\ui-smoke-test.ps1

# 5. 发布 lite 和 full 的内部构建目录到 dist\ 下
.\scripts\publish.ps1

# 6. 提交前/发布前的完整验证（构建、测试、UI 冒烟、发布与产物校验）
.\scripts\verify.ps1
```

脚本会按需构建并输出 `dotnet` 的完整参数，任一命令失败时以非零退出码结束。可用 `-Configuration Debug` 或 `-Configuration Release` 选择单个配置（`build.ps1`、`test.ps1`、`ui-smoke-test.ps1`），`test.ps1` 可加 `-NoBuild`，`publish.ps1` 可用 `-Mode FrameworkDependent` 或 `-Mode SelfContained` 只发布一个版本。`verify.ps1` 还支持 `-SkipTests`、`-SkipUiSmoke`、`-SkipPublish`。`ui-smoke-test.ps1` 默认只跑轻量 `core` 冒烟；需要全部细节回归时加 `-Profile Full`，只跑某组时加 `-Detail popup,styles,settings-layout,release-notes,main-menu,lan-mode`（按需选择）。`verify.ps1` 会自动在所选构建配置中的一个运行 `full`，其余构建配置和两个发布目录只跑 `core`。若本机 PowerShell 执行策略阻止脚本，可使用 `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify.ps1`，或按 [编译与构建](docs/编译与构建.md) 的说明手动执行命令。

两个发布目录都会生成 `TongaPilotLauncher.exe`（`dist\` 不入库），Release 页面上的 ZIP 则分别命名为 `Tonga-Pilot-x.y.z-win-x64-lite.zip` 和 `Tonga-Pilot-x.y.z-win-x64-full.zip`。lite 的根目录为原生引导器和 `runtime\`，随附运行时位于 `runtime\Tonga.dll`，托管主体位于 `runtime\app\`；它需要本机安装 .NET Runtime 8 或更高版本。full 为单文件 exe，仍在同目录保留 `Tonga.dll`，可直接运行。两个版本都已包含 Windows App SDK 1.8 / WinUI 3 本地运行时。完整的自动化覆盖范围见 [CI 与合并验证](docs/CI与合并验证.md) 和 [编译与构建](docs/编译与构建.md)。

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
  - [MarneBF/Tonga-Bots](https://github.com/MarneBF/Tonga-Bots) — 人机插件原版仓库，上游行为逻辑来源
  - [mkswel/Tonga-Bots](https://github.com/mkswel/Tonga-Bots) — 在原版基础上针对本启动器完成适配的版本，插件由用户在启动器中下载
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
