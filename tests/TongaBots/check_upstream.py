"""Read-only verification that integration changes stay within parameter hooks and call adapters."""
from pathlib import Path
import difflib
import os
import sys

configured = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(os.environ.get("TONGA_BOTS_TEST_ROOT", ""))
if configured and configured.is_dir() and (configured / "Tonga-Bots-base").is_dir():
    ROOT = configured / "Tonga-Bots"
    BASE = configured / "Tonga-Bots-base"
else:
    ROOT = Path(__file__).resolve().parents[2] / "bots/Tonga-Bots"
    BASE = ROOT.parent / "Tonga-Bots-base"

if not ROOT.is_dir() or not BASE.is_dir():
    print("SKIP Bot source checks: no user-provided Tonga-Bots test fixture was supplied")
    raise SystemExit(0)


def read(path):
    return path.read_text(encoding="utf-8-sig")


def same(relative, changes=(), remove=()):
    text = read(ROOT / relative)
    for value in remove:
        assert value in text, (relative, value)
        text = text.replace(value, "")
    for current, original in changes:
        assert current in text, (relative, current)
        text = text.replace(current, original)
    expected = read(BASE / relative)
    if text != expected:
        print("".join(difflib.unified_diff(expected.splitlines(True), text.splitlines(True),
                                           fromfile=str(BASE / relative), tofile=str(ROOT / relative))))
    assert text == expected, f"Unexpected algorithm changes in {relative}"


for file in ("Server/Movement/Navigator.lua", "Server/Combat/Perception.lua"):
    same(file)
assert not (ROOT / "Server/Combat/Pressure.lua").exists()
assert not (ROOT.parents[1] / "scripts/vendor-bots.py").exists()

