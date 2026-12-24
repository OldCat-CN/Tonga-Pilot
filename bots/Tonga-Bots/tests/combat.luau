-- Actual combat, cover and asynchronous push paths. Only world APIs, perception and trigger/aim output are controlled.
local loadModule, host = boot({ BotSpawner = false, TankDeploys = {} })
local behavior, combat, pressure = loadModule('Behavior'), loadModule('Combat'), loadModule('Pressure')
local defaults = {}
for _, key in ipairs(behavior.Keys) do defaults[key] = behavior.Value(1, key) end
local function reset()
    for key, value in pairs(defaults) do behavior.Set('all', key, value) end
    behavior.Refresh()
end
local function set(key, value, team)
    behavior.Set(team or 1, assert(behavior.Key(key)), value)
    behavior.Refresh()
end
local origin = vector.create(0, 0, 0)
local transform = { trans = origin, forward = vector.create(1, 0, 0), right = vector.create(0, 0, 1) }
local target = { id = 99, team = 2, position = vector.create(30, 0, 0), pose = 0 }
local seen, straight, blocked, requests, cancels = true, true, false, 0, 0
host.NavMesh.RequestPath = function() requests += 1 return requests end
host.NavMesh.TakePath = function() return 'pending' end
host.NavMesh.CancelPath = function() cancels += 1 end
host.NavMesh.CanGoStraight = function() return straight end
host.RaycastManager.RaycastHits = function() return {} end
loadModule('Steering').Hold = noop
local melee = loadModule('Melee')
melee.NewState, melee.IsLocked, melee.UpdateLock = function() return {} end, no, no
local grenades = loadModule('Grenades')
grenades.NewState, grenades.Update, grenades.Flush, grenades.Consider = function() return {} end, no, no, no
loadModule('AntiTank').Update = noop
loadModule('Build').Busy = no
local game = loadModule('GameMode')
game.IsRushLike, game.HasPlantObjectives, game.IsAirborne, game.HasSectors = no, no, no, no
local targeting = loadModule('Targeting')
targeting.TakeHits = noop
targeting.Update = function(_, state) state.targetVisible = seen state.targetId = target.id return seen and target or nil end
local aiming = loadModule('Aiming')
aiming.Aim = function(_, _, me)
    local dx, dz = target.position.x - me.feet.x, target.position.z - me.feet.z
    local d = math.sqrt(dx * dx + dz * dz)
    return { distance = d, dx = dx, dz = dz, horizontal = d }
end
aiming.Watch = function() return 1, 30 end
loadModule('Weapon').Live = noop
loadModule('Firing').Update = function(bot) bot.action.fire = true end
loadModule('BadGoals').TargetUnreachable = function() return blocked end
local point = nil
loadModule('Points').Get = function() return point end
local owner = { gear = no, revive = no, reviveUnderFire = no, commit = no }
local soldier = { isValid = true, health = 100, maxHealth = 100, pose = 0, worldTransform = transform }
local function bot()
    local b = { name = 'regression', player = { id = 1, teamId = 1 }, order = { kind = 'objective' },
        objective = { flag = {}, rush = loadModule('Rush').NewState() }, move = {forward = 0, strafe = 0}, action = {},
        steer = {viewYaw = 0, water = { swimTime = 0 }, jumpCooldown = 1} }
    combat.Reset(b)
    b.combat.gunAutomatic, b.combat.falloffEnd = true, 40
    return b
end
local function tick(b, dt)
    b.move.forward, b.move.strafe = 0, 0
    clock.now += dt or 0.1
    return combat.Update(b, dt or 0.1, soldier, transform, {}, nil, owner)
end

