# Bot 行为控制

> 当前对应版本：`1.5.1`。本功能由本地安装的 `Tonga-Bots` 插件、启动页插件管理、20 项行为参数调节和房间内 Bot 数量管理组成。

## 快速概览

- **适用对象**：仅限拥有游戏/服务器目录写权限的**本机房主**。局内调节与增减 Bot 需要已认证的本地控制连接和在线/局域网房主会话；普通玩家加入他人房间时无法修改房主的 Bot 设置。
- **功能入口**：
  - **插件安装 / 更新 / 卸载**：启动页顶部入口与 `BOT PLUGIN` 状态卡；更新源可在「设置与诊断」中配置。
  - **Bot 行为调节**：主菜单「更多工具」、在线房间控制页与局域网房间控制页均共用同一个「Bot 行为」页面。
  - **房间增减 Bot**：在线/局域网房间玩家面板中的「新增 Bot」「移除 Bot」。
- **插件来源**：默认来自 [mkswel/Tonga-Bots](https://github.com/mkswel/Tonga-Bots) 的 `main` 分支（基于 [MarneBF/Tonga-Bots](https://github.com/MarneBF/Tonga-Bots) 适配）。Release 构建固定使用 `main` 分支；Debug 构建可在「设置与诊断」中从远端分支下拉列表选择分支（默认 `main`）。启动器发布包不内置 Bot 源码，均按需从仓库下载安装。

---

## 服务器装备规则与生效时机

支持服务器装备规则的插件在部署时，通过 TONGA 的 `SyncedBFSettings` 组逐项读取游戏已生效的设置，例如 `Settings:Get('SyncedBFSettings', 'EnableShotguns')` 和 `Settings:Get('SyncedBFSettings', 'Kit1Enabled')`，并按 `GameConfigurations/CustomGamesWeaponSettings` 的武器实例 GUID 依赖分类筛选装备。把完整点号键作为组名会触发未知组警告。运行时未提供的字段采用游戏默认允许值，布尔开关接受布尔值及 `0` / `1`。随机武器、固定配备、近战武器以及载具乘员随身装备共用合法装备构造流程。没有合法候选时，显式写入游戏空装备资产，防止出生时的默认武器保留在槽位中。空装备不会授予武器，因此不会因其 GUID 被归入已禁用类别而阻止人机部署。设置接口、依赖资源或安全空装备缺失时仍会暂停部署。插件日志会指出失败的字段或资源操作及异常原因。

运行时隐藏全部或部分武器 GUID 集合时，插件只对主武器槽补充原版 11 类、71 个武器实例的分类。运行时提供的武器归类优先，反向依赖、附加条件和冲突限制继续生效。插件按本局开关逐件筛选，部分禁用时仍会排除无法识别的主武器。纯近战局后即使副武器仍禁用，只要该兵种有新开放的主武器，下一局部署就会重新配枪。没有可用枪械的兵种仍可只携带近战武器。

服务器设置页的「保存规则」只写入启动器配置，随后在房间控制页点击「开始下一回合」才随开图请求提交规则。插件只在部署时读取游戏已生效的值，不读取启动器草稿，也不在保存时重配存活人机。换图和回合重置清理规则缓存，载具部署等待资源加载完成后再次核对规则。20 项 Bot 行为参数继续保留原有的局内即时应用流程。

普通模式下，插件在每次部署时根据实际配装识别纯近战人机。只有近战槽有可用武器、主副武器槽均为空时，才会启用近战追击。换弹、耗尽弹药和临时读不到弹药都不会触发切换。人机沿现有路径接近水平距离 20 米内可见、可达的敌军步兵，在水平距离 2.2 米内、高差不超过 1.4 米且朝向合适时出刀。敌人太远、不可达或离开视野时继续执行原命令。近战动画结束后，冷却期间可以继续移动。目标交互、救援优先级和火线风暴专用逻辑保持不变。

基础装备限制和空装备部署修复已合并到独立插件仓库 `mkswel/Tonga-Bots` 的 `main` 分支。设置读取适配、普通模式纯近战与按类别恢复主武器的修复位于 [`dev/fix-settings-get-group-field`](https://github.com/mkswel/Tonga-Bots/tree/dev/fix-settings-get-group-field)。Release 构建固定更新所配置仓库的 `main` 分支，Debug 构建可选择对应远端分支。发布目录不携带 Bot 源码。

---

## 面向玩家：使用指南

### 1. 安装、更新与卸载人机插件

1. **检查状态**：打开启动器后，启动页的 `BOT PLUGIN` 状态卡会自动检查一次远端版本（也可手动点「检查更新」），显示本地已安装提交与远端最新提交。
2. **一键安装 / 更新**：
   - 操作前请**完全退出 Battlefield V**。
   - 点击「一键安装」/「一键更新」（或启动页顶部入口），启动器会自动下载校验并安装到游戏目录的 `plugins/Tonga-Bots`，首次安装会自动补建缺失的目录与 `modlist.txt` 登记。
   - 若启动器未自动定位到游戏目录，会弹窗让你手动选择实例目录。
   - 更新时会自动把旧插件与 `modlist.txt` 备份到游戏目录的 `.Tonga-Bots-backups`，并保留原有的 `Shared/Config.lua`、插件 `data` 目录及 `modlist.txt` 中的其他模组条目。
   - **安装或更新完成后，下次启动游戏即可加载新插件**；之后的局内行为调节和增减 Bot 均无需重启游戏。
3. **卸载插件**：完全退出 Battlefield V 后，在状态卡点击「卸载」并确认即可。启动器会先备份到 `.Tonga-Bots-backups`，再移除活动插件目录并清理 `modlist.txt` 中的 `Tonga-Bots` 登记（不影响其他模组）。
4. **自定义仓库与 CNB 镜像**：
   - 可在「设置与诊断」中修改「人机仓库」（支持 GitHub 或 CNB 的 HTTPS 仓库根地址，GitHub 可简写为 `owner/repo`）。Release 构建固定使用 `main` 分支；Debug 构建另提供「人机分支」下拉选择框（默认 `main`），进入设置页或点击「刷新分支」时从远端同步分支列表，GitHub 不可访问时按现有规则使用配置的 CNB 镜像仓库同步；保存后按新分支重新解析提交并检查更新，启动页插件卡显示当前分支标识。
   - 主仓库为 GitHub 时可配置可选的「CNB 镜像仓库」（官方默认 `https://cnb.cool/OldCat-CN/Tonga-Bots`，留空则禁用回退）。仅在 GitHub 无法访问或下载失败时才会自动回退到镜像，并在状态中标注 `（CNB 镜像）`；镜像回退按同名分支解析并下载同一固定提交。
   - 从旧版本升级时，旧默认仓库 `MarneBF/Tonga-Bots` 会自动一次性迁移为当前官方仓库；用户自定义仓库保持不变。

> [!NOTE]
> 启动器自身的自动更新只替换启动器程序与随附 `Tonga.dll`，不会覆盖你已安装的人机插件。

---

### 2. 调节 Bot 行为

「Bot 行为」页面按 4 个分类展示 20 项参数，左侧显示**当前值**，右侧用于编辑**调整草稿**：

- **草稿与生效**：拖动滑块或输入秒数只修改草稿，点击底部**保存并应用**后才会写入。
  - **未开房时**：先保存到启动器配置，下次创建在线或局域网房间时自动应用。
  - **主持房间时**：发送到运行中的游戏插件，等待插件确认后才更新左侧“当前值”。新参数从 Bot 的下一次对应决策开始生效（正在进行的救援、占点、驾驶等动作可能先完成）。
- **分队调节**：顶部可切换调整范围——**双方**、**队伍 1** 或**队伍 2**。
  - 在「双方」下保存，会写入全局设置并清除对应项的单队覆盖；若两队当前值不一致，左侧会显示 `—`（双方不一致），保存后会将两队统一到目标值。
  - 在单队下保存，只写入该队的独立覆盖，不影响另一队。
- **读取、放弃与重置**：
  - **读取局内当前值**（仅房主可见）：从运行中的插件拉取当前对局的真实快照。
  - **放弃更改**：将当前范围的草稿退回最近一次已确认的当前值。
  - **恢复默认**：将当前范围草稿填为默认值，需再点击「保存并应用」才会生效。
- **会话生命周期（重要）**：
  - 在**同一次启动器运行期间**，已应用的行为参数可跨对局和插件重载持续生效。
  - **每次重启启动器后**，当前实例的全部 20 项行为参数会自动恢复为默认（全局与两队覆盖一起重置），但不会改动 `Shared/Config.lua` 中的其他设置，也不影响手动增减 Bot 的本局目标。

---

### 3. 20 项行为参数速查

前 16 项为 `0–100` 的倾向滑块（默认 `50` 表示上游原始行为，调高增强对应倾向、调低减弱）；后 4 项保留各自单位。所有参数均在插件原有 AI 决策基础上调节，不改变寻路底层与武器自身散布。

#### 战略与协同（6 项）

| 界面名称 | 参数键 / 命令短名 | 调高后的主要效果 |
| --- | --- | --- |
| 进攻积极性 | `AttackPressure` / `attack` | 减少留守名额，更积极推进攻旗与突袭目标 |
| 交火欲望 | `BattleAttraction` / `battle` | 更倾向争夺交战旗点、响应枪声与追踪目标 |
| 绕侧能力 | `FlankingAbility` / `flank` | 更常尝试侧翼绕后路线 |
| 防守意愿 | `DefenseCommitment` / `defense` | 分配更多守军名额，更坚持回援、拆弹与守点 |
| 目标专注度 | `ObjectiveDiscipline` / `focus` | 更专注当前任务，减少因枪声或追敌而偏离目标 |
| 小队凝聚力 | `SquadCohesion` / `squad` | 更贴近真人队长行动，优先救援与补给同小队队友 |

#### 战斗与生存（5 项）

| 界面名称 | 参数键 / 命令短名 | 调高后的主要效果 |
| --- | --- | --- |
| 交火距离 | `EngagementDistance` / `range` | 扩大选敌与交火范围 |
| 战场警觉性 | `Awareness` / `awareness` | 扩大视野与听觉感知范围，更快发现附近威胁 |
| 反应速度 | `ReactionSpeed` / `reaction` | 发现敌人后更快开火与瞄准稳定 |
| 射击精度 | `Marksmanship` / `aim` | 减小瞄准误差与连发偏移（保留武器原有散布） |
| 掩体意识 | `CoverDiscipline` / `cover` | 更主动利用掩体、姿态切换与烟雾减少暴露 |

#### 支援与载具（5 项）

| 界面名称 | 参数键 / 命令短名 | 调高后的主要效果 |
| --- | --- | --- |
| 救援意愿 | `ReviveWillingness` / `revive` | 扩大救援半径，更积极救起倒地队友 |
| 补给意愿 | `ResupplyWillingness` / `supply` | 更主动投掷弹药包/医疗包与放置补给箱 |
| 工程与修理意愿 | `EngineeringWillingness` / `engineer` | 更愿意修理友军载具与建造工事 |
| 反载具意愿 | `AntiVehicleWillingness` / `antitank` | 更倾向选择反载具兵种并主动追击敌方载具 |
| 载具使用意愿 | `VehicleUtilization` / `vehicle` | 更愿意寻找、驾驶和搭乘可用载具 |

#### 出生与命令（4 项）

| 界面名称 | 参数键 / 命令短名 | 默认值 | 说明 |
| --- | --- | --- | --- |
| 重生等待时间 | `RespawnDelay` / `respawn` | `1` 秒 | 阵亡后最早尝试重生的等待秒数（滑块 `0–30` 秒，输入框支持更大非负值）；仍受部署队列与游戏许可限制 |
| 放弃救援等待时间 | `GiveUpSeconds` / `giveup` | `15` 秒 | 倒地后的基础等待秒数（滑块 `0–120` 秒，支持精确输入）；有救援者赶来时可延长，空降守方固定 25 秒、最终决战不主动放弃 |
| 小队部署概率 | `SquadSpawnChance` / `spawn` | `0.5`（50%） | 尝试在队友身边部署的基础概率；前线压力较高时插件仍会自动提高实际尝试概率 |
| 默认行动命令 | `DefaultOrder` / `order` | `objective` | 空闲时的默认去向：`objective`（争夺目标）/ `roam`（自由游走）/ `stop`（停止移动）；战斗、救援、载具等紧急任务仍按原优先级执行 |

---

### 4. 游戏内聊天命令（可选）

除启动器界面外，也可在游戏聊天框逐行输入命令直接调整。写入与重置权限受插件 `Shared/Config.lua` 中的 `Admins` 名单控制（默认空名单允许所有人使用，**公开房间开放前请先配置管理员**）：

```text
!bots behavior help
!bots behavior settings team1
!bots behavior set team1 battle 80
!bots behavior set team1 attack 65
!bots behavior get all battle
!bots behavior reset team1 battle
!bots behavior reset team1 all
```

- `global` 只修改全局值并保留分队覆盖；`all` 会修改全局并清除对应项的两队覆盖。
- `reset team1 <参数>` 取消该队单项覆盖，使其重新继承全局值；`reset team1 all` 取消整队覆盖。
- 通过聊天命令修改的这 20 项参数同样遵循“重启启动器后恢复默认”的规则。

---

### 5. 房间内增减 Bot

在房间玩家面板点击「新增 Bot」或「移除 Bot」即可快速调整人数：

- 单次可增减 `1–32` 个，支持**均衡分配**或指定**队伍 1 / 队伍 2**，且不会移除真人玩家。
- 首次成功手动增减后，插件会按当前真人、有效 Bot 及排队名额重设本局两队人数目标：移除后不会自动补回，新增后不会自动削减，不对称阵营人数也会在本局内保持；换图后重新读取原有自动人数配置。
- 实际创建数量仍受插件 `Config.MaxBots` 及游戏人数上限约束。

---

### 6. 常见问题

| 现象 | 原因与处理 |
| --- | --- |
| 下载成功但安装失败 | 游戏或其它程序占用了插件目录，或缺少目录写权限。完全退出 BFV 后重试。 |
| 下载超时或校验失败 | 检查网络或在「设置与诊断」中确认 CNB 镜像可用；未通过校验的归档不会覆盖现有插件。 |
| 能新增 Bot，但按数量移除提示插件过旧 | 当前开房目录的插件版本不支持按数量移除。退出游戏后在启动页更新插件即可。 |
| 点击「保存并应用」超时或提示结果未确认 | 确认处于房主对局、游戏未暂停且插件已正常加载。草稿会保留，确认状态后再次点击「保存并应用」。 |

---

## 面向开发者：架构与实现边界

### 1. 代码模块划分

| 层级 | 关键文件 | 职责 |
| --- | --- | --- |
| **Core** | [BotBehaviorCatalog.cs](../src/TongaPilot.Core/BotBehaviorCatalog.cs) | 20 项参数定义、默认值、合法性校验、数值等价判断（`ValuesEquivalent`）及界面文案映射 |
| **Core** | [BotBehaviorProfile.cs](../src/TongaPilot.Core/BotBehaviorProfile.cs)、[BotBehaviorEditor.cs](../src/TongaPilot.Core/BotBehaviorEditor.cs) | 启动器侧配置持久化与三范围（`all`/`team1`/`team2`）独立草稿、快照对账 |
| **Core** | [BotBehaviorBridge.cs](../src/TongaPilot.Core/BotBehaviorBridge.cs) | 本机文件桥接协议（读取/应用 60 项快照、增删 Bot、原子写入与文件锁串行化） |
| **Core** | [BotBehaviorLaunchSession.cs](../src/TongaPilot.Core/BotBehaviorLaunchSession.cs) | 每次启动器进程的会话重置标记管理 |
| **Core** | [BotPluginRepository.cs](../src/TongaPilot.Core/BotPluginRepository.cs)、[BotPluginUpdater.cs](../src/TongaPilot.Core/BotPluginUpdater.cs)、[BotPluginInstaller.cs](../src/TongaPilot.Core/BotPluginInstaller.cs) | GitHub/CNB 仓库解析与镜像回退、固定提交归档校验下载、备份/安装/卸载与清单写入 |
| **Application** | [BotPluginService.cs](../src/TongaPilot.Application/Services/BotPluginService.cs) | 插件本地检测、自动/手动检查更新、安装/卸载生命周期与状态汇总 |
| **App (UI)** | [BotBehaviorPage.xaml](../src/TongaPilot.App/Views/BotBehaviorPage.xaml)、[BotBehaviorViewModel.cs](../src/TongaPilot.App/ViewModels/BotBehaviorViewModel.cs) | 在线/局域网/主菜单共用的 WinUI 3 双栏行为控制页 |
| **App (UI)** | [PlayerRosterPanel.xaml](../src/TongaPilot.App/Controls/PlayerRosterPanel.xaml)、[PlayerRosterViewModel.cs](../src/TongaPilot.App/ViewModels/PlayerRosterViewModel.cs) | 在线/局域网共用的玩家列表与 Bot 增减入口 |

相关配置保存在 `settings.json` 的 `botPluginRepositoryUrl`、`botPluginBranch`、`botPluginMirrorUrl` 与 `botPluginRepositoryMigrated`；插件安装身份清单保存在插件目录的 `TongaPilot-install.json`（记录上游提交、源码快照、来源、可选 `upstreamBranch` 与启动器版本）。分支名需符合 Git 分支命名规则，旧设置缺少 `botPluginBranch` 时默认 `main`，无效分支名归一化为 `main`。Release 构建不显示分支设置并在核心层强制使用 `main`。

### 2. 本机文件桥接与会话重置机制

- **通信通道**：启动器与插件仅通过当前插件 `data/` 目录中的 `tpv-request.txt` 和 `tpv-response.txt` 交换数据（由 `tpv-client.lock` 串行化多进程访问），仅依赖 TONGA 既有的 `File.Read` / `File.Write` / `File.Delete` API。
- **两阶段确认**：
  1. 启动器写入带随机请求编号的探测请求，获取一次性凭据后再提交整批修改或增删命令；插件逐项校验后一次性刷新并写入 `data/settings.txt`。
  2. 插件每 `0.25` 个游戏仿真秒轮询一次，探测凭据有效期 `5` 个仿真秒；启动器每阶段最多等待 `6` 秒（现实时间）。
  3. 仅收到编号匹配且完整的成功回复（行为操作含全局与两队共 60 项有效值）才确认同步；对局暂停期间仿真时间停止，超时后不乐观更新状态，并保留草稿供重试。
- **重启自动复位**：每个启动器进程生成唯一会话号并写入 `data/tpv-launch-session.txt`。插件启动或运行中检测到新会话号时，清除两队行为覆盖并恢复 20 项上游默认值，完成后记录到 `tpv-active-session.txt`，保证同一启动器会话内重载插件不会重复重置。

### 3. 安全与能力边界

- **最小侵入原则**：不新增网络监听端口、不通过 `consolecmd` 转发 `!bots` 聊天命令、不绕过插件聊天管理员权限、不修改 `Tonga.dll`、EAAC、注入逻辑或原有 RCON 命令。
- **操作门禁**：局内桥接要求同时具备“已认证本地控制连接 + 在线/局域网房主会话”；插件安装与卸载要求 BFV 完全退出且无房主会话；桥接与安装器均拒绝符号链接/重解析点路径，归档下载前先校验路径与插件结构，安装完毕或失败后立即清理临时目录。
- **上游职责边界**：行为参数对应上游插件的 `Server/Behavior.lua` 与 `Server/LauncherBridge.lua`；启动器只负责下发参数和数量指令，不维护本地 Lua 适配分叉，重新分发插件源码前需遵守上游仓库许可。

### 4. 验证方式

- **.NET 离线测试**（`tests/TongaPilot.Tests`）：覆盖参数目录与等价判断、三范围草稿对账、桥接两阶段确认/超时/陈旧回复、会话重置、插件安装/卸载/备份与 `modlist.txt` 维护、GitHub/CNB 仓库解析与镜像回退、分支策略（Debug 可选、Release 强制 `main`）、跨分支更新检查隔离与安装身份分支记录等。
- **UI 冒烟测试**（`scripts/ui-smoke-test.ps1`）：校验 `BotBehaviorPage` 与启动页插件状态卡的 XAML 构建与核心交互。
- **Lua 离线检查**（`tests/TongaBots`、`scripts/check-bots.py`）：针对本地提供的 `Tonga-Bots` 插件源码运行 Luau 编译、参数映射、桥接、会话重置与人数控制模拟测试（不启动 BFV）。