manager = read(ROOT / "Server/BotManager.lua")
start = manager.index("-- Manual room controls override only this level")
end = manager.index("-- How much leaving now", start)
trim_start = manager.index("trimFirestormPlayers = function()")
trim_end = manager.index("\n-- Room for humans (Config.BotsMakeRoomForHumans)", trim_start) + 1
same("Server/BotManager.lua", (
    ("Behavior.For(bot.player.teamId).respawn", "Config.RespawnDelay"),
    ("Behavior.For(bot.player.teamId).giveup", "Config.GiveUpSeconds"),
    (
        "local FIRESTORM_PLAYER_LIMIT = 60\n"
        "local function isFirestormMode()\n"
        "    local mode = tostring(Game:GetGameMode())\n"
        "    return mode == 'DakarSquad0' or mode == 'DakarDuo0' or mode == 'DakarSolo0'\n"
        "end\n\n",
        "",
    ),
    (
        "local function modePlayerCount()\n"
        "    if isFirestormMode() then\n"
        "        return FIRESTORM_PLAYER_LIMIT, 'Firestorm'\n"
        "    end\n",
        "local function modePlayerCount()\n",
    ),
    (
        "local function resolveAutoBotCount()\n"
        "    if isFirestormMode() then\n"
        "        autoBotCount = math.min(FIRESTORM_PLAYER_LIMIT, Config.MaxBots)\n"
        "        return \"Firestorm total player target 60\"\n"
        "    end\n"
        "    local wanted = tonumber(Config.AutoBotCount) -- (nil: \"auto\")\n",
        "local function resolveAutoBotCount()\n    local wanted = tonumber(Config.AutoBotCount) -- (nil: \"auto\")\n",
    ),
    (
        "    local includeHumans = Config.BotsMakeRoomForHumans or isFirestormMode()\n"
        "    local target = math.min(autoBotCount - (includeHumans and humans[1] + humans[2] or 0), Config.MaxBots)\n",
        "    local target = math.min(autoBotCount - (Config.BotsMakeRoomForHumans and humans[1] + humans[2] or 0), Config.MaxBots)\n",
    ),
    (
        "    local humans = isFirestormMode() and allHumansByTeam() or humansByTeam()\n",
        "    local humans = humansByTeam()\n",
    ),
    (
        "-- Firestorm's pre-round roster is built before a client's soldier is spawned.\n"
        "-- Count every connected human when reserving Bot slots so those slots exist in\n"
        "-- the native roster while the hangar is loading. Normal population logic still\n"
        "-- counts only humans that have finished loading.\n"
        "local function allHumansByTeam()\n"
        "    local counts = { 0, 0 }\n"
        "    for _, player in ipairs(PlayerManager:GetPlayers()) do\n"
        "        if player.onlineId ~= 0 and counts[player.teamId] then\n"
        "            counts[player.teamId] += 1\n"
        "        end\n"
        "    end\n"
        "    return counts, counts[1] + counts[2]\n"
        "end\n\n",
        "",
    ),
    (
        "    -- Register Firestorm Bot players as soon as the level is loaded. Their\n"
        "    -- soldiers still wait for a loaded human anchor in BotSpawner, but the\n"
        "    -- native pre-round roster sees the Bot slots from the beginning.\n"
        "    autoBotTimer = autoBotCount > 0 and (isFirestormMode() and 0 or Config.AutoBotDelay) or nil\n",
        "    autoBotTimer = autoBotCount > 0 and Config.AutoBotDelay or nil\n",
    ),
    (
        "            if isFirestormMode() or not Config.AutoBotsWaitForHuman or humans > 0 then\n",
        "            if not Config.AutoBotsWaitForHuman or humans > 0 then\n",
    ),
    (
        "local firestormRosterLogged = false\n",
        "",
    ),
    (
        "        -- Firestorm decides whether to leave the hangar from the native roster\n"
        "        -- that exists before Level:Loaded. Register the virtual player slots as\n"
        "        -- soon as the first human joins, while soldiers still wait for the map.\n"
        "        if isFirestormMode() and not autoBotsAdded and autoBotTimer == nil then\n"
        "            autoBotCount = math.min(FIRESTORM_PLAYER_LIMIT, Config.MaxBots)\n"
        "            autoBotTimer = 0.0\n"
        "            Log.Notice(\"Firestorm pre-round roster registration armed\")\n"
        "        end\n",
        "",
    ),
    (
        "    firestormRosterLogged = false\n",
        "",
    ),
    (
        "-- Firestorm can show a Bot in the hangar before the native pre-round roster\n"
        "-- considers that slot ready. Record the native flags once the automatic fill\n"
        "-- reaches its target so a later deployment decision is based on the real slot\n"
        "-- state instead of the visible player count alone.\n"
        "local function logFirestormRoster()\n"
        "    if not isFirestormMode() or firestormRosterLogged or not autoBotsAdded then\n"
        "        return\n"
        "    end\n"
        "    local total, botsCount, humansCount = 0, 0, 0\n"
        "    local inGame, persistence, spawnAllowed, soldiers = 0, 0, 0, 0\n"
        "    for _, player in ipairs(PlayerManager:GetPlayers()) do\n"
        "        total += 1\n"
        "        local bot = botsById[player.id]\n"
        "        if bot then\n"
        "            botsCount += 1\n"
        "        elseif player.onlineId ~= 0 then\n"
        "            humansCount += 1\n"
        "        end\n"
        "        if player.isInGame then inGame += 1 end\n"
        "        if player.isPersistenceReady then persistence += 1 end\n"
        "        if player.isSpawnAllowed then spawnAllowed += 1 end\n"
        "        if player.soldier then soldiers += 1 end\n"
        "    end\n"
        "    Log.Notice(string.format(\n"
        "        \"Firestorm roster probe: slots %d/%d, humans %d, bots %d, inGame %d, persistence %d, spawnAllowed %d, soldiers %d\",\n"
        "        total, FIRESTORM_PLAYER_LIMIT, humansCount, botsCount, inGame, persistence, spawnAllowed, soldiers))\n"
        "    firestormRosterLogged = true\n"
        "end\n\n",
        "",
    ),
    (
        "        logFirestormRoster()\n",
        "",
    ),
    (
        "    if (Config.BotsMakeRoomForHumans or isFirestormMode()) and autoBotsAdded and autoBotCount > 0 then\n",
        "    if Config.BotsMakeRoomForHumans and autoBotsAdded and autoBotCount > 0 then\n",
    ),
    (
        "        local firestorm = isFirestormMode()\n"
        "        local botLimit = firestorm and math.min(Config.MaxBots, FIRESTORM_PLAYER_LIMIT) or Config.MaxBots\n"
        "        if #bots >= botLimit or (firestorm and #PlayerManager:GetPlayers() >= FIRESTORM_PLAYER_LIMIT) then\n"
        "            Log.Warn(string.format(\"MaxBots (%d) reached\", botLimit))\n"
        "            break\n"
        "        end\n",
        "        if #bots >= Config.MaxBots then\n"
        "            Log.Warn(string.format(\"MaxBots (%d) reached\", Config.MaxBots))\n"
        "            break\n"
        "        end\n",
    ),
    (
        "    if isFirestormMode() and trimFirestormPlayers then\n"
        "        trimFirestormPlayers()\n"
        "    end\n",
        "",
    ),
    (
        "                local firestormDeployReady = isFirestormMode() and BotSpawner.FirestormDeploymentReady()\n"
        "                local deployAllowed = bot.player.isSpawnAllowed or firestormDeployReady\n"
        "                if not deployAllowed\n"
        "                    and bot.deadTime < Config.RespawnDelay + 10 then\n"
        "                    Stats.Add(\"spawnWaitsForGame\")\n"
        "                else\n"
        "                    -- (Asked only once the bot may spawn: it walks every vehicle, and bots wait seconds for the game.)\n"
        "                    local tank = not firestormDeployReady and TankDeploys.Wanted(bot, BotManager.GetBot)\n"
        "                    if not bot.player.isSpawnAllowed then\n"
        "                        Stats.Add(\"spawnsForced\") -- 10 s past the delay and the game still says no\n"
        "                    end\n"
        "                    bot.deadTime = 0.0\n"
        "                    lastSpawnTick = tickIndex -- (a failed attempt counts too)\n"
        "                    start = Perf.Start()\n"
        "                    local spawnStart = os.clock()\n"
        "                    if not (tank and TankDeploys.Begin(bot)) then\n",
        "                if not bot.player.isSpawnAllowed and bot.deadTime < Config.RespawnDelay + 10 then\n"
        "                    Stats.Add(\"spawnWaitsForGame\")\n"
        "                else\n"
        "                    -- (Asked only once the bot may spawn: it walks every vehicle, and bots wait seconds for the game.)\n"
        "                    local tank = TankDeploys.Wanted(bot, BotManager.GetBot)\n"
        "                    if not bot.player.isSpawnAllowed then\n"
        "                        Stats.Add(\"spawnsForced\") -- 10 s past the delay and the game still says no\n"
        "                    end\n"
        "                    bot.deadTime = 0.0\n"
        "                    lastSpawnTick = tickIndex -- (a failed attempt counts too)\n"
        "                    start = Perf.Start()\n"
        "                    local spawnStart = os.clock()\n"
        "                    if not (tank and TankDeploys.Begin(bot)) then\n",
    ),
), (
    "local Behavior = require('Behavior')\n",
    "local trimFirestormPlayers\n\n",
    manager[trim_start:trim_end],
    manager[start:end],
))

