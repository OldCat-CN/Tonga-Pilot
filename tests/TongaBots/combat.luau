-- Actual combat, cover and asynchronous push paths. Only world APIs, perception and trigger/aim output are controlled.
local loadModule, host = boot({ BotSpawner = false, TankDeploys = {} })
local behavior, combat = loadModule('Behavior'), loadModule('Combat')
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
    b.combat.charger = false -- individual tests enable the independent Pro charger explicitly
    return b
end
local function tick(b, dt)
    b.move.forward, b.move.strafe = 0, 0
    clock.now += dt or 0.1
    return combat.Update(b, dt or 0.1, soldier, transform, {}, nil, owner)
end


reset()
for _, value in ipairs({0, 50, 100}) do
    set('attack', value)
    set('battle', value)
    local b = bot()
    b.combat.charger = false -- the independent Pro charger is covered below
    target.position = vector.create(50, 0, 0)
    b.combat.gunAutomatic = false
    assert(tick(b) == 'hold' and b.move.forward == 0 and requests == 0,
        'parameter hooks must not add an ordinary visible-enemy approach')
end
print('PASS original ordinary firefight holds for default and adjusted parameters')

reset()
local charging = bot()
charging.combat.charger = true
target.position = vector.create(50, 0, 0)
local chargeMode, chargeGoal = tick(charging)
assert(chargeMode == 'navigate' and chargeGoal and chargeGoal.x == 50,
    'Pro charger should close a visible enemy between 12 and 55 m')
print('PASS Pro charger closes to close range outside Firestorm')

reset()
local oldMode = host.Game.GetGameMode
host.Game.GetGameMode = function() return 'DakarSquad0' end
local firestormBot = bot()
firestormBot.combat.charger = true
target.position = vector.create(50, 0, 0)
assert(tick(firestormBot) == 'hold' and firestormBot.move.forward == 0,
    'Firestorm must suppress the Pro charger even when the per-life roll is true')
host.Game.GetGameMode = oldMode
print('PASS Firestorm gates the Pro charger')

reset()
local b = bot()
target.position = vector.create(30, 0, 0)
assert(tick(b) == 'hold' and b.action.fire and b.move.forward == 0)
local ownerCalled = 0
owner.reviveUnderFire = function() ownerCalled += 1 return true end
assert(tick(b) == 'owned' and ownerCalled == 1)
owner.reviveUnderFire = no
print('PASS upstream firing and revive priority remain in the real Combat.Update pipeline')
assert(sources.Pressure == nil)
print('PASS no extra infantry approach module is loaded')
