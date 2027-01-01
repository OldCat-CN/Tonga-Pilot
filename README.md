<h1 align="center">
  <img src="src/TongaPilot.App/Assets/launcher-icon.svg" alt="Tonga-Pilot 项目图标" width="78" height="78"> <img src="src/TongaPilot.App/Assets/tonga-pilot-wordmark.svg" alt="TONGA PILOT" width="600">
</h1>

<p align="center">
  面向《战地 5》（Battlefield V）TONGA 运行时的独立开源启动器，适用于 <strong>Windows 10 / 11 x64</strong>
</p>

<p align="center">
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/releases"><img src="https://img.shields.io/badge/version-1.5.3-blue?style=flat" alt="version 1.5.3"></a>
  <a href="https://dotnet.microsoft.com/zh-cn/download"><img src="https://img.shields.io/badge/.NET-%E2%89%A58.0-f97316?style=flat" alt=".NET ≥8.0"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-green?style=flat" alt="license GPL-3.0"></a>
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/stargazers"><img src="https://img.shields.io/github/stars/OldCat-CN/Tonga-Pilot?label=stars&amp;style=flat&amp;color=dfb317" alt="GitHub stars"></a>
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/issues"><img src="https://img.shields.io/badge/issue-welcome-8b5cf6?style=flat" alt="Issue welcome"></a>
</p>

<p align="center">
  简体中文 | <a href="README.en.md">English</a>
</p>

Tonga-Pilot 不再依赖原版 `TongaLauncher.exe`：用一个「启动游戏」入口完成启动、加载运行时并连接，随后即可浏览和加入在线服务器、创建并管理在线或局域网房间、调整服务器设置和使用管理工具。在线功能兼容原版 `Tonga.dll` 与 TONGA 官方公共目录。前端以 WinUI 3 重写，并支持简体中文与 English。