spawner = read(ROOT / "Server/BotSpawner.lua")
start = spawner.index("    local anti = Behavior.For(player.teamId).antitank")
end = spawner.index("    end\n", start) + len("    end\n")
firestorm_start = spawner.index("local FIRESTORM_MELEE_SLOT = 7")
firestorm_end = spawner.index("-- What a spawn spot's rays stop on", firestorm_start)
native_empty = (
    "        if result == 0 and player.soldier then\n"
    "            if shipBorne then\n"
    "                local boatV, boatSeat = Driving.PickSpawnBoat(teamId)\n"
    "                if boatV and boatSeat ~= nil then\n"
    "                    bot._pendingSpawnBoat = { v = boatV, seat = boatSeat }\n"
    "                end\n"
    "            end\n"
    "            Stats.Add(teamSpawn and \"spawnsAtTeamSpawner\" or \"spawnsAtSpawnPoint\")\n"
    "            return nil, teamSpawn and \"a team spawner (no capture point)\" or \"a team spawn point\", true,\n"
    "                hasOrderTarget and { orderTarget = true } or nil, personalTargets\n"
    "        end\n"
    "        if result == 0 then\n"
    "            Log.Limited(\"native empty\", string.format(\"%s: native spawn returned success but no soldier was attached\", bot.name))\n"
    "        end\n"
)
native_flag_empty = (
    "            if result == 0 and player.soldier then\n"
    "                Stats.Add(\"spawnsOnFlag\")\n"
    "                if #personalTargets > 0 then\n"
    "                    Stats.Add(\"frontlineFlagSpawns\")\n"
    "                end\n"
    "                return nil, \"flag \" .. point.name .. \" (the flag's own spawn point)\", true,\n"
    "                    hasOrderTarget and { orderTarget = true } or nil, personalTargets\n"
    "            end\n"
    "            if result == 0 then\n"
    "                Log.Limited(\"native flag empty\", string.format(\"%s: native flag spawn returned success but no soldier was attached\", bot.name))\n"
    "            end\n"
)
native_flag_original = (
    "            if result == 0 then\n"
    "                Stats.Add(\"spawnsOnFlag\")\n"
    "                if #personalTargets > 0 then\n"
    "                    Stats.Add(\"frontlineFlagSpawns\")\n"
    "                end\n"
    "                return nil, \"flag \" .. point.name .. \" (the flag's own spawn point)\", true,\n"
    "                    hasOrderTarget and { orderTarget = true } or nil, personalTargets\n"
    "            end\n"
)
native_original = (
    "        if result == 0 then\n"
    "            if shipBorne then\n"
    "                local boatV, boatSeat = Driving.PickSpawnBoat(teamId)\n"
    "                if boatV and boatSeat ~= nil then\n"
    "                    bot._pendingSpawnBoat = { v = boatV, seat = boatSeat }\n"
    "                end\n"
    "            end\n"
    "            Stats.Add(teamSpawn and \"spawnsAtTeamSpawner\" or \"spawnsAtSpawnPoint\")\n"
    "            return nil, teamSpawn and \"a team spawner (no capture point)\" or \"a team spawn point\", true,\n"
    "                hasOrderTarget and { orderTarget = true } or nil, personalTargets\n"
    "        end\n"
)
fallback_a = (
    "        if isFirestormMode() then\n"
    "            local transform = firestormPlayerTransform(player)\n"
    "            if transform then\n"
    "                return transform, \"beside a living Firestorm player\", false, nil, personalTargets\n"
    "            end\n"
    "        end\n"
)
fallback_b = (
    "    if isFirestormMode() then\n"
    "        local transform = firestormPlayerTransform(player)\n"
    "        if transform then\n"
    "            return transform, \"beside a living Firestorm player\", false, nil, personalTargets\n"
    "        end\n"
    "    end\n"
)
kit_filter = (
    "        if isFirestormMode() then\n"
    "            local dakar = {}\n"
    "            for _, entry in ipairs(variants) do\n"
    "                if entry.name:find(\"_Dakar\", 1, true) then\n"
    "                    table.insert(dakar, entry)\n"
    "                end\n"
    "            end\n"
    "            if #dakar > 0 then\n"
    "                variants = dakar\n"
    "            end\n"
    "        end\n"
)
loaded_kits = (
    "-- The loaded kits as { side, class, name, kit }.\n"
    "local function loadedKits()\n"
    "    local kits = {}\n"
    "    for _, entry in ipairs(KIT_NAMES) do\n"
    "        local container = ResourceManager:SearchForDataContainer(entry.name)\n"
    "        if container then\n"
    "            table.insert(kits, {\n"
    "                side = entry.side,\n"
    "                class = entry.class,\n"
    "                name = entry.name,\n"
    "                kit = VeniceSoldierCustomizationAsset(container)\n"
    "            })\n"
    "        end\n"
    "    end\n"
    "    return kits\n"
    "end\n"
)
loaded_kits_original = (
    "-- The loaded kits as { side, class, kit }.\n"
    "local function loadedKits()\n"
    "    local kits = {}\n"
    "    for _, entry in ipairs(KIT_NAMES) do\n"
    "        local container = ResourceManager:SearchForDataContainer(entry.name)\n"
    "        if container then\n"
    "            table.insert(kits, { side = entry.side, class = entry.class, kit = VeniceSoldierCustomizationAsset(container) })\n"
    "        end\n"
    "    end\n"
    "    return kits\n"
    "end\n"
)
firestorm_loadout = (
    "    local loadout, summary, names\n"
    "    if isFirestormMode() then\n"
    "        loadout, summary, names = firestormLoadout(bot.kit)\n"
    "    else\n"
    "        loadout, summary, names = randomLoadout(bot.kit, bot.kitClass)\n"
    "    end\n"
)
same("Server/BotSpawner.lua", (
    ("Behavior.For(teamId).spawn", "Config.SquadSpawnChance or 0.0"),
    (firestorm_loadout, "    local loadout, summary, names = randomLoadout(bot.kit, bot.kitClass)\n"),
    (loaded_kits, loaded_kits_original),
    (native_flag_empty, native_flag_original),
    (native_empty, native_original),
), ("local Behavior = require('Behavior')\n", spawner[start:end],
    spawner[firestorm_start:firestorm_end], fallback_a, fallback_b, kit_filter))

