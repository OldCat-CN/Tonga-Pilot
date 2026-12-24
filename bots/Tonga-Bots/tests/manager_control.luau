local no = function() end
local function makeManager(team1Humans, team2Humans)
    local config = assert(loadstring(sources.Config, "Config"))()
    local clock = { now = 0, TickRate = function() return 30 end }
    function clock.Advance(dt) clock.now += dt end
    local players, nextId = {}, 0
    local function addHuman(team)
        nextId += 1
        table.insert(players, { id = nextId, name = "Human-" .. nextId, teamId = team, squadId = 0,
            onlineId = nextId, isValid = true, soldier = {} })
    end
    for _ = 1, team1Humans or 0 do addHuman(1) end
    for _ = 1, team2Humans or 0 do addHuman(2) end

    local playerManager = {
        GetPlayers = function() return players end,
        GetPlayersByTeam = function(_, team)
            local result = {}
            for _, player in ipairs(players) do
                if player.teamId == team and player.isValid then table.insert(result, player) end
            end
            return result
        end,
        CreatePlayer = function(_, name, team)
            nextId += 1
            local player = { id = nextId, name = name, teamId = team, squadId = 0, onlineId = 0, isValid = true }
            function player:SetSquad(squad) self.squadId = squad end
            function player:SetSquadLeader(leader) self.isSquadLeader = leader end
            table.insert(players, player)
            return player
        end,
        DeletePlayer = function(_, player)
            player.isValid = false
            for index = #players, 1, -1 do
                if players[index] == player then table.remove(players, index) end
            end
            return true
        end,
    }
    local botNames = 0
    local stubs = {
        Behavior = { For = function() return { respawn = 1 } end },
        Clock = clock,
        Perf = { Start = no, Stop = no },
        Governor = { FarThinkEvery = function() return 1 end, Update = no },
        Perception = { Snapshot = function() return {} end, Find = no, Downed = no },
        Heat = { Update = no }, NavMapExport = { Update = no },
        LocalNav = { UpdateAliveGrid = no }, ShotTracer = { Update = no },
        Log = { Warn = no, Limited = no, Notice = no, Info = no },
        Stats = { Add = no },
        BotSpawner = {},
        Bot = { new = function(player)
            return { player = player, name = player.name, Soldier = function() return {} end,
                Update = no, IsCalm = no,
                IsValid = function(self) return self.player.isValid end }
        end },
        BotNames = { Generate = function() botNames += 1; return "Bot-" .. botNames end },
        GameMode = { IsFinalStand = function() return false end },
        Navigator = { Reset = no }, Objectives = { StopPushing = no, BeginTick = no }, Revive = { Reset = no, Assign = no },
        Driving = { Forget = no }, Flying = { Forget = no }, TankDeploys = { Forget = no },
    }
    local host = setmetatable({
        Config = config,
        Game = { GetGameMode = function() return "Conquest0" end },
        PlayerManager = playerManager,
        require = function(path)
            if path == "../Shared/Config" then return config end
            local module = path:match("([^/]+)$")
            return stubs[module] or {}
        end,
    }, { __index = getfenv() })
    local botManager = setfenv(assert(loadstring(sources["BotManager"], "BotManager")), host)()
    return botManager, playerManager, addHuman, config, stubs, clock
end

local function settle(manager, players, first, second)
    for _ = 1, 24 do manager.OnEngineUpdate(0.25) end
    local a, b = #players:GetPlayersByTeam(1), #players:GetPlayersByTeam(2)
    assert(a == first and b == second, string.format("expected %d/%d after maintenance, got %d/%d", first, second, a, b))
    assert(manager.QueuedAddCount() == 0)
end

