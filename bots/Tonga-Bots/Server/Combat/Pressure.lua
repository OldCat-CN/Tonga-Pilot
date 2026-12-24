-- Infantry approach while keeping the view on a visible enemy. Rush owns the bounded path queue and obstacle probes.
local Behavior = require('../Behavior')
local Clock = require('../Clock')
local Bounds = require('../Movement/Bounds')
local Water = require('../Movement/Water')
local BadGoals = require('../Movement/BadGoals')
local Points = require('../Objectives/Points')

local Pressure = {}
local function flat(a, b)
    return math.sqrt((a.x - b.x) ^ 2 + (a.z - b.z) ^ 2)
end

-- Every weapon has a preferred fighting distance, including single-shot guns with no hard firing cutoff.
function Pressure.Range(combat, profile)
    local base = combat.onSidearm and 18 or combat.gunAutomatic and 32 or 50
    if not combat.onSidearm and (combat.falloffEnd or 0) > 0 then
        base = math.clamp(combat.falloffEnd * 0.8, combat.gunAutomatic and 20 or 30, combat.gunAutomatic and 45 or 65)
    end
    return math.clamp(base * profile.rangeScale * (1 - 0.45 * profile.attack - 0.20 * profile.battle), 8, 100)
end

local function withinDuty(bot, goal, profile)
    local o = bot.objective
    if not o or bot.order.kind ~= 'objective' then return true end
    if o.escort then
        return flat(goal, o.escort.around) <= 24 * (1 - 0.35 * profile.squad)
    end
    local flag = o.flag
    local point = flag and flag.key and Points.Get(flag.key)
    if point then
        local radius = Points.Radius(point)
        if Points.Secured(point, bot.player.teamId) and (o.defenderRole or o.directorRole == 2) then
            return flat(goal, point.position) <= radius + 18 * (1 - 0.5 * profile.defense)
        end
        if profile.focus >= 0 and Points.IsInside(point, bot.player) then
            return flat(goal, point.position) <= radius
        end
    end
    return true
end

-- Nil means shoot from here. A fresh profile invalidates the cached goal on the next decision tick.
function Pressure.Goal(bot, combat, me, target, health, reloading, deltaTime)
    local profile = Behavior.For(me.team)
    local state = combat.pressure
    if not state or state.profile ~= profile or state.target ~= target.id then
        state = { profile = profile, target = target.id, check = 0, progressAt = Clock.now, feet = me.feet }
        combat.pressure = state
    end
    local distance = flat(me.feet, target.position)
    local preferred = Pressure.Range(combat, profile)
    local allowed = (bot.order.kind == 'objective' or bot.order.kind == 'roam') and not target.inVehicle
        and not (bot.bounds and bot.bounds.outside) and (bot.steer.water.swimTime or 0) <= 0
        and health > math.max(0.4, 0.6 + 0.25 * profile.cover) and not reloading and not bot.action.interact
        and not (bot.revive and bot.revive.started)
        and combat.suppression < 0.60 - 0.12 * profile.cover + 0.10 * profile.attack
        and math.abs(target.position.y - me.feet.y) < 6
        and distance > preferred + (state.active and 0 or 2)
    if not allowed then
        state.active, state.goal, state.check = false, nil, 0
        state.feet, state.progressAt = me.feet, Clock.now
        return nil
    end
    if state.blockedUntil and Clock.now < state.blockedUntil then return nil end
    if state.goal and (Bounds.IsOutside(state.goal, me.team) or BadGoals.TargetUnreachable(bot, state.goal)
        or not withinDuty(bot, state.goal, profile)) then
        state.goal, state.active, state.check = nil, false, 0
        return nil
    end
    if not state.active or flat(me.feet, state.feet) > 1 then
        state.feet, state.progressAt = me.feet, Clock.now
    elseif state.active and Clock.now - state.progressAt > 6 then
        state.active, state.goal, state.check = false, nil, 0
        state.blockedUntil, state.progressAt = Clock.now + 4, Clock.now
        return nil
    end
    state.check -= deltaTime
    if state.check <= 0 then
        state.check = 2.0
        local fraction = math.clamp((distance - preferred + 1) / distance, 0, 1)
        local raw = me.feet + (target.position - me.feet) * fraction
        local goal = NavMesh:Snap(raw + vector.create(0, 1, 0))
        if not goal or math.abs(goal.y - raw.y) > 3 or flat(goal, raw) > 5
            or Bounds.IsOutside(goal, me.team) or Water.IsDeep(goal)
            or BadGoals.TargetUnreachable(bot, goal) or not withinDuty(bot, goal, profile) then
            state.goal, state.active = nil, false
            return nil
        end
        state.goal = goal
    end
    if not state.goal then return nil end
    -- Healthy attackers can leave a completed fighting peek. Hurt, suppressed and reloading bots keep their cover.
    if bot.cover.active then
        local safe = health >= 0.65 + 0.20 * math.max(profile.cover, 0) and combat.suppression < 0.25
        local eager = math.max(profile.attack, profile.battle)
        if not safe or eager <= 0 or bot.cover.stay < 3 - 2 * eager then return nil end
        bot.cover.active, bot.cover.cooldown = false, 3
    end
    state.active = true
    return state.goal
end

return Pressure