same("Server/Objectives/Conquest.lua", (
    ("math.clamp(0.2 + profile.guardDelta, 0, 1)", "0.2"),
    ("RESCUE_RANGE * (1 + 0.4 * profile.defense - 0.15 * profile.focus)", "RESCUE_RANGE"),
    ("reliefLimit", "RESCUE_LIMIT"),
    ("RESCUE_TIME * (1 + 0.5 * profile.defense)", "RESCUE_TIME"),
    ("(4 + math.random() * 2) * (1 + 0.5 * profile.focus)", "4 + math.random() * 2"),
    (" * profile.flankScale", ""),
), (
    "local Behavior = require('../Behavior')\n",
    "    local profile = Behavior.For(team)\n",
    "        local reliefLimit = RESCUE_LIMIT + math.round(2 * profile.defense)\n",
    "        flankProb += profile.flank * (profile.flank > 0 and (1 - flankProb) or flankProb)\n",
))

same("Server/Objectives/Director.lua", (
    ("objectives[f].maxCapture + math.round(profile.defense * 2)", "objectives[f].maxCapture"),
    ("4 + math.round(profile.defense * 2)", "4"),
    ("((singleFrontHeld and f == singleFrontHeld) and 220 or 150) * (1 + 0.40 * profile.defense)", "(singleFrontHeld and f == singleFrontHeld) and 220 or 150"),
    ("45 * (1 + 0.6 * profile.focus)", "45"),
    ("350 * (1 + 0.75 * profile.battle - 0.5 * profile.flank)", "350"),
), (
    "local Behavior = require('../Behavior')\n",
    "    local profile = Behavior.For(team)\n",
    "        budget = math.clamp(budget + math.round(profile.guardDelta * n), 0, n - 1)\n",
))

