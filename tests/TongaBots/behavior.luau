-- run_behavior.py embeds the actual plugin sources. Only the host and unrelated systems are stubs.
math.randomseed(2026)
local function noop() end
local function no() return false end
local function yes() return true end
local disk, chat, output
local file = {
	Read = function() return disk end,
	Write = function(_, name, data) assert(name == "settings.txt") disk = data end,
	Delete = function(_, name) assert(name == "settings.txt") disk = nil end,
}
local flags, vehicles, destination = {}, {}, nil
local mates = {}
local clock = { now = 100 }
local function boot(overrides)
	local modules = {
		Clock = clock, Log = { Notice = noop, Limited = noop, Warn = noop }, Stats = { Add = noop },
		Report = {}, Reinforcements = {}, Vehicles = { List = function() return vehicles end }, Airborne = {}, Mcoms = {}, Doors = {},
		GameMode = { HasPlantObjectives = no, IsAirborne = no },
		BadGoals = { Near = no, TargetUnreachable = no, version = 1 },
		Steering = { EnsureView = function() return 1, 0 end }, Routes = {}, Melee = {}, ShotTracer = {},
		TankGun = { IsCannonEmplacement = no }, VehicleTraps = { SetSkipCheck = noop }, VehicleRepair = {}, Flying = {}, Perf = {},
		Outpost = {}, Fortify = {}, FinalStand = {}, Sectors = {},
		Water = { IsDeep = no, IsWaterAt = no, InWater = no }, Bounds = { IsOutside = no },
		Build = {}, BotSpawner = {}, Grenades = { CanAntiTank = no }, ArmourHits = {},
		Navigator = {
			NearestMeshAtLevel = function(p) return p end,
			NavigateTo = function(_, _, pos) destination = pos end,
		},
		Governor = { ScanInterval = function() return 0.25 end, LosChecks = function() return 4 end },
		Points = {
			Radius = function() return 15 end,
			List = function() return flags end, IsCapturable = yes, IsBase = no, IsInside = no,
			Secured = function(point, team) return point.team == team end, RecentlyLost = no,
		},
	}
	for name, value in pairs(overrides or {}) do modules[name] = value end
	local host = setmetatable({
		File = file, Events = { Subscribe = function(_, name, fn) assert(name == "Player:Chat") chat = fn end },
		RaycastManager = { Raycast = noop }, PlayerManager = { GetPlayersBySquad = function() return mates end },
		NavMesh = { Snap = function(_, p) return p end },
		Game = { IsOutsideCombatArea = no, GetMapName = noop, GetGameMode = function() return '' end },
		CharacterPoseType = { CharacterPoseType_Crouch = 1, CharacterPoseType_Prone = 2 },
		RayCastFlags = setmetatable({}, { __index = function() return 0 end }),
	}, { __index = getfenv() })
	function host.require(path)
		local name = path:match("([^/]+)$")
		if not modules[name] then
			local chunk = assert(loadstring(assert(sources[name], path), name))
			modules[name] = setfenv(chunk, host)()
		end
		return modules[name]
	end
	host.require("Commands").Install({ ApplyAutoBotCount = noop })
	return host.require, host
end

