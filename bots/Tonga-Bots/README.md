# Tonga-Bots-pro

这是用于《战地 V》TONGA 服务器的 Bot 插件修改版，主要改进旗点切换、洞穴和建筑内的脱困，以及小队路线复用。

本项目基于 [MarneBF/Tonga-Bots](https://github.com/MarneBF/Tonga-Bots) 的 `main` 分支，
基准提交为 [`f5f27f6421ba2a6d610e51403421359d59c663a8`](https://github.com/MarneBF/Tonga-Bots/commit/f5f27f6421ba2a6d610e51403421359d59c663a8)
（2026-12-18 UTC，#64）。[插件清单](plugin.json) 沿用上游名称 `Tonga-Bots` 和版本号 `0.1.0`。

## 相对上游的改动

| 场景 | 修改后的行为 |
| --- | --- |
| 队伍改派旗点 | 按队伍记录旗点和角色分配的版本。Bot 已在尚未完全控制的旧旗点范围内时，可保留最多 4 秒完成占领。换点时清理旧落脚点、支援点、侧翼路线和巡逻状态，取消旧的常规寻路请求。 |
| 旗点暂时不可达 | 选点时跳过该 Bot 最近未能找到落脚点的旗点。导航报告当前旗点路线受阻后，常规选点会暂避该旗点最多 12 秒，尝试其他候选目标。 |
| 路径只走到半途 | 记录路径状态和请求目标。若部分路径的终点距原目标超过 4.5 米，或剩余的陆地路段无法安全直达，Bot 会重新寻路或尝试脱困，避免朝洞壁继续前进。 |
| 无可用路线 | 普通陆地上的无路径直行限制在 8 米内，并检查导航网格、高差、深水、战斗区域边界及胸部和膝部高度的障碍物。常规寻路请求等待 2.5 秒仍无结果时会取消并重试。 |
| 洞穴和死路脱困 | 从走过的位置和 8 个方向上距当前位置 8、12、16、20 米的采样点中筛选候选位置。最多依次验证 6 个候选点，单次验证等待上限为 0.65 秒。只有从候选点到目标返回完整路径时，才将其用作临时脱困目标。 |
| 小队重复走入堵点 | 卡住后重新寻路可触发墙体检查。对已发现的坏路线，清除同队同小队中目标相近的缓存路径，并限频记录拥堵位置。 |

旗点调度和状态管理见 [Director.lua](Server/Objectives/Director.lua)、[Conquest.lua](Server/Objectives/Conquest.lua)
和 [Objectives/init.lua](Server/Objectives/init.lua)。寻路、脱困与缓存处理见 [Navigator.lua](Server/Movement/Navigator.lua)
和 [LocalNav.lua](Server/Movement/LocalNav.lua)。

## 运行时调整 Bot 行为

在游戏聊天框中输入 `!bots behavior help`。支持按阵营调整，也可以统一调整双方。下面每行是一条独立指令。

```text
!bots behavior set team1 battle 85
!bots behavior set team1 flank 80
!bots behavior set team2 range 70
!bots behavior set all supply 75
!bots behavior set team2 engineer 80
!bots behavior set team2 antitank 90
!bots behavior get all battle
```

这组设置让一队倾向于向交火密集的区域集中，并尝试从侧后方接近。二队会尝试更远距离接敌，更积极地修理友军载具和追击敌方装甲。双方都会更主动地补给。

**权限和保存**　所有玩家都能查看。写入和重置沿用 [Shared/Config.lua](Shared/Config.lua) 中的 `Admins`。**默认空名单允许任何玩家修改**，公开服建议填写管理员的游戏名。指令会将改动保存到插件的 `data/settings.txt`。换图或重启后仍有效。队伍设置跟随当前队伍编号，攻守互换时也按编号生效。

### 查询、修改和恢复

| 指令 | 作用 |
| --- | --- |
| `!bots behavior settings` | 查看全局 20 项行为设置。末尾加 `team1`、`team2` 或 `all` 可查看对应范围，`*` 标出队伍单独设置的值。 |
| `!bots behavior get all range` | 同时查看全局和两队的实际交火距离设置。 |
| `!bots behavior set global range 65` | 设置全局值，保留两队已有的单独设置。 |
| `!bots behavior set 1 range 80` | 只覆盖一队。队伍可写 `team1`、`team2` 或 `1`、`2`。 |
| `!bots behavior set all range 65` | 覆盖全局值并清除两队该项的单独设置。 |
| `!bots behavior reset team1 range` | 取消一队的该项设置，恢复继承全局值。省略参数名则取消一队全部行为覆盖。 |
| `!bots behavior reset global range` | 让全局设置恢复为配置文件里的值，保留两队单独设置。 |
| `!bots behavior reset all range` | 双方及全局的该项都恢复为配置文件里的值。 |
| `!bots behavior reset all` | 恢复全部 20 项行为设置。其他配置（如 Bot 数量）保持不变。 |

命令和参数名不区分大小写，短名与完整名称均可用于 `behavior`。原有 `!bots set EngagementDistance 65` 和 `!bots reset EngagementDistance` 仍操作全局值。`!bots reset all` 则重置所有可修改的服务器设置，包括队伍覆盖。

### 16 项行为调节

取值为 **0 到 100 的整数，默认 50**。调高和调低分别增强和减弱相应倾向。实际行动受模式、兵种、装备、视线、可达路线及当前任务限制，0 和 100 也不保证完全禁止或必定执行某个动作。

| 短名 | 完整名称 | 调高后的效果 |
| --- | --- | --- |
| `attack` | `AttackPressure` | 减少留守名额，交火中更愿意继续接近旗点或突袭目标。 |
| `battle` | `BattleAttraction` | 向本队近期发现较多敌人或正在争夺的旗点增派人手，可顺路接近交火区，更愿意跟进枪声和失去视野的目标。 |
| `range` | `EngagementDistance` | 拉远步兵接敌与开火距离。普通目标的搜索上限在 0、50、100 时分别为 45、100、155 米，开火还受武器有效距离和弹药影响。 |
| `flank` | `FlankingAbility` | 优先选择敌情较少的旗点，提高侧路概率和横向偏移，有可靠朝向信息时尝试绕到敌后。 |
| `defense` | `DefenseCommitment` | 增派守军，扩大回援、拆弹及部分模式下的防守响应范围。 |
| `focus` | `ObjectiveDiscipline` | 更长时间坚持原任务，减少被枪声、失去视野的目标和追击载具分散注意力。 |
| `squad` | `SquadCohesion` | 更倾向于和小队成员进攻同一旗点，更紧密地护送真人队长，更偏向小队部署和支援。 |
| `awareness` | `Awareness` | 扩大视野和听觉范围，缩短发现敌人的时间，延长对刚失去视野目标的记忆。 |
| `reaction` | `ReactionSpeed` | 缩短发现敌人后的开火准备、瞄准稳定和部分车载武器的反应时间。 |
| `aim` | `Marksmanship` | 减少步兵瞄准偏差和连发时累积的误差。保留游戏本身的武器散布。 |
| `cover` | `CoverDiscipline` | 更主动找掩体、利用蹲姿与卧姿，受压制时更早考虑烟雾掩护。 |
| `revive` | `ReviveWillingness` | 扩大救援半径，交火时更愿意坚持救援。保留兵种和同小队限制。 |
| `supply` | `ResupplyWillingness` | 更早判断缺弹或需要治疗，扩大寻求和提供补给的范围，提高投包、放箱频率。 |
| `engineer` | `EngineeringWillingness` | 支援兵会考虑更远、损伤更轻的友军载具，提高修筑工事和建造任务的人数上限。 |
| `antitank` | `AntiVehicleWillingness` | 敌方有乘员装甲时增加突击兵倾向，扩大追击范围，增加同时反击同一载具的人手。保留火箭弹近距安全限制。 |
| `vehicle` | `VehicleUtilization` | 更常尝试驾驶，扩大找车、搭乘和使用炮位的范围，提高总部坦克部署上限。 |

**交火与绕侧如何配合**　在有多个可攻旗点时，单独调高 `battle` 偏向交火密集的旗点，单独调高 `flank` 偏向薄弱旗点。两者同时较高时，队伍倾向于参与主战场，个体更多地尝试侧后接近。旗点敌情使用本队近 12 秒的目击记录及争夺状态，目击同一敌人多次只计一次。没有足够情报时沿用常规分配。只有一个进攻目标时，绕侧主要影响接近路线。正式小队命令、占领、救援和不可达区域等限制仍然有效。

### 4 项原有参数

| 短名 | 完整名称 | 取值和默认值 |
| --- | --- | --- |
| `respawn` | `RespawnDelay` | 非负秒数，默认 1。游戏部署许可和排队仍可能带来额外等待。 |
| `giveup` | `GiveUpSeconds` | 非负秒数，默认 15。等待救援时可延长，最终决战和空降模式守方保留专用规则。 |
| `spawn` | `SquadSpawnChance` | 0 到 1 的小队部署基础概率，默认 0.5。部署位置、前线压力、紧急部署和登岸规则仍适用。 |
| `order` | `DefaultOrder` | 默认 `objective` 执行模式目标，`roam` 自由游走，`stop` 停止常规目标移动。交火、自救、支援和脱离危险仍可触发移动。 |

设置从下一次相关决策开始生效。旗点分配约每秒更新一次，兵种和出生点在下一次部署时选择。已有载具行程和正在按住交互键的任务可以继续。设置定义见 [Behavior.lua](Server/Behavior.lua)，聊天入口见 [Commands.lua](Server/Commands.lua)。

## 安装与验证

1. 停止服务器。将仓库中的 `plugin.json`、`Server`、`Shared` 和 `Client` 放入服务器的 `plugins\Tonga-Bots\`，保留已有的 `data\`。使用独立实例时，以实例目录为准。
2. 在 `plugins\modlist.txt` 中单独写一行 **`Tonga-Bots`**。若写成仓库名 `Tonga-Bots-pro`，TONGA 会跳过插件，人机生成和 `!bots` 指令都会失效。
3. 重启服务器并进入地图。检查日志中是否出现 `[Tonga-Bots] loaded`，再输入 `!bots help` 确认命令已注册。默认配置会等待真人加载，部分环境需要先部署士兵。

**离线验证**　安装 Python 3 和 [Luau CLI](https://github.com/luau-lang/luau/releases) 后，在仓库根目录运行 `python tests/run_behavior.py`，也可将 Luau 可执行文件的路径作为首个参数。测试加载实际插件模块，用模拟的聊天、文件、地图和玩家接口验证权限、重启恢复、两队隔离、分兵、绕后及战斗支援决策。

**实服验证**　在有多个可攻旗点的征服地图中，用 `!bots behavior get all battle` 记录原值。固定另一队，先后调高一队的 `battle` 和 `flank`，对比接敌后的旗点人数与侧路选择。完成后按记录恢复。可用 `!bots perf` 查看服务器耗时，用 `!bots report <问题描述>` 保存现场报告。离线测试不覆盖真实地图寻路、游戏引擎动作和满服性能。

## Upstream overview

Bots for Battlefield V servers running TONGA. They join like real players and fill up the teams, so you can play a
full round with only a few friends, or alone.

## What the bots do

- Play the objectives: capture flags, arm and defend MCOMs, push through sectors.
- Fight with real weapons, throw grenades, and fire rockets at tanks.
- Revive teammates, give out ammo and health, and build fortifications.
- Drive tanks and transports, ride along as gunners, and fly planes.
- Land on the beaches of Wake Island and Iwo Jima by boat, or swim ashore.
- Join squads, real players' squads too. If you are in a squad, you are its leader and your bots follow you.
- Leave to make room when a real player joins, and come back when they leave.

## Install

1. Copy `plugin.json`, `Server`, `Shared` and `Client` into `plugins\Tonga-Bots\`. Keep your existing `data\` folder.
2. Open `plugins\modlist.txt` and add a line that says `Tonga-Bots`.
3. Set **Max Players** in the TONGA launcher (`max_players` in `%APPDATA%\TONGA\Tonga.cfg`) to at least the mode's
   size (64 for Conquest and Breakthrough, 32 for Rush), or set `AutoBotCount` in `Shared\Config.lua` to at most
   Max Players. Adding more bots than the server's limit crashes the server.
4. Start your TONGA server and join it. The bots arrive a few seconds after the map has loaded for you.

Only the server needs the plugin. Players who join don't need to install anything.

Running the server with `-Server.InstancePath`? Then the plugin goes in the `plugins` folder inside that instance
folder instead.

Always use the latest TONGA DLL. New bot features need it.

## Maps and modes

Every map works. Pick a mode the map really has. If you pick one it doesn't have, the map loads with no flags and
nobody spawns, and the game shows no error.

| Mode | Mode name | Maps |
|---|---|---|
| Conquest | `Conquest0` | All |
| Breakthrough | `Breakthrough0` | All |
| Rush | `Rush0` | Narvik, Devastation, Twisted Steel, Rotterdam, Operation Underground, Mercury, Wake Island |
| Frontlines | `FrontlinesMedium0` | Most maps. Not on Fjell 652 or Panzerstorm |
| Frontlines (64 players) | `Frontlines0` | Arras, Devastation, Marita |
| Final Stand | `FinalStandAlone0` | Fjell 652, Arras, Devastation, Aerodrome |
| Domination, Team Deathmatch, Squad Conquest, Outpost, Airborne | as named in the game | The maps that have them |

These don't work: Mercury with `FinalStand0`, and Provence with `Conquest1`.

## Something wrong? Report it

When a bot does something odd, type this in chat right away:

```
!bots report what happened
```

For example: `!bots report tank stuck on the rocks near B`

This saves a file in `plugins\Tonga-Bots\data\`. Send that file along with your message. It tells us the map, where
you were standing and what the bots around you were doing. Nobody else sees the command in chat.

`!bots perf` shows how much work the bots are giving the server.

## Chat commands

Type these in chat. Nobody else sees them.

| Command | What it does |
|---|---|
| `!bots report what happened` | Saves a problem report (see above) |
| `!bots perf` | How much work the bots are giving the server |
| `!bots behavior help` | Lists the 20 live bot behavior controls. Use `!bots behavior set team1 battle 85` to change team 1 only |
| `!bots settings` | Lists every setting and its value |
| `!bots set RespawnDelay 3` | Changes a setting. It stays changed after a restart |
| `!bots set amount 20` | Sets how many bots play, right away: missing bots join one by one, extra ones leave one at a time (dead ones first). It stays set for the next maps too. `!bots set amount auto` goes back to the mode's normal size |
| `!bots reset RespawnDelay` | Puts a setting back. `!bots reset all` puts them all back |
| `!bots add 5` | Adds 5 bots now. `!bots add 5 2` adds them to team 2 |
| `!bots kickall` | Removes every bot until the next map |
| `!bots help` | Lists the commands |

At first, everyone can use every command. On a public server, open `Shared\Config.lua` in a text editor and put
your name in `Admins`, e.g. `Admins = { "YourName" },`. Then only the players listed there can change settings or
add and remove bots. Everyone can still send reports.

## Settings

The settings you might want to change, with `!bots set` or in `Shared\Config.lua`:

| Setting | What it does |
|---|---|
| `AutoBotCount` | How many bots join. `auto` (the default) fills the server to the mode's normal size (Rush 32, Conquest 64). A number, like `32`, puts that many bots on every map. Keep it at or below **Max Players** in the TONGA launcher (going over crashes the server). `!bots set` applies it right away |
| `AutoBotsWaitForHuman` | `true`: bots wait for a real player. `false`: bots start on an empty server |
| `BotsMakeRoomForHumans` | `true`: a bot leaves when a real player joins its team |
| `RespawnDelay` | Seconds before a dead bot spawns again |
| `GiveUpSeconds` | Seconds a downed bot waits for a revive |
| `NamePrefix` | Text in front of new bots' names, e.g. `!bots set NamePrefix "[BOT] "` |

Settings changed in chat are saved in `plugins\Tonga-Bots\data\settings.txt`, and they win over `Config.lua`.
Delete that file, or use `!bots reset all`, to go back to `Config.lua`'s values.

## Known issues

- On Wake Island and Iwo Jima Breakthrough, about one boat crew a round gets killed for leaving the combat area near
  the beach.
- In Rush and Breakthrough, a few defenders die when their sector falls while they are still in it.
- Mercury Rush is hard for attackers: bots struggle with enemies above and below them.
- A few bot planes crash each round.
- Vehicles sometimes get stuck on rocks, and the crew gets out.

## Questions

**No bots join.** Check that `Tonga-Bots` is in `modlist.txt`, then wait a few seconds after the map has loaded. With an older TONGA, the bots come once you spawn.

**The map loads but nobody spawns.** The map doesn't have that mode. See [Maps and modes](#maps-and-modes).

**The server crashes while bots are joining.** **Max Players** in the TONGA launcher (`max_players` in
`%APPDATA%\TONGA\Tonga.cfg`) is lower than the bot count (for example, `32` on a Conquest server with
`AutoBotCount = "auto"`, which tries to fill to 64). Raise **Max Players** to at least the mode's size, or set
`AutoBotCount` in `Shared\Config.lua` to at most Max Players. (If `BotsMakeRoomForHumans` is `false`, leave room
for human players too.)

**The server feels slow.** Type `!bots perf`, then lower the bot amount, e.g. `!bots set amount 32`.

**I want to see everything the bots do.** Set `DebugLog = true`. The TONGA log, in `%APPDATA%\TONGA\logs\`, then
lists every bot decision. This is meant for developers, and the log gets very long.

## Credits

- **[xOnlyFadi](https://github.com/xOnlyFadi)**: creator and main developer.
- **[dm_tomhe](https://github.com/DmTomHL)**: contributor (spawn and navigation fixes, cover search, tank and gun-post gunners).
- **[fun-bots](https://github.com/Joe91/fun-bots)** (Venice Unleashed): the idea of server bots that play like real players.
- **[TONGA](https://marne.io)**: the server platform the bots run on.

## AI use

The upstream Tonga-Bots project reports using AI and testing changes on a real server before release.
This derivative also uses AI assistance. Its navigation changes still need live server validation.