local manager, players = makeManager(31, 30)
assert(manager.QueueAdd(4, 2) == 2 and manager.QueuedAddCount() == 2)
assert(#players:GetPlayersByTeam(2) == 30)
assert(manager.QueueAdd(1, 2) == 0)
assert(manager.QueueAdd(3, nil) == 1 and manager.QueuedAddCount() == 3)
assert(manager.Add(2, 1) == 1 and #players:GetPlayersByTeam(1) == 32)
print("PASS queued and actual Bot creation respect the 32-player team limit")

manager, players = makeManager(0, 0)
assert(manager.Add(4, 1) == 4 and manager.Add(4, 2) == 4)
local selected = manager.GetBots()[1]
assert(selected.player.teamId == 1 and manager.RemoveById(selected.player.id))
assert(#players:GetPlayersByTeam(1) == 3 and #players:GetPlayersByTeam(2) == 4)
settle(manager, players, 3, 4)
print("PASS removing one team's Bot preserves the opposite team's maintained count")

manager, players = makeManager(0, 0)
assert(manager.Add(6, 1) == 6 and manager.Add(4, 2) == 4)
local removed, team1, team2 = manager.RemoveCount(3, 0)
assert(removed == 3 and team1 == 3 and team2 == 0)
assert(#players:GetPlayersByTeam(1) == 3 and #players:GetPlayersByTeam(2) == 4)
settle(manager, players, 3, 4)
removed, team1, team2 = manager.RemoveCount(2, 2)
assert(removed == 2 and team1 == 0 and team2 == 2)
assert(#players:GetPlayersByTeam(1) == 3 and #players:GetPlayersByTeam(2) == 2)
removed, team1, team2 = manager.RemoveCount(12, 2)
assert(removed == 2 and team1 == 0 and team2 == 2)
assert(#players:GetPlayersByTeam(1) == 3 and #players:GetPlayersByTeam(2) == 0)
settle(manager, players, 3, 0)
print("PASS counted Bot removal balances the room and respects an explicit team")

manager, players = makeManager(1, 2)
assert(manager.QueueAdd(8, 1) == 8 and manager.QueueAdd(2, 2) == 2)
settle(manager, players, 9, 4)
assert(manager.RemoveCount(2, 2) == 2)
settle(manager, players, 9, 2)
assert(manager.RemoveCount(5, 2) == 0)
assert(manager.QueueAdd(4, nil) == 4)
settle(manager, players, 9, 6)
assert(manager.RemoveCount(2, 1) == 2)
settle(manager, players, 7, 6)
assert(manager.QueueAdd(2, 2) == 2)
settle(manager, players, 7, 8)
print("PASS asymmetric manual and balanced edits persist with human players")

local addHuman, settings
manager, players, addHuman, settings = makeManager(31, 29)
settings.BotsMakeRoomForHumans = false
assert(manager.QueueAdd(4, 1) == 1)
assert(manager.QueueAdd(3, 2) == 3)
addHuman(1)
settle(manager, players, 32, 32)
assert(manager.RemoveCount(10, 1) == 0)
assert(manager.RemoveCount(10, 0) == 3)
settle(manager, players, 32, 29)
print("PASS a team filling during queued adds keeps the other team's reservations and protects humans")

manager, players, addHuman, settings = makeManager(0, 0)
settings.MaxBots = 5
assert(manager.QueueAdd(3, 1) == 3 and manager.QueueAdd(5, 2) == 2)
assert(manager.QueueAdd(1, 1) == 0)
manager.OnEngineUpdate(0.25)
assert(manager.RemoveCount(1, 1) == 1)
settle(manager, players, 2, 2)
assert(manager.RemoveCount(33, 0) == 0 and manager.RemoveCount(1, 3) == 0)
players.DeletePlayer = function() return false end
assert(manager.RemoveCount(2, 1) == 0 and #manager.GetBots() == 4)
settle(manager, players, 2, 2)
print("PASS MaxBots, interleaved operations, validation and rejected deletions")

manager, players, addHuman, settings = makeManager(1, 1)
settings.AutoBotCount, settings.AutoBotDelay = 64, 0
assert(manager.ApplyAutoBotCount() == 64)
for _ = 1, 65 do manager.OnEngineUpdate(0.25) end
settle(manager, players, 32, 32)
assert(manager.QueueAdd(1, nil) == 0)
removed, team1, team2 = manager.RemoveCount(32, 0)
assert(removed == 32 and team1 == 16 and team2 == 16)
settle(manager, players, 16, 16)
assert(manager.QueueAdd(32, 1) == 16)
settle(manager, players, 32, 16)
assert(manager.RemoveCount(32, 1) == 31)
settle(manager, players, 1, 16)
print("PASS full automatic roster, balanced 32 removals and one-team capacity with humans")

manager, players, addHuman, settings = makeManager(1, 0)
settings.AutoBotCount, settings.AutoBotDelay = 64, 0
manager.ApplyAutoBotCount()
for _ = 1, 7 do manager.OnEngineUpdate(0.25) end
assert(manager.RemoveCount(2, 2) == 2)
settle(manager, players, 4, 2)
assert(manager.QueueAdd(1, 1) == 1)
settle(manager, players, 5, 2)
print("PASS manual edits override an unfinished automatic fill for this round")

-- Exercise actual manager timing with controlled game permission and downed state.
local function timingScenario(respawn, giveup)
    local manager, _, _, config, stubs = makeManager(0, 0)
    config.AutoBotCount, config.SummaryPeriod = 0, 100000
    local profile = {respawn = respawn, giveup = giveup}
    stubs.Behavior.For = function() return profile end
    stubs.GameMode.IsAirborne = function() return true end
    stubs.Mcoms = { Teams = function() return 2 end }
    stubs.LocalNav.NoteDangerSpot = no
    stubs.Revive.IsIncoming = function() return false end
    stubs.TankDeploys.Wanted = function() return false end
    local spawned, gaveUp = 0, 0
    stubs.BotSpawner.Spawn = function() spawned += 1 return false end
    assert(manager.Add(1, 1) == 1)
    local unit = manager.GetBots()[1]
    unit.Soldier, unit.IsHoldingFire = function() return nil end, function() return false end
    unit.ReleaseInput = function(self) self.inputReleased = true end
    unit.deadTime, unit.downTime = 0, 0
    unit.player.isSpawnAllowed = true
    local body = { worldTransform = { trans = vector.create(0, 0, 0) }, GiveUp = function() gaveUp += 1 return true end }
    return manager, unit, body, stubs, profile, function() return spawned, gaveUp end
end

for _, seconds in ipairs({0, 1, 30}) do
    local manager, unit, _, _, profile, counts = timingScenario(seconds, 15)
    if seconds > 0 then
        manager.OnEngineUpdate(seconds - 0.01)
        assert(counts() == 0, 'respawn before configured delay')
    end
    manager.OnEngineUpdate(0.02)
    assert(counts() == 1, 'respawn should attempt at configured delay')
end
print('PASS actual BotManager respawn timing at 0/1/30 seconds')

for _, seconds in ipairs({0, 15, 120}) do
    local manager, unit, body, _, profile, counts = timingScenario(1, seconds)
    unit.player.soldier = body
    if seconds > 0 then
        manager.OnEngineUpdate(seconds - 0.01)
        local _, n = counts() assert(n == 0, 'gave up before configured delay')
    end
    manager.OnEngineUpdate(0.02)
    local _, n = counts() assert(n == 1, 'Airborne must honor the slider too')
end
print('PASS actual BotManager give-up timing at 0/15/120 seconds including Airborne defense')

local manager, unit, body, stubs, profile, counts = timingScenario(1, 15)
unit.player.soldier = body
stubs.Revive.IsIncoming = function() return true end
manager.OnEngineUpdate(15)
local _, n = counts() assert(n == 0)
manager.OnEngineUpdate(24.9)
_, n = counts() assert(n == 0)
manager.OnEngineUpdate(0.2)
_, n = counts() assert(n == 1, 'incoming reviver extension is bounded at 25s')
stubs.GameMode.IsFinalStand = function() return true end
manager.OnEngineUpdate(150)
_, n = counts() assert(n == 1, 'Final Stand must preserve no-voluntary-give-up rule')
print('PASS incoming reviver extension and Final Stand exception')

manager, unit, body, stubs, profile, counts = timingScenario(30, 15)
manager.OnEngineUpdate(5) assert(counts() == 0)
profile.respawn = 1
manager.OnEngineUpdate(0.1) assert(counts() == 1, 'respawn uses new live value for existing dead bot')
print('PASS timing sliders hot-apply to an existing bot')