local function send(text, name)
	output = {}
	local player = { name = name or "Admin", SendMessage = function(_, msg) table.insert(output, msg) end }
	assert(chat(player, nil, "!BoTs " .. text) == false)
	assert(#output > 0, text)
	return table.concat(output, " ")
end
local function set(key, value, scope)
	local msg = send("behavior set " .. (scope or "team1") .. " " .. key .. " " .. value)
	assert(msg:find(" = "), msg)
end
local loadModule, behaviorHost = boot()
local behavior = loadModule("Behavior")
local aliases = { "attack", "battle", "range", "flank", "defense", "focus", "squad", "awareness",
	"reaction", "aim", "cover", "revive", "supply", "engineer", "antitank", "vehicle" }
assert(#behavior.Keys == 20)
for i, alias in ipairs(aliases) do
	local key = behavior.Keys[i]
	assert(behavior.Key(alias) == key and behavior.Value(1, key) == 50)
	for _, v in ipairs({0, 50, 100}) do
		set(alias, v)
		assert(behavior.For(1)[alias] == (v - 50) / 50 and behavior.For(2)[alias] == 0, alias)
	end
end
send("behavior reset all")
assert(disk == nil)
set("BATTLE", 90, "1")
set("battle", 25, "global")
set("RespawnDelay", 2.5, "2")
set("giveup", 0)
set("spawn", 1)
set("order", "STOP")
local config = loadModule("Config")
config.Admins = { "ADMIN" }
local before = disk
assert(send("behavior get all battle", "guest"):find("BattleAttraction%*=90"))
assert(send("behavior settings team2", "guest"):find("RespawnDelay%*=2.5"))
for _, cmd in ipairs({ "behavior set all battle 10", "behavior reset team1", "set BattleAttraction 10", "reset all" }) do
	assert(send(cmd, "guest"):find("admins"))
end
for _, args in ipairs({ "team1 battle -1", "1 battle 101", "global aim 3.5", "2 aim nan", "2 aim",
	"all aim 123abc", "all order freeze", "1 spawn 1.1", "1 respawn -1", "1 giveup 1e999",
	"1 AutoBotCount 0", "3 attack 75", "1 unknown 3" }) do
	assert(not send("behavior set " .. args):find(" = "), args)
end
assert(disk == before)
disk ..= "team2.AttackPressure 101\nteam1.UnknownKey 33\n"
loadModule, behaviorHost = boot()
behavior = loadModule("Behavior")
local t1, t2 = behavior.For(1), behavior.For(2)
assert(t1.battle == 0.8 and t2.battle == -0.5 and t2.attack == 0)
assert(t1.giveup == 0 and t1.spawn == 1 and t1.order == "stop" and t2.respawn == 2.5)
send("set BattleAttraction 60")
assert(behavior.For(1).battle == 0.8 and behavior.For(2).battle == 0.2)
send("behavior reset 1 battle")
assert(behavior.For(1).battle == 0.2)
set("order", "roam", "all")
assert(behavior.For(1).order == "roam" and not behavior.Override(1, "DefaultOrder"))
send("set MaxBots 30")
send("behavior reset all")
assert(loadModule("Config").MaxBots == 30 and behavior.For(2).respawn == 1)
set("range", 0)
send("reset all")
assert(disk == nil and behavior.For(1).range == 0)
print("PASS: 20 settings, validation, permissions, inheritance, persistence and legacy commands")

local origin, front = vector.create(0, 0, 0), vector.create(100, 0, 0)
local perception, director = loadModule("Perception"), loadModule("Director")
flags = { { key = "A", name = "A", position = front, team = 1, maxCapture = 4 },
    { key = "B", name = "B", position = -front, team = 2, maxCapture = 4 } }
local bots, alive = {}, {}
for id = 1, 12 do
    bots[id] = { name = "bot", player = { id = id, teamId = 1, squadId = 2 }, objective = { directorRole = 0 } }
    alive[id] = { id = id, position = origin }
end
local function guards()
    director.Reset()
    for _, b in ipairs(bots) do b.objective = {directorRole = 0} end
    director.Update(bots, 10, alive)
    local n = 0
    for _, b in ipairs(bots) do if b.objective.directorRole == 2 then n += 1 end end
    return n
end
local normal = guards()
set("attack", 100)
assert(guards() < normal)
set("attack", 50)
set("defense", 100)
assert(guards() > normal)
send("behavior reset all")
print("PASS existing upstream guard budget responds to attack and defense parameters")

local function assignment(module)
    module.Reset()
    for _, bot in ipairs(bots) do bot.objective = { directorRole = 0 } end
    module.Update(bots, 10, alive)
    local results = {}
    for _, bot in ipairs(bots) do
        table.insert(results, tostring(bot.objective.directorKey) .. "/" .. tostring(bot.objective.directorRole))
    end
    return table.concat(results, ",")
end
for _, owners in ipairs({{1, 2}, {1, 1}, {2, 2}}) do
    flags[1].team, flags[2].team = owners[1], owners[2]
    assignment(director)
end
flags[1].team, flags[2].team = 1, 2
print("PASS default Director assignments remain stable for mixed, all-held and all-hostile flags")

local weapon, aiming, targeting = loadModule("Weapon"), loadModule("Aiming"), loadModule("Targeting")
local gun = { gunAutomatic = true, falloffEnd = 40, burstShotsLeft = 2, burstShotIndex = 3,
	settleTime = 1, targetSpeed = 0, proneHold = 0, crouchHold = 0, suppression = 0 }
perception.IsShotBlocked = no
local function sees(pos, team)
	local combat = { attackerTimer = 0, suppression = 0, lastSeenTimer = 0 }
	local me = { id = 1, team = 1, feet = origin, eye = origin, fwdX = 1, fwdZ = 0 }
    local enemy = { id = 21, team = team or 2, player = { name = "enemy" }, position = pos, fwdX = -1, fwdZ = 0 }
	targeting.Update(bots[1], combat, 3, {enemy}, me, front)
	return combat.targetVisible
end
assert(weapon.HoldFireRange(gun, behavior.For(1)) == 80 and not sees(front * 1.2))
set("range", 100)
assert(weapon.HoldFireRange(gun, behavior.For(1)) > 120 and sees(front * 1.2))
set("range", 0)
assert(not sees(front * 0.6))
local side = vector.create(5, 0, 30)
assert(not sees(side))
set("awareness", 100)
assert(sees(side))
local spread = aiming.DrawShotError(gun, true, 40, behavior.For(1))
set("aim", 100)
assert(aiming.DrawShotError(gun, true, 40, behavior.For(1)) < spread)
print("PASS: target acquisition, weapon range, peripheral vision and shot spread")
for _, mode in ipairs({"DakarSolo0","DakarDuo0","DakarSquad0"}) do
    behaviorHost.Game.GetGameMode = function() return mode end
    assert(sees(front * .1, 60) and not sees(front * .1, 1) and not sees(front * .1, 0))
end
behaviorHost.Game.GetGameMode = function() return "" end
assert(not sees(front * .1, 60))
print("PASS Dakar third-party target acquisition and normal mode isolation")

local revive = loadModule("Revive")
local medic = bots[1]
medic.kitClass, medic.Soldier = "Medic", yes
perception.Downed = function()
	return { { id = 99, team = 1, position = front * 0.75,
		player = { name = "patient", isValid = true, onlineId = 0, squadId = 3 } } }
end
revive.Assign({medic}, alive, 1)
assert(not medic.revive)
set("revive", 100)
revive.Assign({medic}, alive, 1)
assert(medic.revive and medic.revive.id == 99)
local soldier = { isValid = true, weaponsComponent = { weapons = { {primaryAmmo = 30} } } }
local ammo = { ammoCheckTimer = 0, primaryRoundsMax = 100 }
weapon.CheckAmmo(medic, ammo, soldier, 4)
assert(not ammo.lowAmmo)
set("supply", 100)
weapon.CheckAmmo(medic, ammo, soldier, 4)
assert(ammo.lowAmmo)
print("PASS: medic dispatch and low-ammo threshold")
do
    local rescuer = {name="ally", player={id=55,teamId=48,squadId=0}, Soldier=yes,
        dakar={state="Alive"},steer={viewPitch=0}}
    local body = {isValid=true,isAlive=false,isInteractiveManDown=true}
    local victim = {id=90,team=49,position=vector.create(1,0,0),soldier=body,
        player={teamId=49,squadId=0,isValid=true,onlineId=0,name="down",soldier=body}}
    local members={{id=55,team=48,position=origin}}
    local saved=perception.Downed
    perception.Downed=function() return {victim} end
    revive.Assign({rescuer},members,1)
    assert(not rescuer.revive)
    victim.team,victim.player.teamId=48,48
    revive.Assign({rescuer},members,1)
    assert(rescuer.revive and rescuer.revive.id==90)
    local called = 0
    local medicBody = {Revive=function(_,t) assert(t==body) called+=1 return 2 end}
    assert(revive.Update(rescuer,medicBody,{trans=origin},0.2) and called==1)
    body.isAlive=true
    assert(not revive.Update(rescuer,medicBody,{trans=origin},0.2) and not rescuer.revive)
    perception.Downed=saved
    print("PASS Firestorm native revive within a high-numbered team only")
end

local supplies = loadModule("Supplies")
local giver = { name = "giver", player = { id = 4, teamId = 1 }, action = {}, move = {}, combat = { suppression = 0 },
	steer = { viewPitch = 0, viewYaw = 0 }, loadoutNames = { [2] = "Medical_Pouch" } }
local patient = { id = 7, team = 1, health = 80, maxHealth = 100, position = vector.create(10, 0, 0),
	player = { isValid = true, onlineId = 0, name = "patient", soldier = soldier }, soldier = soldier }
local pouch = { isValid = true, CanSupply = yes, weaponsComponent = { weapons = { [3] = { primaryAmmo = 2 } } } }
local function offer(value)
	set("supply", value)
	supplies.Reset(giver)
	giver.supplies.considerTimer = 0
	return supplies.Update(giver, pouch, { trans = origin }, { patient }, false, 0.1)
end
assert(not offer(50) and offer(100) and giver.supplies.targetId == 7)
print("PASS: proactive medical supply to a teammate")


local repair = loadModule("RepairVehicles")
local truck = { id = 53, crewTeam = 1, armour = true, position = vector.create(40, 0, 0),
	entity = { isValid = true, health = 92, maxHealth = 100 } }
vehicles = { truck }
local support = { player = { id = 10, teamId = 1, squadId = 0 }, Soldier = function() return soldier end,
	name = "support", kitClass = "Support", objective = {} }
assert(not repair.Move(support, { trans = origin }, 0.2))
set("engineer", 100)
clock.now += 1
assert(repair.Move(support, { trans = origin }, 0.2))
assert(support.objective.why == "repair friendly vehicle")
local at = loadModule("AntiTank")
local assault = { player = { id = 11, teamId = 1, squadId = 2 }, name = "assault",
	loadoutNames = { [2] = "PIAT" }, antiTank = at.NewState() }
local launcher = { isValid = true, weaponsComponent = { weapons = { [3] = { primaryAmmo = 2 } } } }
local function hunt()
	return at.Update(assault, launcher, {}, { feet = origin }, 0.5)
end
truck.crewTeam, truck.position = 2, front * 1.4
perception.IsSightBlocked = no
assert(not hunt())
set("antitank", 100)
local mode, target = hunt()
assert(mode == "navigate" and target == truck.position)
print("PASS: Support vehicle repair and anti-armour pursuit")
do
    assault.player.teamId,assault.dakar,assault.antiTank=51,{state="Alive",armed=true},at.NewState()
    truck.crewTeam=51
    assert(not hunt())
    truck.crewTeam,truck.position=54,front*0.8
    local how,p=hunt()
    assert(how=="navigate" and p==truck.position)
    assault.player.teamId,assault.dakar,truck.crewTeam,truck.position=1,nil,2,front*1.4
    print("PASS Firestorm anti-vehicle pursuit skips same-team vehicles")
end

send("behavior reset all")
local driving = loadModule("Driving")
local driver = { player = { id = 3, teamId = 1 }, name = "driver", wantsVehicle = true }
truck.type, truck.crewTeam, truck.position = "test/VEH_Tank_A", 0, front * 0.50
truck.entity.acceptsPlayers, truck.entity.GetPlayerInEntry = true, noop
assert(not driving.Consider(driver, origin, front))
set("vehicle", 100)
driver.driveCheck, driver.wantsVehicle = 0, true
assert(driving.Consider(driver, origin, front) and driver.drive.vehicleId == truck.id)

local rush, squad = loadModule("Rush"), loadModule("SquadLead")
local follower = { player = { id = 13, teamId = 1, squadId = 2 }, name = "follower", objective = { rush = rush.NewState() } }
follower.objective.rush.aggressionRoll = 0.7
assert(not rush.IsAggressiveAttacker(follower))
set("attack", 100)
assert(rush.IsAggressiveAttacker(follower))
mates = { { isSquadLeader = true, teamId = 1, squadId = 2, onlineId = 1, isValid = true,
	name = "leader", soldier = { isAlive = true, worldTransform = { trans = front * 0.4 } } } }
assert(squad.Think(follower) and not follower.objective.squadLeadFlag)
set("squad", 100)
assert(not squad.Think(follower) and follower.objective.squadLeadFlag == "A")
print("PASS: vehicle selection, Rush aggression and human squad leader support")

local firing = loadModule("Firing")
local function engage(value)
	set("reaction", value)
	set("cover", value)
	math.randomseed(1234)
	local covers, delay = 0, 0
	for _ = 1, 50 do
		local combat = { suppression = 0, proneHold = 0, crouchHold = 0 }
		local bot = { name = "test", player = {teamId = 1}, cover = {} }
		local enemy = { id = 55, player = {name = "enemy"}, position = front }
		firing.Update(bot, combat, {}, {}, enemy, {distance = 30, yawError = 1}, nil, nil, 0.01)
		covers += combat.engageCover and 1 or 0
		delay += combat.reactionTimer
	end
	return covers, delay
end
local lowCover, slow = engage(0)
local highCover, fast = engage(100)
assert(highCover > lowCover and fast < slow)
print("PASS: cover preference and reaction time")