for _, kind in ipairs({'automatic', 'semi', 'pistol'}) do
    reset()
    local c = {gunAutomatic = kind == 'automatic', onSidearm = kind == 'pistol', falloffEnd = 40}
    for _, key in ipairs({'attack', 'battle', 'range'}) do
        local ranges = {}
        for _, value in ipairs({0, 50, 100}) do
            set(key, value)
            ranges[#ranges + 1] = pressure.Range(c, behavior.For(1))
        end
        if key == 'range' then assert(ranges[1] < ranges[2] and ranges[2] < ranges[3])
        else assert(ranges[1] > ranges[2] and ranges[2] > ranges[3]) end
        set(key, 50)
    end
end
print('PASS preferred range is monotonic for automatic, semi/bolt and sidearm weapons')

reset()
local b = bot()
assert(tick(b) == 'hold' and b.move.forward == 0, 'default 30m fight holds')
set('attack', 100)
assert(tick(b) == 'hold' and b.move.forward > 0.9 and b.action.fire, 'attack must move through the actual fight pipeline')
set('attack', 50) set('battle', 100)
assert(tick(b) == 'hold' and b.move.forward > 0.9, 'battle must advance without a flag, including TDM')
set('battle', 0)
assert(tick(b) == 'hold' and b.move.forward == 0, 'hot apply stops an old approach')
print('PASS Combat.Update infantry approach, TDM without objectives and hot application')

reset()
b = bot()
target.position = vector.create(50, 0, 0)
b.combat.gunAutomatic, b.combat.falloffEnd = false, 0
set('range', 100) tick(b) assert(b.move.forward == 0)
set('range', 0) tick(b) assert(b.move.forward > 0.9)
target.position = vector.create(30, 0, 0)
print('PASS range controls actual semi/bolt approach with no hard firing cutoff')

reset() set('attack', 100) set('battle', 100)
b = bot() straight = false
local before = requests
for _ = 1, 20 do tick(b, 0.1) assert(b.move.forward == 0) end
assert(requests - before <= 1, 'pending paths must not flood the queue')
straight = true blocked = true tick(b) assert(b.move.forward == 0)
blocked = false
loadModule('Bounds').IsOutside = yes tick(b) assert(b.move.forward == 0)
loadModule('Bounds').IsOutside = no
b = bot()
loadModule('Water').IsDeep = yes tick(b) assert(b.move.forward == 0)
loadModule('Water').IsDeep = no
tick(b, 2.1) assert(b.move.forward > 0.9)
local held = 0
for _ = 1, 8 do tick(b, 1) held += b.move.forward == 0 and 1 or 0 end
assert(held >= 2, 'no progress must back off')
print('PASS pending/failed navigation, combat bounds, deep water and no-progress backoff')

b = bot()
soldier.health = 30 tick(b) assert(b.move.forward == 0)
soldier.health = 100
b.combat.suppression = 1 tick(b) assert(b.move.forward == 0)
b.combat.suppression = 0
b.cover.active, b.cover.spot, b.cover.stay, b.cover.peek = true, origin, 2, 2
b.cover.forFight = true tick(b) assert(b.move.forward > 0.9 and not b.cover.active)
b.cover.active, b.cover.spot, b.cover.stay, b.cover.peek = true, origin, 2, 2
soldier.health = 35 tick(b) assert(b.move.forward == 0 and b.cover.active)
soldier.health = 100
print('PASS attack leaves healthy cover while preserving hurt and suppressed holds')

b = bot()
point = { position = origin, team = 1 }
b.objective.flag.key, b.objective.defenderRole = 'A', true
set('defense', 100)
target.position = vector.create(100, 0, 0)
tick(b) assert(b.move.forward == 0, 'defenders must remain within duty radius')
point.team, b.objective.defenderRole = 2, false
loadModule('Points').IsInside = yes
set('focus', 50)
tick(b) assert(b.move.forward == 0, 'capture commitment must keep an occupying bot inside the radius')
loadModule('Points').IsInside = no
point = nil
b.objective.escort = { around = origin }
tick(b) assert(b.move.forward == 0, 'escort leash must survive pressure')
b.objective.escort = nil
owner.commit = yes
local mode, why = tick(b)
assert(mode == 'owned' and why == 'objective commit')
owner.commit = no owner.reviveUnderFire = yes
mode, why = tick(b) assert(mode == 'owned' and why == 'revive under fire')
owner.reviveUnderFire = no
target.position = vector.create(30, 0, 0)
print('PASS defensive duty, squad escort, revive and objective interaction priorities')

b = bot() b.order.kind = 'stop'
b.combat.closingIn = true
assert(tick(b) == 'hold' and b.move.forward == 0 and b.move.strafe == 0 and b.action.fire)
seen = false b.combat.lastSeenTimer, b.combat.lastSeen = 3, target.position
tick(b) assert(b.move.forward == 0)
seen = true
print('PASS stop order prevents range closing, strafing and last-seen pursuit while allowing fire')

local spawner = loadModule('BotSpawner')
for _, chance in ipairs({0, 0.5, 1}) do
    set('spawn', chance)
    local counts = {}
    for _, cohesion in ipairs({0, 50, 100}) do
        set('squad', cohesion)
        math.randomseed(20261224)
        local n = 0
        for _ = 1, 2000 do n += spawner.ShouldTrySquadSpawn(b, true) and 1 or 0 end
        table.insert(counts, n)
    end
    assert(counts[1] == counts[2] and counts[2] == counts[3])
    if chance == 0 then assert(counts[1] == 0)
    elseif chance == 1 then assert(counts[1] == 2000)
    else assert(counts[1] > 900 and counts[1] < 1100) end
    assert(not spawner.ShouldTrySquadSpawn(b, false))
end
print('PASS exact 0/50/100 percent ordinary squad-deploy attempts with all cohesion extremes')

-- Follow the result through Bot.Update, including an AT navigation result that bypasses the ordinary fight.
reset() set('order', 'stop')
local brain = loadModule('Bot')
local objectives = loadModule('Objectives')
objectives.IsHoldingInteract, objectives.Think, objectives.Commit = no, noop, no
objectives.Move, objectives.Hunt = no, no
local perf = loadModule('Perf') perf.Start, perf.Stop = function() return 0 end, noop
local bounds = loadModule('Bounds') bounds.IsOutsideOnFoot, bounds.Update = no, noop
bounds.SteerBack = function(unit) unit.move.forward = 1 end
loadModule('Water').Sample = noop
loadModule('Steering').DoorStep = noop
melee.Busy, melee.ApplyInputLock, melee.Clear = no, noop, noop
local navigator = loadModule('Navigator')
navigator.NavigateTo = function(unit) unit.move.forward, unit.move.strafe = 1, 0.5 end
navigator.Reset = noop
loadModule('Supplies').SeekAmmo = no
loadModule('Supplies').Update = no
local function brainBot()
    local unit = bot()
    setmetatable(unit, brain)
    unit.order.kind, unit.lifeTime, unit.vehicleRoll = 'stop', 0, 0.8
    unit.vehicleChance = behavior.For(1).vehicleChance
    unit.ApplyInput, unit.ApplySeparation, unit.UpdateFall, unit.NoteIdle, unit.ApplyPose = noop, noop, noop, noop, noop
    unit.grenades.timer = 0
    return unit
end
local anti = loadModule('AntiTank')
anti.Update = function() return 'navigate', target.position, true end
b = brainBot()
b:Update(0.1, soldier, {})
assert(b.move.forward == 0 and b.move.strafe == 0, 'AT navigation cannot override an on-foot stop')
bounds.IsOutsideOnFoot = yes
b:Update(0.1, soldier, {}) assert(b.move.forward == 1, 'stop must retain combat-area escape')
bounds.IsOutsideOnFoot = no anti.Update = noop
print('PASS Bot.Update final movement priority and combat-area escape exception')

set('order', 'objective') set('vehicle', 100)
b = brainBot() b.order.kind = 'objective'
b.vehicleChance, b.wantsVehicle, b.drive = behavior.For(1).vehicleChance, true, {phase = 'walking'}
local driving = loadModule('Driving')
driving.Forget = function(unit) unit.drive = nil end
driving.Consider = no
set('vehicle', 0)
b:Update(0.1, soldier, {})
assert(not b.drive and not b.wantsVehicle, 'existing vehicle approach must respond to a lowered preference')
print('PASS vehicle slider cancels an unwanted current walk without rerolling temperament')
