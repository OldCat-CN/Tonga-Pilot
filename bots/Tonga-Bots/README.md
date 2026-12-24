# Tonga-Bots for Tonga-Pilot

本目录以 [MarneBF/Tonga-Bots](https://github.com/MarneBF/Tonga-Bots) 的纯上游基线为基础，基线提交为 `01304ca2a5b014244a95e9f971097a87c18716ac`。增加行为参数、`!bots behavior` 指令、启动器滑块桥接与新增/移除 Bot 调用适配，插件名称和版本号沿用上游。来源见 [SOURCE.md](../SOURCE.md)。

## 运行时调整 Bot 行为

在聊天框输入 `!bots behavior help`，可查询或调整全局和双方参数。

```text
!bots behavior settings team1
!bots behavior set team1 battle 80
!bots behavior get all battle
!bots behavior reset team1 battle
!bots behavior reset all
```

所有玩家可以查看，写入及重置沿用 `Shared/Config.lua` 的 `Admins` 权限。默认空名单允许任何玩家修改。参数保存到插件 `data/settings.txt`，队伍覆盖按当前队伍编号生效。原有 `!bots set` 与 `!bots reset` 保持兼容。

16 项倾向取 0–100 的整数，默认 50，调节原有决策中的概率、阈值、距离、人数或等待时间。完整 20 项参数见 [Bot 行为控制](../../docs/Bot行为控制.md)。

- 进攻、交火欲望、绕侧、防守、目标专注和小队凝聚作用于原有攻守分配、争夺旗点评分、侧路、回援、任务保持和队友支援。
- 交火距离、警觉、反应、精度和掩体意识调整原有战斗计算。自动武器与副武器保留原超距分支，半自动与栓动武器保留原开火距离规则。
- 救援、补给、工程、反载具和载具使用调整原支援行为范围、人数及频率，已有任务继续按原优先级执行。
- 重生等待默认 1 秒，放弃救援等待默认 15 秒。空降守方固定 25 秒，最终决战不主动放弃，已有救援者赶来时保留延长等待。
- 小队部署基础概率默认 0.5。前线压力仍可向 max(基础概率, 0.85) 提高实际概率，紧急、登陆和失败保底继续生效。
- 默认命令保留 `objective`、`roam`、`stop`。停止命令沿用原分支优先级，救援、交战、取车和紧急动作可先于常规目标移动执行。

手动新增、按数量或 ID 移除后，按当前两队人数与待加入名额重设本局维持目标，取消未完成的开局填充。新增复用原队列并受 `Config.MaxBots` 限制，移除复用原删除逻辑。真人腾位继续生效，换图后恢复配置中的上游自动人数。

## 安装与离线检查

将插件放入服务器实例的 `plugins/Tonga-Bots`，保留 `data`，在 `plugins/modlist.txt` 登记 `Tonga-Bots` 后重新加载。启动器安装入口会备份旧源码并保留配置和数据。

在 Tonga-Pilot 仓库根目录运行 `python scripts/check-bots.py <Luau工具目录>` 可只读核对源码、编译 Lua 并运行行为、原交战与目标分配、补员和桥接测试。检查不启动 BFV，也不连接真实 RCON。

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
