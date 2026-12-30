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
local realLive,realFire = loadModule("Weapon").Live,loadModule("Firing").Update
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
    assert(not attempt(40) and not attempt(60) and not attempt(1) and not attempt(0))
    print("PASS hangar Bot.Update never attacks allies or enemies")
end

do
    local hurt, cancelled, hookFn, warm = 0, 0, nil, true
    local get, env = boot({TankGun={Install=noop, NoteDamage=noop}, TankDeploys={},
        Perception={NoteHurt=function() hurt += 1 end}, Melee={OnDamage=noop}})
    env.Hooks = {Install=function(_, event, _, fn)
        assert(event=="Soldier:Damage")
        hookFn = fn
    end}
    get("Combat").InstallHooks(noop, function() return warm end)
    local hook = {Return=function() cancelled += 1 end}
    local victim = {player={teamId=1, id=2}, worldTransform=transform}
    local function damage(attacker)
        local info = {damage=120}
        hookFn(hook, victim, info, {giver=attacker})
        return info.damage
    end
    assert(damage({teamId=2,onlineId=0})==0 and damage({teamId=1,onlineId=1})==0)
    assert(hurt==0 and cancelled==2)
    assert(damage(nil)==120 and hurt==1)
    warm = false
    assert(damage({teamId=2,onlineId=0})==120 and hurt==2 and cancelled==2)
    print("PASS actual damage callback cancels hangar attacks only, preserves world and live damage")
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
        p.soldier = nil
        assert(not spawner.Spawn(unit,false) and not p.soldier)
        local route = {t=0.5, x=100, y=450, z=12, dx=1, dz=0}
        env.RaycastManager.RaycastHits = no
        function p:CreateSoldier(_, tf)
            assert(tf.trans.x == 100 and tf.trans.y == 444 and math.abs(tf.trans.z-12) <= 4.5)
            return {worldTransform=tf}
        end
        unit.dakar = {state="Waiting"}
        assert(spawner.DropFromFlight(unit,route) and p.soldier)
        assert(not spawner.DropFromFlight(unit,route))
        p.soldier = nil
        unit.dakar.state = "Eliminated"
        assert(not spawner.DropFromFlight(unit,route))
    end
    print("PASS hangar team spawn and anchor fallback on high team numbers")
end

do
    local moving, chute = false, false
    local get, env = boot({
        Melee={ IsLocked=no, ApplyInputLock=noop }, TankDeploys={}, Objectives={}, Driving={}, Supplies={},
        Revive={}, LocalNav={}, Steering={ Face=noop, DoorStep=noop }, Water={ IsDeep=no, Sample=noop, InWater=no },
        Combat={ Update=function() error("long pursuit must not preempt rotation") end, AfterMovement=noop },
        Navigator={Reset=noop, NavigateTo=function(bot, tf, goal, dt, sprint)
            assert(goal.x>tf.trans.x and sprint)
            bot.move.forward, moving = 1, true
        end},
        Bounds={ IsOutsideOnFoot=no, Update=noop }, Perf={ Start=noop, Stop=noop },
    })
    env.Game.GetGameMode = function() return "DakarSquad0" end
    env.NavMesh.IsAvailable = yes
    env.RaycastManager.RaycastHits = no
    env.PlayerManager.GetPlayers = function() return {} end
    env.PlayerManager.ReadFirestorm = function()
        return 3,1,30,1,0,0,10000,5000,0,1000,0,0,0,0,0,0,0,0
    end
    local actor, round = get("Bot"), get("FirestormRound")
    local unit = {lifeTime=0, name="test", player={id=9,teamId=55}, order={kind="objective"},
        steer={water={}}, combat={}, move={}, action={}, vehicleRoll=1, ApplyInput=noop, ApplyPose=noop,
        ApplySeparation=noop, NoteIdle=noop, UpdateFall=actor.UpdateFall}
    round.Reset({unit},noop)
    round.Warmup(true,{unit},clock.now)
    round.Warmup(false,{unit},clock.now)
    round.Update(clock.now,{unit},{},0)
    unit.dakar.state = "Alive"
    actor.Update(unit,1/30,soldier,{},false)
    assert(moving and unit.lastBranch=="Firestorm rotation")
    -- Walk through the boundary, including the old 18 m stopping point.
    for _,x in ipairs({399,402,419}) do
        moving, clock.now = false, clock.now+1
        round.Update(clock.now,{unit},{},0)
        actor.Update(unit,1/30,{worldTransform={trans=vector.create(x,0,0)}},{},false)
        assert(moving and unit.dakar.rotating and unit.lastBranch=="Firestorm rotation")
    end
    local resources = get("FirestormResources")
    env.EntityManager = {GetIterator=function(_,kind)
        local point = kind=="ServerCapturePointEntity" and {
            isEnabled=true,isCaptureEnabled=true,transform={trans=vector.create(150,0,0)}}
        return {Next=function()
            local p=point
            point=nil
            return p
        end}
    end}
    env.CapturePointEntity = function(e) return e end
    env.PlayerManager.ReadFirestorm = function()
        return 2,2,160,1,0,0,10000,0,0,5000,0,0,0,0,0,0,0,0
    end
    get("Combat").Update=function() return "order" end
    moving, clock.now = false, clock.now+2
    resources.Update(clock.now,0)
    round.Update(clock.now,{unit},{},0)
    actor.Update(unit,1/30,soldier,{},false)
    assert(moving and unit.dakar.seeking and unit.lastBranch=="Firestorm resource")
    print("PASS real Bot.Update switches from emergency rotation to a resource sprint")
    for i=0,40 do
        unit.move.parachute = false
        actor.UpdateFall(unit,{trans=vector.create(0,500-i,0)},1/30)
        chute = chute or unit.move.parachute
    end
    assert(chute)
    print("PASS shrinking-zone sprint priority and regular infantry fall helper")
    unit.dakar.state, unit.dakar.left, unit.dakar.checkAt = "FreeFall",clock.now,clock.now
    unit.dakar.chuteDelay = 15
    local departure=clock.now
    for i=1,154 do
        clock.now=departure+i/10
        actor.Update(unit,0.1,{worldTransform={trans=vector.create(0,500-i,0)}},{},false)
        if i<150 then assert(not unit.move.parachute and not unit.move.jump) end
    end
    assert(unit.dakar.pressed>=departure+15 and unit.dakar.pressed<departure+15.4)
    print("PASS actual Firestorm Bot.Update uses the individual 15 s canopy schedule")
end