> [!NOTE]
> **版本状态**：最新 release 版本 [`1.5.3`](https://github.com/OldCat-CN/Tonga-Pilot/releases/tag/v1.5.3)（详见 [版本更新说明](docs/releases/版本更新说明.md)）。
>
> 本项目仅为启动器外壳。运行仍需本机已安装《战地 5》及 Steam / EA 启动环境，并遵守各自原有许可。


## 使用限制与禁止条例

> **使用前必读：本启动器及其全部功能仅允许用于 TONGA 服务器和局域网私有服务器；严禁用于《战地 5》官方服务器和官方社区服务器。**

> **启动游戏后强制自动离线，不提供关闭选项。** 启动器在启动或连接前会校验所选 `Tonga.dll` 是否支持强制离线握手，不支持时拒绝启动或连接；强制离线只影响 BFV/EA 的在线状态显示，不代表可以绕过 EA/Steam 登录或下方的服务器限制。

- **允许范围**：本启动器及相关功能（包括但不限于启动与注入、EAAC 临时处理、RCON 连接、房间创建/加入、房间控制台、控制台、管理命令、地图轮换、服务器设置以及局域网发现/直连）仅允许用于：
  - 通过 TONGA 运行时接入的 TONGA 服务器；
  - 私有 IPv4 内网或已加入的虚拟局域网（如 Radmin VPN）中、由使用者自行搭建或已获得服务器所有者明确授权的局域网私有服务器。
- **禁止范围**：严禁在《战地 5》官方服务器、官方社区服务器，以及除上述允许范围外未经服务器所有者明确授权的服务器上使用本启动器或其任何功能。不得借助本启动器规避 EA、Steam、服务器或 TONGA 的服务条款、反作弊规则和社区准则。
- 上述限制不改变 Battlefield V、`Tonga.dll`、TONGA 及其服务的原有许可和条款；本项目的许可或分发不构成对任何官方服务器、官方社区服务器或第三方服务器的使用授权。


## 介绍视频

- [战地五怎么局域网跟舍友联机打人机？我们把启动器重做了一遍【战地5启动器】](https://www.bilibili.com/video/BV1jV2wzNEUq/)（Bilibili）


## 核心特性

- **一键启动**：支持通过Steam/EA启动游戏（Epic Games Store 版本会自动识别并通过 EA 启动）；启动成功后解锁房间、控制台、设置与管理功能。
- **启动后强制自动离线**：启动器不提供自动离线开关；连接成功并等待游戏进入主菜单后，会自动请求 TONGA 将 BFV 切到离线状态。所选 `Tonga.dll` 不支持强制离线握手时，启动器会拒绝启动或连接。仅影响在线状态显示，不会让游戏完全离线，仍需 EA/Steam 登录；禁止使用启动器进入官方服务器或官方社区服务器。
- **MOD 管理**：启动页的 MOD 卡片只显示已启用 MOD 数量；仅在存在已导入的本地更新、已启用但尚未安装、启用列表有尚未安装的更改或安装记录异常时显示对应提示，没有更新时不显示提示。导入、安装、启用、排序、卸载和应用更新均在独立的「MOD 管理」页完成。管理页分左右两列：左右两列列表的标题都优先显示通过当前来源与完整文件哈希校验的模组库标题（按当前界面语言），没有有效模组库元数据时回退到 `.fbmod` 包内标题；左侧「本地插件目录」直接平铺保存原始 `.fbmod` 文件，提供本地插件搜索框和「导入」（仅 `.fbmod`）、「打开插件目录」「刷新」，可按标题、作者、分类或文件名即时筛选；搜索只改变显示，不改变已勾选插件，安装仍处理完整待安装队列。左侧可勾选尚未安装的本地插件并逐项「删除」；勾选后插件立即默认追加到右侧统一列表的末尾并显示“等待安装”，可与已安装插件一起拖动或用箭头移到任意位置、或点击「移除」，无需单独安装；右侧列表的实际顺序就是最终安装顺序。右侧「保存修改」按右侧列表实际顺序保存并安装已启用插件和待安装插件；该按钮始终显示在右列右上角，没有可保存改动（包括右列为空）时保持禁用，右列空状态居中显示几何图形与“暂未安装插件”；MOD 管理页右下角提示使用前仔细阅读详情页面或来源页的模组说明，运行相关问题可在 GitHub 反馈，模组相关问题请联系原作者。也可以把 `.fbmod` 直接拖入 `%LOCALAPPDATA%\TongaPilot\mods` 后点「刷新」获取。右侧统一列表同时包含已安装插件和待安装插件；已安装项可勾选启用/禁用、应用更新和「卸载」，全部右侧项可拖动或使用箭头调整顺序，右侧启用/排序修改和待安装插件统一由「保存修改」应用；未保存的修改只在本次启动器运行期间保留，关闭启动器后会丢失并恢复为当前实际安装状态；点击「浏览模组库」不会触发离开确认，草稿和待安装队列会在返回后继续保留；离开管理页时选择「丢弃修改并返回」会立即恢复当前活动安装配置并清空待安装队列；未启用的插件卡片会灰显，待安装项显示“等待安装”。勾选或调整列表时会即时检测已声明的不兼容、依赖及版本要求、加载先后约束和重复安装项，依赖版本优先使用模组库标准化后的目录版本（如 v1 与 1.0.0 等价）并兼容包内旧式版本号；声明的不兼容、依赖缺失、依赖版本不符和加载顺序违规律会作为需要确认的风险项，在点击「保存修改」时弹窗说明，用户可「了解风险并安装」或「取消」；重复文件名和同一插件多版本仍会阻止保存。手动导入或拖入、缺少插件库资料的插件仍可正常安装并显示无法完成该项检测的提醒。两侧都显示包内图标、标题、作者、分类和版本，缺少图标时显示占位。原始 `.fbmod` 始终保留在插件目录；右侧「卸载」只删除安装写入的数据，左侧「删除」才删除原始文件（如果已安装会同步卸载）。若卸载使当前安装失效且仍有已启用插件，会明确提示这些插件需重新安装，并由唯一的「保存修改」按钮重新安装；点击「浏览模组库」进入模组库不会触发离开确认，并保留当前会话草稿和待安装队列；返回、切换到其他页面或关闭时，若有未保存的启用或排序修改，或仍有已启用插件尚未重新安装，会提示「保存修改并返回 / 丢弃修改并返回 / 取消」；选择丢弃会恢复当前活动安装配置（没有有效活动安装时只清除未保存草稿）并清空待安装队列，已生效的卸载或应用更新不会撤销，仅勾选待安装插件不会触发该提示。右侧安装状态行只在需要处理时显示，并把待安装项与启用/排序改动合计为“有 N 项改动”，提示确认后点击“保存修改”或“保存修改”；状态一致时隐藏该行。勾选待安装项、启用/禁用、拖动和排序不再在标题下右侧写入重复的临时提示。上下移动和拖动排序只更新受影响条目，状态区高度保持稳定，列表不会整表闪动。启用、排序或待安装队列不会直接改变游戏当前加载的结果，需要点击「保存修改」应用（有未保存的切换或排序项时会显示数量；没有启用或待安装插件时保存会停用当前已安装的 MOD 数据）；安装弹窗显示大号数字百分比、自动滚动的步骤列表并高亮当前步骤，可取消并清理本次未完成的数据。只有已安装的插件才会参与启动。从模组库下载并校验的插件会保存与文件哈希匹配的版本化详情快照；左右两列每行都在红色操作按钮（删除 / 卸载 / 移除）正上方显示现有 HUD 风格的「详情」按钮，仅具备可验证插件库来源的插件可点击，点击后以只读 HUD 弹窗查看简介、说明、依赖、来源和文件信息；弹窗顶部显示版本、大小、更新日期与状态四枚指标块，内容按编号分区排列，右侧「依赖与兼容」卡片汇总不兼容数量，底部并排显示技术信息与来源卡片，技术信息默认展开且可折叠；直接导入或拖入的插件该按钮保持显示但不可点击。弹窗不会改变两列宽度、滚动位置或未保存状态，也不提供安装、启用或卸载操作。
- **模组库与多选下载**：在「MOD 管理」页头点击「浏览模组库」，可按动态分类、搜索和详情浏览 Tonga-Pilot-Mod 目录，并勾选多个模组后点击「下载所选」。左侧分类先使用启动器本地维护的分类字段立即显示，目录刷新后只增删或更新变化的分类；模组卡片的圆角槽位显示目录提供的 96×96 缩略图（按需加载并按摘要缓存，不下载原图；缺失或失败时保留分类字形）；列表每页显示 20 项，可通过列表底部的「首页」「上一页」「下一页」「末页」切换页码并查看当前页与模组总数，切换筛选或搜索后回到第 1 页；刷新进度和状态提示显示在列表左下角。模组卡片上的作者标签只显示作者名（去掉“作者”前缀），发布包标识直接显示标签原文（不加“RELEASE //”前缀），小于 1 MB 的大小以 KB 显示。下载队列不再在点击下载后自动弹出：页头的「下载队列」按钮显示未完成项数字角标，点击该按钮才打开队列弹窗，可查看每项进度、取消单项或全部；下载运行期间仍可继续点击其他模组的「下载」或「下载所选」追加任务，入队成功后会有一枚缩略芯片飞向页头按钮并更新角标，下载和导入时界面保持可操作；下载完成并通过大小和 SHA-256 校验后加入本地插件目录，不会自动安装或修改游戏文件，安装仍在「MOD 管理」中完成。模组详情右栏提供独立的「附件 / 文档」区，显示作者提供的使用说明、源码或其他参考资料的标题、类型、文件名、大小和说明；每个附件由用户选择保存位置，校验大小和 SHA-256 后保存，不进入安装包队列、本地插件库或游戏目录，也不会自动打开或执行，且不会显示成已下载或已安装。「设置与诊断」提供模组库 GitHub 仓库、CNB 镜像仓库和分支设置；目录固定读取仓库内的 `catalog/index.json`，分支从实际远端分支同步并可选择，GitHub 不可访问时才尝试 CNB 镜像，保存后刷新目录即按新来源与分支加载。模组列表默认按发布包分组排序，并可在下拉框中切换最近更新、名称或大小；目录提供 release 标签时，卡片和详情直接显示 `<tag>` 标签原文（不加前缀），缺少标签的旧目录仍可正常读取并回退到发布时间或更新时间排序。
- **只读 MOD 清单**：主菜单右侧「更多工具」在「Bot 行为」下方提供「MOD 清单」，房主在线或局域网房间控制页的「房间工具」中提供「已应用 MOD」，两者进入同一只读“当前 MOD”页，显示本次启动实际加载的 MOD 和加载顺序；详情可查看简介、依赖、来源、技术信息或清单内已有的基础信息，不提供安装、启用、排序、卸载或更新。局域网成员房间详情的 MOD 校验条只保留一个「MOD 清单」按钮，进入房主与本机两份清单的对比页，可按条查看只读详情，并保留重新检查、复制房主清单和经确认后关闭游戏并前往 MOD 管理。“当前 MOD”页与局域网“MOD 清单”页的条目同样优先显示通过来源和完整文件哈希校验的模组库标题（按当前界面语言），没有有效元数据时回退到启动清单或房主/本机清单标题，复制房主清单时沿用同一显示名称。“当前 MOD”页顶栏只保留「返回」；「MOD 清单」页顶栏保留「返回」和「主菜单」。
- **局域网 MOD 校验**：房主创建局域网房间后，启动器自动提供本次启动实际加载的 MOD 内容清单。成员打开局域网房间详情时会自动核对；缺少、多出、版本不一致、内容不一致或顺序不一致时禁止加入，并可在只读「MOD 清单」页查看双份清单和差异。加载顺序也必须与房主一致。房主无需审批或查看成员的校验结果，房主控制页只提供查看本机已应用 MOD 的只读入口。调整 MOD 需要先关闭游戏，在「MOD 管理」中处理后重新启动游戏。在线房间不执行这项校验。
- **在线服务器浏览**：支持 TONGA 公共服务器目录。
- **房间与服务器设置**：支持在线和局域网开房，提供 49 项社区游戏设置、可编辑的主地图与后续轮换队列，以及房间默认设置。
- **局域网联机**：支持在同一私有 IPv4 子网或虚拟局域网子网内自动发现，也支持输入单个房主 IP（可跨子网）或查房码定向查询并加入局域网房间；Tailscale 等 `/32` 点对点虚拟网卡仅支持定向查询。
- **人机插件适配**：基于 [MarneBF/Tonga-Bots](https://github.com/MarneBF/Tonga-Bots) 适配，支持 20 项局内 Bot 行为控制、Bot 服从房间服务器设置和[Pro 版插件](https://space.bilibili.com/435139199)适配（信号弹、烟雾、修车、载具跟随与硫磺岛路线等），详见 [人机插件适配](docs/人机插件适配.md)。
- **Bot 插件状态与更新**：支持一键更新最新人机插件，支持自定义代码仓库和可配置的 CNB 镜像；下载与安装期间进度平滑更新，界面保持可响应。
- **Tonga启动器修复**：在原版启动器基础上，新增局域网联机、配置本地持久化存储等功能，修复房间设置修改失效、移除战地一遗留设置项、武器列表加载失效、换边失效、踢除人机闪退等问题。
- **语言支持**：支持简体中文与 English。


## 界面截图

以下为简体中文界面的实际截图，点击图片可查看大图。

<table>
  <tr>
    <td align="center" width="50%">
      <a href="docs/assets/screenshots/start-page.png"><img src="docs/assets/screenshots/start-page.png" alt="启动页" width="100%"></a><br>
      <sub>启动页</sub>
    </td>
    <td align="center" width="50%">
      <a href="docs/assets/screenshots/main-menu.png"><img src="docs/assets/screenshots/main-menu.png" alt="主菜单" width="100%"></a><br>
      <sub>主菜单</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <a href="docs/assets/screenshots/online-room-list.png"><img src="docs/assets/screenshots/online-room-list.png" alt="在线房间列表" width="100%"></a><br>
      <sub>在线房间列表</sub>
    </td>
    <td align="center" width="50%">
      <a href="docs/assets/screenshots/lan-room-setup.png"><img src="docs/assets/screenshots/lan-room-setup.png" alt="局域网房间设置" width="100%"></a><br>
      <sub>局域网房间设置</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <a href="docs/assets/screenshots/room-control.png"><img src="docs/assets/screenshots/room-control.png" alt="房间控制" width="100%"></a><br>
      <sub>房间控制</sub>
    </td>
    <td align="center" width="50%">
      <a href="docs/assets/screenshots/game-mode-and-maps.png"><img src="docs/assets/screenshots/game-mode-and-maps.png" alt="游戏模式和地图" width="100%"></a><br>
      <sub>游戏模式和地图</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <a href="docs/assets/screenshots/server-settings.png"><img src="docs/assets/screenshots/server-settings.png" alt="服务器设置" width="100%"></a><br>
      <sub>服务器设置</sub>
    </td>
    <td align="center" width="50%">
      <a href="docs/assets/screenshots/bot-behavior.png"><img src="docs/assets/screenshots/bot-behavior.png" alt="Bot 行为控制" width="100%"></a><br>
      <sub>Bot 行为控制</sub>
    </td>
  </tr>
</table>


## 快速开始

### 环境要求

- **操作系统**：Windows 10 / 11 x64
- **游戏本体**：已安装《战地 5》（启动器会自动探测，也可在「设置与诊断」中手动指定 `bfv.exe`）
- **运行时环境**：两个发行版都随包携带 Windows App SDK 1.8 / WinUI 3 所需的原生与托管组件，无需另装 Windows App Runtime。
  - **lite 版**（Release ZIP 文件名以 `-win-x64-lite.zip` 结尾）：需安装 x64 的 **.NET Runtime 8 或更高版本**（会使用本机已安装的最高主版本）；根目录的原生引导器会启动 `runtime\app\` 中的 WinUI 主体，不能只复制根 exe。启动时若未找到可用的 .NET，系统对话框会提供官方 .NET 下载页和 full 版发布页；安装后可直接重新检测。
  - **full 版**（Release ZIP 文件名以 `-win-x64-full.zip` 结尾）：单文件 exe 已内置 .NET 8 与 WinUI 3 / Windows App SDK 载荷，开箱即用；同目录仍需保留 `Tonga.dll`、`bots` 与 `Frosty`。
- **权限说明**：启动前需要对 BFV 目录中的 `EAAntiCheat.GameServiceLauncher.exe` 做临时重命名；若目录权限不足，请以管理员身份运行启动器

### 使用步骤

1. **完全退出游戏进程**：确保当前没有正在运行的 `bfv.exe` 或 EAAC 进程。
2. **检查路径（首次使用推荐）**：打开 `TongaPilotLauncher.exe`，点击启动页的「设置与诊断」，确认 `bfv.exe` 与 `Tonga.dll` 路径无误；语言可在底部状态栏右侧的下拉框中即时切换，当前值始终显示且可连续选择不同语言。不确定怎么操作时，可点击底部状态栏的「帮助」查看各模块的按钮与功能说明。
3. **准备并启动游戏**：如需 MOD，先点击启动页 MOD 卡片的「MOD 管理」，可直接在左侧「本地插件目录」点击「导入」选择 `.fbmod`（或把 `.fbmod` 拖入插件目录后点击「刷新」），也可在页头点击「浏览模组库」从 Tonga-Pilot-Mod 下载并校验安装包；下载不会自动安装，仍需在「MOD 管理」中勾选要安装的插件。勾选后插件默认追加到右侧统一列表末尾并显示“等待安装”，可与已安装插件一起拖动或用箭头移到任意位置、或点击「移除」；确认检查结果后点击右侧「保存修改」，等待步骤进度弹窗完成。点击「保存修改」安装或修复 MOD 时，启动器会在管理员权限确认后部署随包的 Frosty 游戏侧加载器（`CryptBase.dll`）：游戏目录原本已有同哈希加载器时直接复用，没有时部署，存在未识别的加载器时拒绝覆盖；若游戏目录存在 `bcrypt.dll`，会先备份到启动器数据目录并校验后移走。停用全部 MOD 或卸载使安装失效时恢复原始布局，原本已有的同哈希加载器不会被删除。安装成功后插件以启用状态留在右侧同一列表中，可继续拖动或使用箭头调整顺序并勾选启用/禁用，修改后点击「保存修改」应用。右侧未保存的修改只在本次启动器运行期间保留，关闭后会恢复为当前实际安装状态；离开管理页时选择「丢弃修改并返回」会立即清除草稿和待安装队列并恢复当前活动安装配置；待安装项同样只保留在当前启动器会话。「保存修改」会先检测已声明的不兼容、依赖版本和加载顺序，发现风险项时会弹窗说明并要求确认，用户可「了解风险并安装」或「取消」；重复文件名和同一插件多版本仍会阻止保存；依赖版本优先使用模组库标准化后的目录版本并兼容包内旧式版本号，手动导入、没有插件库依赖资料的插件仍可安装，仅提示无法完成该项检测。右侧「卸载」保留原始文件，左侧「删除」才删除原始文件；若卸载后仍有已启用插件需要重新安装，点击「保存修改」后才会重新生成并加载它们，离开管理页时也会提示保存或丢弃修改。右侧安装状态行会合计待安装项与排序改动数量，一致时隐藏，并统一提示确认后点击“保存修改”，存在风险项时追加数量。进度弹窗会显示当前步骤的数字百分比并自动滚动到高亮行，可随时取消，取消只清理本次未完成的数据。启动游戏时只校验并加载已安装结果，不再自动安装，随后走同一个 EAAC、Steam/EA 启动、`Tonga.dll` 注入和连接流程。有启用插件尚未安装时，启动前会先确认是否不带 MOD 启动；若 BFV 游戏文件变化或活动安装数据完整性检查导致已安装结果失效，会提示回到管理页重新安装；启动器安装组件或 Frosty 组件更新不会单独阻止已有的完整 MOD 数据启动，下一次显式保存修改会按当前组件重建。启动成功后解锁房间、控制台、设置与管理功能，连接断开后自动重新锁定。运行中的游戏退出或控制连接意外断开时，启动器会显示对应的确认提示、同步更新状态并返回启动页。如果启动长时间无进展或连续失败，状态卡会按需显示「清理后台进程」；确认清理后重新点击「启动游戏」。
4. **使用功能页**：连接成功后进入主菜单，通过左侧「在线对战 / 局域网对战」双战区和右侧「更多工具」进入各功能页：
   - 左侧双战区按联机方式分组：在线区进入「创建在线对战」「加入在线对战」，局域网区进入「创建局域网对战」「浏览局域网对战」；
   - 在线和局域网房间设置页右侧会直接显示服务器规则，可在创建房间前调整；可在“游戏模式和地图”页编辑地图队列。
   - 在线房间列表中单击房间可查看详情并参战或观战。
   - 局域网房间列表中选中房间后可打开详情并确认加入；未选中房间时「查看详情」和「复制查房码」保持禁用并统一灰显。
   - 局域网房间详情的 MOD 校验条只有一个「MOD 清单」按钮，进入房主与本机清单的只读对比页；与房主不一致时不能加入，按提示关闭游戏并前往「MOD 管理」安装一致内容，重新启动游戏后再返回房间。
   - 主菜单右侧「更多工具」中的「MOD 清单」和房主控制页的「已应用 MOD」进入只读“当前 MOD”页；页面不修改安装、启用、排序或房间设置。在线成员房间详情不显示不可靠的房主 MOD 入口。
   - 使用 Radmin VPN 等可转发广播的虚拟局域网时，先完成组网并在「局域网网卡」选择对应虚拟网卡，支持自动发现；Tailscale 等 `/32` 点对点虚拟网卡仅支持定向查询。普通物理大网段（比如校园网）或点对点虚拟网卡可输入房主 IP 或完整查房码定向查询，推荐首选查房码搜索。
   - 如需调整 Bot，从主菜单或在线、局域网房间控制页进入共用同一页面的“Bot 行为”。
5. **更新启动器**：打开启动器默认自动检查最新 Release；有新版本时点「立即更新」。更新前必须完全退出 Battlefield V。启动器会下载并校验更新，然后自动安装并重新启动。设置页的「启动器更新」可更换 GitHub 更新仓库、 CNB 镜像仓库；GitHub 不可访问时才尝试镜像。下载和校验期间进度平滑更新，界面保持可操作。
6. **结束与退出**：点击主菜单顶部的「启动页」会先弹出确认框；选择「关闭游戏并返回」后，启动器会关闭由本次启动器启动的 Battlefield V，成功退出后返回启动页，不结束 Steam 或 EAAC 服务。关闭启动器时，如果本次启动器跟踪的 Battlefield V 仍在运行，会弹出确认框；选择「确认关闭」后先关闭游戏（无响应时会被强制结束）并等待退出，再关闭启动器；选择「取消」则留在启动器。未由本次启动器跟踪的游戏不会被关闭。

> [!TIP]
> **局域网模式提示**：1.5.0 将局域网 LL1 升级至 v3，与 1.4.0 使用的旧 v2 互不兼容，无法与旧版房主或成员互相发现或加入；房主和所有成员需要使用同一版本的 Tonga-Pilot。物理网卡要求 RFC1918 私有地址，Windows 识别为虚拟网卡的接口可使用自身地址段，不再限定组网软件名称。可自动识别 `Radmin`、`Hamachi`、`ZeroTier`、`Tailscale`、`WireGuard`、`EasyTier`、`Astral Game`等以及后续新增的同类虚拟网卡。带子网广播的虚拟网卡通常可使用自动发现；Tailscale 等默认以单个 `/32` 地址呈现的点对点虚拟网卡可被识别和选择，但仅支持输入房主 IP 或查房码定向查询，不能自动发现。房主创建局域网房间前需确保 `bfv.exe` 的 UDP 25200 入站规则没被防火墙拦截。游戏仍需登录 EA/Steam。

## 功能支持与规划

- [x] TONGA 公共服务器目录加载、搜索与连接
- [x] 局域网房间创建与直连联机 
- [x] 支持虚拟局域网联机
- [x] 支持 Frosty `.fbmod` 管理、在 MOD 管理页按启用顺序安装并启用 MOD 数据，并整合现有启动链
- [x] 房间设置修改失效修复
- [x] 武器列表加载失效修复
- [x] 载具列表加载失效修复
- [x] 局内换边失效修复
- [x] 踢除人机闪退修复
- [x] 房间设置同步战地五官方配置，移除战地一残留设置项
- [x] 20 项人机行为调节与分队应用
- [x] 启动器自动更新
- [x] 虚拟局域网联机
- [x] 校园网内网联机
- [x] 人机武器服从禁用
- [x] 修复禁用准备阶段状态同步
- [x] 在线人数匿名统计
- [x] 新增“每周体验”地图
- [x] 人机硫磺岛卡快乐洞修复
- [x] 人机撤离阶段弃车修复
- [ ] 关闭房间功能对接
- [ ] 地图轮转与游戏内轮转对接
- [ ] 游戏内房间详情页面对接
- [ ] 局内状态控制
- [ ] 指定人机下载具
- [ ] 禁用指定单个武器/载具
- [ ] 天气控制
- [ ] 人机载具让位
- [x] Mod 支持
- [x] 局域网 MOD 一致性校验（内容与顺序均需一致）

## 文件布局与数据位置

### 发布包结构与数据目录

```text
lite（框架依赖）/
├── TongaPilotLauncher.exe   # 原生引导器（检查 .NET 后启动托管主体）
└── runtime\
    ├── Tonga.dll            # 随附 TONGA 运行时（Tonga-Admin-V9 + LAN 补丁 + 专长重置修复）
    └── app\                 # 托管 WinUI 3 主体、Windows App SDK 本地载荷、XAML 资源与 Frosty 组件

full（自包含）/
├── TongaPilotLauncher.exe   # 自包含单文件主程序
├── Tonga.dll                # 随附 TONGA 运行时
└── Frosty\                   # MOD 安装组件与 Frosty 运行时

```

- 使用随附的 `Tonga.dll` 时，士兵配装和载具外观分别保存在 `%LOCALAPPDATA%\TongaPilot`。房间中已有的载具外观选择优先。
- 首次读取士兵配装时，如果本地没有士兵存档，游戏会从 `%APPDATA%\TONGA\Profiles` 自动导入有效的 `LoadoutV6-A.bin` 和 `LoadoutV6-B.bin`，原文件保留。此后的更改只保存在新目录。旧版仍使用旧目录中的配装。
- 启动器首次启动时会从旧程序目录和前代 `%LOCALAPPDATA%\TongaLan` 导入缺失的启动器数据，保留旧文件，并将旧版设置中的地图、模式、代理选项迁移到房间默认值。其他 TONGA 运行时数据不会自动复制。`Tonga.cfg` 主机默认值和 `ServerSettings.txt` 需在界面中显式导入，不导入加入密码或 RCON 密码。
- MOD 文件以原始 `.fbmod` 文件名平铺保存在 `%LOCALAPPDATA%\TongaPilot\mods`（可直接把文件拖入该目录后使用左侧「刷新」）；本地插件、已加入插件管理状态以及已保存的启用状态和顺序保存在 `%LOCALAPPDATA%\TongaPilot\profiles\mods.json`（待安装队列、未保存的启用/排序草稿只保留在当前启动器会话内存中），活动安装记录在 `%LOCALAPPDATA%\TongaPilot\profiles\active-mod-build.json`，游戏目录加载器布局记录在 `%LOCALAPPDATA%\TongaPilot\profiles\game-loader.json`（隔离的原始 `bcrypt.dll` 备份位于 `%LOCALAPPDATA%\TongaPilot\game-loader-backup`），从 MOD 读取的图标缓存在 `%LOCALAPPDATA%\TongaPilot\mod-icons`，安装任务与缓存清单位于 `%LOCALAPPDATA%\TongaPilot\mod-builds`，持久资源索引缓存在 `%LOCALAPPDATA%\TongaPilot\cache\frosty`；模组库目录快照与本地分类字段位于 `%LOCALAPPDATA%\TongaPilot\catalog`，下载暂存在 `%LOCALAPPDATA%\TongaPilot\cache\catalog`；生成的游戏数据位于 `<BFV>\ModData\TongaPilot-<安装标识>`。MOD 安装只在管理页由用户触发且不会启动 BFV，启动时只加载已安装结果，最终仍由启动器已有的 EAAC、Steam/EA、运行时注入与连接流程处理。
- **`Tonga.dll` 加载优先级**：`用户手动指定路径` > 随启动器分发的 `Tonga.dll` > `%APPDATA%\TONGA\Tonga.dll`。lite 的随附副本位于 `runtime\Tonga.dll`，full 位于主程序同目录。当前随附副本基于 Tonga-Admin-V9 并加入 [TongaLanPatch](tools/TongaLanPatch/README.md) 局域网补丁与专长重置修复，来源、大小与 SHA-256 校验值见 [runtime/README.md](runtime/README.md)。普通启动不会修改运行时文件；启动器自动更新只在 BFV 未运行且完整包校验通过后替换安装目录中的发布载荷，不会替换手动选择、`%APPDATA%\TONGA` 或游戏目录中的副本。
- **自动更新与文件清理**：lite 更新会在新包完整校验后准备候选安装目录，再整体切换并替换引导器与 `runtime\`。Bot 插件源码由用户在启动器中下载到 `%LOCALAPPDATA%\TongaPilot\bot-plugin`，不会随启动器发布包或自动更新被覆盖。用户设置、日志、更新缓存和 Bot 数据不随安装目录替换。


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
├── tools/TongaPilot.FrostyBuilder/ # MOD 安装组件与 Frosty 自动启动/游戏目录写入防护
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

脚本会按需构建并输出 `dotnet` 的完整参数，任一命令失败时以非零退出码结束。可用 `-Configuration Debug` 或 `-Configuration Release` 选择单个配置（`build.ps1`、`test.ps1`、`ui-smoke-test.ps1`），`test.ps1` 可加 `-NoBuild`，`publish.ps1` 可用 `-Mode FrameworkDependent` 或 `-Mode SelfContained` 只发布一个版本。`verify.ps1` 还支持 `-SkipTests`、`-SkipUiSmoke`、`-SkipPublish`。`ui-smoke-test.ps1` 默认只跑轻量 `core` 冒烟；需要全部细节回归时加 `-Profile Full`，只跑某组时加 `-Detail popup,styles,settings-layout,release-notes,main-menu,lan-mode`（按需选择）。`verify.ps1` 会自动在所选构建配置中的一个运行 `full`，其余构建配置和两个发布目录只跑 `core`。

两个发布目录都会生成 `TongaPilotLauncher.exe`（`dist\` 不入库），Release 页面上的 ZIP 则分别命名为 `Tonga-Pilot-x.y.z-win-x64-lite.zip` 和 `Tonga-Pilot-x.y.z-win-x64-full.zip`。lite 版本需要本机安装 .NET Runtime 8 或更高版本。full 版本可直接运行。完整的自动化覆盖范围见 [CI 与合并验证](docs/CI与合并验证.md) 和 [编译与构建](docs/编译与构建.md)。


## 文档索引与参考

- **项目设计与开发文档**：
  - [整体设计与实现](docs/整体设计与实现.md) — 项目定位、分层架构、启动与协议流程
  - [UI 设计与实现](docs/UI设计与实现.md) — HUD 主题、窗口结构、交互规则与本地化
  - [架构与协同开发](docs/架构与协同开发.md) — 页面模块、在线/局域网解耦与版本协同
  - [CI 与合并验证](docs/CI与合并验证.md) — 自动化检查、分支保护与发布构建
  - [TONGA 运行时接口与行为约束](docs/TONGA运行时接口与行为约束.md) — 注入时序、控制协议与目录接口
  - [局域网运行时模式](docs/局域网运行时模式.md) — 局域网补丁、会话文件与使用边界
  - [人机插件适配](docs/人机插件适配.md) — 人机插件安装更新、Bot 行为控制、服务器规则适配、Pro 玩法与火线风暴阶段性适配
  - [TongaLanPatch 构建说明](tools/TongaLanPatch/README.md) — V9 基线、补丁构建与哈希
  - [版本更新说明](docs/releases/版本更新说明.md) — 已发布 release 版本的更新内容汇总
  - [文档总览](docs/README.md) · [历史开发与验证记录](docs/development/README.md) · [协作者规范 (AGENTS.md)](AGENTS.md)


## 致谢
  - [MarneBF/Tonga-Bots](https://github.com/MarneBF/Tonga-Bots) — 人机插件原版仓库，上游行为逻辑来源
  - [mkswel/Tonga-Bots](https://github.com/mkswel/Tonga-Bots) — 在原版基础上针对本启动器完成适配的版本
  - [MARNE / TONGA Launcher API Wiki](https://marne.io/wiki/launcher-api) — Tonga 运行时及服务器接口说明
  - [BFV-Tonga-Toolkit](https://github.com/mkswel/BFV-Tonga-Toolkit) — Tonga-Admin-V9 运行时基线与 Longa 背景参考
  - [丶Open丶](https://space.bilibili.com/415556963) — 战地5 多人联机整合包 V4 虚拟局域网联机参考
  - [坤儿是萌新](https://space.bilibili.com/435139199) — BFV 人机整合包 Pro 版作者，人机行为逻辑优化参考，硫磺岛路线来源


## 开源许可

本仓库的启动器源码采用 **[GNU GPL v3.0](LICENSE)** 开源许可。  
《战地 5》、`Tonga.dll`、TONGA 官方服务及相关第三方组件各自归属其原有权利人与许可协议，本项目源码许可不自动覆盖上述第三方组件。

启动器仅用于非商业社区使用，《战地 5》相关权利归 Electronic Arts Inc. / DICE 所有。


## Star 历史

<a href="https://www.star-history.com/?type=date&repos=OldCat-CN%2FTonga-Pilot">
 <picture>
   <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/chart?repos=OldCat-CN/Tonga-Pilot&type=date&theme=dark&legend=top-left" />
   <source media="(prefers-color-scheme: light)" srcset="https://api.star-history.com/chart?repos=OldCat-CN/Tonga-Pilot&type=date&legend=top-left" />
   <img alt="Star History Chart" src="https://api.star-history.com/chart?repos=OldCat-CN/Tonga-Pilot&type=date&legend=top-left" />
 </picture>
</a>
