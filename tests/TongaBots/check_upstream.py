"""Read-only verification that integration changes stay within parameter hooks and call adapters."""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "bots/Tonga-Bots"
BASE = ROOT.parent / "Tonga-Bots-base"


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
    assert text == read(BASE / relative), f"Unexpected algorithm changes in {relative}"


for file in ("Server/Movement/Navigator.lua", "Server/Combat/Perception.lua"):
    same(file)
assert not (ROOT / "Server/Combat/Pressure.lua").exists()
assert not (ROOT.parents[1] / "scripts/vendor-bots.py").exists()

manager = read(ROOT / "Server/BotManager.lua")
start = manager.index("-- Manual room controls override only this level")
end = manager.index("-- How much leaving now", start)
same("Server/BotManager.lua", (
    ("Behavior.For(bot.player.teamId).respawn", "Config.RespawnDelay"),
    ("Behavior.For(bot.player.teamId).giveup", "Config.GiveUpSeconds"),
), ("local Behavior = require('Behavior')\n", manager[start:end]))

spawner = read(ROOT / "Server/BotSpawner.lua")
start = spawner.index("    local anti = Behavior.For(player.teamId).antitank")
end = spawner.index("    end\n", start) + len("    end\n")
same("Server/BotSpawner.lua", (
    ("Behavior.For(teamId).spawn", "Config.SquadSpawnChance or 0.0"),
), ("local Behavior = require('Behavior')\n", spawner[start:end]))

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
