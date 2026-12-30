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
    target.position = vector.create(50, 0, 0)
    b.combat.gunAutomatic = false
    assert(tick(b) == 'hold' and b.move.forward == 0 and requests == 0,
        'parameter hooks must not add an ordinary visible-enemy approach')
end
print('PASS original ordinary firefight holds for default and adjusted parameters')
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

do
    local get, env = boot({Melee=false, TankDeploys={}, Combat={}, Objectives={}, Driving={}, Supplies={},
        Revive={}, LocalNav={}, Steering={ Face=noop, EnsureView=noop }})
    env.Game.GetGameMode = function() return "DakarSquad0" end
    local actor = get("Bot")
    local function attempt(team)
        local unit = {lifeTime=0, name="test", player={id=2,teamId=40}, steer={}, combat={},
            move={}, action={fire=true}, ApplyInput=noop}
        local other = {id=3, team=team, position=vector.create(1.7,0,0)}
        actor.Update(unit, 1/6, soldier, {other}, true)
        assert(not unit.action.fire)
        return unit.action.melee
    end
    assert(not attempt(40) and attempt(60) and attempt(1) and not attempt(0))
    print("PASS actual hangar Bot.Update and melee reject squadmates, accept hostile teams")
end

do
    local get, env = boot({BotSpawner=false, ServerRules={}, Loadout={Apply=noop},
        Perf={Start=os.clock, Stop=noop}, SquadLead={}})
    env.Game.GetGameMode = function() return "DakarSolo0" end
    local spawner = get("BotSpawner")
    local human = {onlineId=1, soldier={isAlive=true, worldTransform=transform}}
    env.PlayerManager.GetPlayers = function() return {human} end
    env.PlayerManager.GetSoldierSnapshot = function() return {} end
    env.SpawnEntity = function(e) return e end
    env.EntityManager = { GetIterator = function(_, kind)
        assert(kind == "ServerCharacterSpawnEntity")
        local item = {team=60, isValid=true, isEnabled=true, uniqueId=1}
        return {Next=function() local value=item; item=nil; return value end}
    end }
    spawner.SelectKit = function(unit)
        unit.kit = {KitId=1}
        unit.pendingLoadout = {summary="melee"}
        return true
    end
    for _, team in ipairs({60,59}) do
        local p = {id=team, teamId=team, name="test"}
        function p:SpawnOnSpawnPoint(point)
            assert(point.team == self.teamId)
            self.soldier = {worldTransform=transform}
            return 0
        end
        function p:CreateSoldier(_, tf)
            assert(team == 59 and tf.trans ~= origin)
            return {worldTransform=tf}
        end
        function p:SpawnSoldierAt(s) self.soldier=s; return true end
        local unit = {player=p, name="test", ResetLife=noop}
        assert(spawner.Spawn(unit,true) and p.soldier)
    end
    print("PASS hangar team spawn and anchor fallback on high team numbers")
end