same("Server/Movement/LocalNav.lua", (
    ("(allowShort and 42.0 or 68.0) * profile.flankScale", "allowShort and 42.0 or 68.0"),
    ("(36.0 + 16 * profile.flank - 10 * profile.battle)", "36.0"),
), (
    "local Behavior = require('../Behavior')\n",
    "    local profile = Behavior.For(team)\n",
    "    latBase *= 1 + 0.35 * profile.flank\n",
))

same("Server/Combat/Combat.lua", (
    ("45 - 10 * cover", "45"),
    ("(0.12 + 0.09 * cover)", "0.12"),
    ("FLAG_PRONE_SUPPRESSION_MIN - 0.20 * cover", "FLAG_PRONE_SUPPRESSION_MIN"),
    ("(0.15 * (CROUCH_CHANCE_SCALE[temperament] or 1.0) + 0.12 * cover)", "0.15 * (CROUCH_CHANCE_SCALE[temperament] or 1.0)"),
    ("Weapon.HoldFireRange(combat, profile)", "Weapon.HoldFireRange(combat)"),
    ("36 * profile.rangeScale", "36"),
    ("profile.supplyRange", "80.0"),
    ("Rush.ResponseRange(me.team)", "120"),
    ("FLAG_ATTACK_PUSH_MIN_ENEMY * profile.pushScale", "FLAG_ATTACK_PUSH_MIN_ENEMY"),
    ("FLAG_PRONE_SUPPRESSION_MIN - 0.12 * profile.cover + 0.10 * profile.attack", "FLAG_PRONE_SUPPRESSION_MIN"),
    ("Rush.ATTACKER_PUSH_MIN_RANGE * profile.pushScale", "Rush.ATTACKER_PUSH_MIN_RANGE"),
    ("0.4 * Behavior.For(me.team).distraction", "0.4"),
), (
    "local Behavior = require('../Behavior')\n",
    "    local cover = Behavior.For(me.team).cover\n",
    "    local profile = Behavior.For(me.team)\n",
))
print("PASS upstream Navigator/Perception and parameter-only Combat, Conquest, Director, LocalNav, spawning and automatic refill structure")
