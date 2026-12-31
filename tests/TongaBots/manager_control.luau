local no = function() end
local function makeManager(team1Humans, team2Humans, source, mode)
    local config = assert(loadstring(sources.Config, "Config"))()
    config.SummaryPeriod = math.huge
    local clock = { now = 0, TickRate = function() return 30 end }
    function clock.Advance(dt) clock.now += dt end
    local players, nextId = {}, 0
    local gameMode = mode or "Conquest0"
    local preRoundEnabled = true
    local function addHuman(team)
        nextId += 1
        table.insert(players, { id = nextId, name = "Human-" .. nextId, teamId = team, squadId = 0,
            onlineId = nextId, isValid = true, soldier = {} })
        local p = players[#players]
        function p:SetTeam(id) self.teamId, self.squadId = id, 0 end
        function p:SetSquad(id) self.squadId = id end
        function p:SetSquadLeader(value) self.isSquadLeader = value end
        return players[#players]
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
        CreatePlayer = function(_, name, team, squad)
            nextId += 1
            local player = { id = nextId, name = name, teamId = team, squadId = squad or 0, onlineId = 0, isValid = true }
            function player:SetTeam(id) self.teamId, self.squadId = id, 0 end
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
        Behavior = { For = function() return { respawn = config.RespawnDelay, giveup = config.GiveUpSeconds } end },
        Clock = clock,
        Perf = { Start = no, Stop = no, Reset = no },
        Governor = { Load = function() return 0 end, FarThinkEvery = function() return 1 end, Update = no, Reset = no },
        Perception = { Snapshot = function() return {} end, Find = no, Downed = no },
        Heat = { Update = no, Reset = no }, NavMapExport = { Update = no, Reset = no },
        LocalNav = { UpdateAliveGrid = no }, ShotTracer = { Update = no, Reset = no },
        Log = { Warn = no, Limited = no, Notice = no, Info = no, ResetLimits = no },
        Stats = { Add = no, Reset = no },
        PlaneRecorder = { Reset = no }, AntiTank = { Reset = no },
        BotSpawner = { Spawn = function() return false end, PrepareDakarKit = no },
        Mcoms = { Teams = function() return 1 end },
        Bot = { new = function(player)
            return { player = player, name = player.name, move = {}, Soldier = function() return {} end,
                Update = no, ResetLife = no, IsCalm = no, ForgetLevel = no, IsHoldingFire = no, ReleaseInput = no,
                IsValid = function(self) return self.player.isValid end }
        end },
        BotNames = { Generate = function() botNames += 1; return "Bot-" .. botNames end },
        GameMode = { IsFinalStand = function() return false end },
        Navigator = { Reset = no }, Objectives = { StopPushing = no, BeginTick = no }, Revive = { Reset = no, Assign = no },
        Driving = { Forget = no }, Flying = { Forget = no }, TankDeploys = { Forget = no },
    }
    local host = setmetatable({
        Config = config,
        os = { clock = function() return clock.now end },
        Game = { GetGameMode = function() return gameMode end },
        PlayerManager = playerManager,
        NavMesh = { IsAvailable = no, GetWaterSurface = no }, RaycastManager = { RaycastHits = no },
        File = { Read = function(_, name)
            if name == "tpv-firestorm-preround.txt" and gameMode:match("^Dakar") then
                if type(preRoundEnabled) == "string" then return preRoundEnabled end
                return "TPV1 " .. gameMode .. " " .. (preRoundEnabled and "1" or "0") .. "\n"
            end
            return nil
        end },
        require = function(path)
            if path == "../Shared/Config" then return config end
            local module = path:match("([^/]+)$")
            return stubs[module] or {}
        end,
    }, { __index = getfenv() })
    stubs.FirestormResources = setfenv(assert(loadstring(sources.FirestormResources, "FirestormResources")), host)()
    stubs.FirestormRound = setfenv(assert(loadstring(sources.FirestormRound, "FirestormRound")), host)()
    stubs.Firestorm = setfenv(assert(loadstring(sources.Firestorm, "Firestorm")), host)()
    local botManager = setfenv(assert(loadstring(source or sources["BotManager"], "BotManager")), host)()
    return botManager, playerManager, addHuman, config, stubs, clock,
        function(value) gameMode = value end, function(value) preRoundEnabled = value end
end

local function settle(manager, players, first, second)
    for _ = 1, 96 do manager.OnEngineUpdate(0.25) end
    local a, b = #players:GetPlayersByTeam(1), #players:GetPlayersByTeam(2)
    assert(a == first and b == second, string.format("expected %d/%d after maintenance, got %d/%d", first, second, a, b))
    assert(manager.QueuedAddCount() == 0)
end


local function checkDakar(m, pm, mode, count)
    for _ = 1, 96 do m.OnEngineUpdate(0.25) end
    local groups, cap = {}, ({ DakarSolo0=1, DakarDuo0=2, DakarSquad0=4 })[mode]
    assert(#pm:GetPlayers() == count and m.QueuedAddCount() == 0)
    local total = 0
    for _, p in ipairs(pm:GetPlayers()) do
        assert(p.teamId >= 1 and p.teamId <= 64 and p.squadId > 0)
        if not groups[p.teamId] then
            groups[p.teamId] = { n=0, leaders=0, squad=p.squadId }
            total += 1
        end
        local team = groups[p.teamId]
        assert(team.squad == p.squadId, "different parties shared a damage team")
        team.n += 1
        if p.isSquadLeader then team.leaders += 1 end
        assert(team.n <= cap, mode .. " team overflow")
    end
    for _, team in pairs(groups) do assert(team.leaders == 1) end
    return total
end

local function runAutomatic(source)
    math.randomseed(2026)
    local manager, players, addHuman, config = makeManager(1, 1, source)
    config.AutoBotCount, config.AutoBotDelay = 12, 0
    manager.ApplyAutoBotCount()
    local frames = {}
    for step = 1, 80 do
        if step == 30 then addHuman(1) end
        manager.OnEngineUpdate(0.25)
        if step == 29 then assert(#manager.GetBots() == 10) end
        table.insert(frames, string.format("%d/%d/%d", #players:GetPlayersByTeam(1),
            #players:GetPlayersByTeam(2), manager.QueuedAddCount()))
    end
    manager.QueueAdd(2, 2)
    manager.RaiseTarget(#manager.GetBots() + manager.QueuedAddCount(), 2)
    for step = 1, 40 do
        manager.OnEngineUpdate(0.25)
        table.insert(frames, string.format("%d/%d/%d", #players:GetPlayersByTeam(1),
            #players:GetPlayersByTeam(2), manager.QueuedAddCount()))
    end
    return table.concat(frames, ",")
end
runAutomatic()
print("PASS 120 automatic refill and human-join control ticks")

for _, mode in ipairs({ "DakarSquad0", "DakarDuo0", "DakarSolo0" }) do
    local firestorm, firestormPlayers, firestormAddHuman, firestormConfig = makeManager(2, 1, nil, mode)
    firestormConfig.AutoBotCount, firestormConfig.AutoBotDelay, firestormConfig.BotsMakeRoomForHumans = 99, 0, false
    firestorm.ApplyAutoBotCount()
    firestorm.OnLevelLoaded()
    assert(checkDakar(firestorm, firestormPlayers, mode, 60) == 60 / ({DakarSolo0=1,DakarDuo0=2,DakarSquad0=4})[mode])
    assert(#firestormPlayers:GetPlayers() == 60, mode .. " did not maintain 60 total players")
    firestormAddHuman(1)
    checkDakar(firestorm, firestormPlayers, mode, 60)
    assert(#firestormPlayers:GetPlayers() == 60, mode .. " did not make room for an arriving human")
end
print("PASS Firestorm automatic population targets 60 total players across all runtime variants")

for _, firestormMode in ipairs({ "DakarSquad0", "DakarDuo0", "DakarSolo0" }) do
    local firestormOverflow, overflowPlayers, overflowAddHuman, overflowConfig, _, _, setOverflowMode =
        makeManager(2, 2, nil, "Conquest0")
    assert(firestormOverflow.Add(30, 1) == 30 and firestormOverflow.Add(30, 2) == 30)
    assert(#overflowPlayers:GetPlayers() == 64, "overflow fixture did not start with 64 players")
    setOverflowMode(firestormMode)
    overflowConfig.AutoBotCount, overflowConfig.AutoBotDelay, overflowConfig.BotsMakeRoomForHumans = 99, 0, false
    firestormOverflow.OnLevelLoaded()
    assert(#overflowPlayers:GetPlayers() == 60, firestormMode .. " level load did not remove excess bots")
    checkDakar(firestormOverflow, overflowPlayers, firestormMode, 60)
    assert(#firestormOverflow.GetBots() == 56, firestormMode .. " should retain 56 bots with four humans")
    assert(firestormOverflow.Add(1, 1) == 0, firestormMode .. " allowed a bot past the total player cap")
    overflowAddHuman(1)
    checkDakar(firestormOverflow, overflowPlayers, firestormMode, 60)
    assert(#overflowPlayers:GetPlayers() == 60, firestormMode .. " exceeded 60 after another human joined")
end
print("PASS Firestorm transitions from 64 players and enforces independent 1/2/4-player teams")

for _, firestormMode in ipairs({ "DakarSolo0", "DakarDuo0", "DakarSquad0" }) do
    local m, pm, addHuman, config, stubs, clock, changeMode, policy = makeManager(0, 0, nil, firestormMode)
    local calls, requested, lastLog = 0, nil, nil
    stubs.Log.Notice = function(line) lastLog = line end
    function pm:SyncFirestormPreRound(flag)
        calls += 1
        requested = flag
        local n = flag == 1 and #m.GetBots() or 0
        return flag == 1 and 1 or 2, n + 1, n, 60, n == 59 and 1 or 0
    end
    local human = addHuman(1)
    human.soldier = nil
    m.OnPlayerCreated(human)
    m.OnClientLoaded(human)
    m.OnLevelLoaded()
    assert(#m.GetBots() == 0, "no synchronous burst during creation or loading")
    m.OnPreRoundUpdate()
    assert(calls == 1 and requested == 1 and lastLog:find("countdown=0", 1, true))
    m.OnPreRoundUpdate()
    assert(calls == 1, "native discovery should be throttled")
    m.OnEngineUpdate(0.25)
    assert(#m.GetBots() == 1, "only one paced slot per update")
    checkDakar(m, pm, firestormMode, 60)
    m.OnPreRoundUpdate()
    assert(calls == 2 and lastLog:find("valid=60/60, bots=59, countdown=1", 1, true))
    m.StopAutoBots()
    m.RemoveAll()
    clock.Advance(1)
    m.OnPreRoundUpdate()
    m.OnEngineUpdate(1)
    assert(#m.GetBots() == 0, "pre-round updates must not override kickall")
    human.isSpawnAllowed = true
    for _, invalid in ipairs({false, "TPV1 Conquest0 1", "TPV1 " .. firestormMode .. " 2", ""}) do
        policy(invalid)
        clock.Advance(1)
        m.OnPreRoundUpdate()
        assert(requested == 0, "invalid policy must revoke warmup credit")
    end
    m.QueueAdd(1)
    m.OnEngineUpdate(1)
    m.OnPreRoundUpdate()
    assert(#m.GetBots() == 1 and requested == 0 and lastLog:find("bots=0", 1, true),
        "manual and spawn-allowed players must follow the same room policy")
    local before = calls
    changeMode("Conquest0")
    clock.Advance(1)
    m.OnPreRoundUpdate()
    assert(calls == before, "normal modes must never call the native Dakar method")
end
print("PASS Dakar server roster, countdown readback, revocation, kickall and mode isolation")
local legacy, legacyManager, _, _, legacyStubs = makeManager(1, 0, nil, "DakarSolo0")
local legacyLog
legacyStubs.Log.Notice = function(line) legacyLog = line end
legacy.OnLevelLoaded()
legacy.OnPreRoundUpdate()
assert(legacyLog:find("runtime method unavailable", 1, true))
print("PASS legacy runtime produces an explicit diagnostic without simulating a timer")

local delayed, delayedPlayers, delayedAddHuman, delayedConfig, _, _, _, setDelayedPolicy =
    makeManager(0, 0, nil, "DakarSolo0")
delayedConfig.MaxBots, delayedConfig.AutoBotDelay = 4, 0
delayedAddHuman(1)
setDelayedPolicy(false)
delayed.OnLevelLoaded()
for _ = 1, 24 do delayed.OnEngineUpdate(0.25) end
assert(#delayed.GetBots() == 0, "unchecked Firestorm pre-round policy must keep Bots out of the native roster")
local delayedHuman = delayedPlayers:GetPlayersByTeam(1)[1]
delayedHuman.isSpawnAllowed = true
checkDakar(delayed, delayedPlayers, "DakarSolo0", 4)
assert(#delayed.GetBots() == 3, "unchecked Firestorm policy may fill only after a human can deploy")
print("PASS unchecked Firestorm policy defers Bot creation until human deployment")

do
    local m, pm, add, config, st, clock, change = makeManager(0, 0, nil, "DakarDuo0")
    local a, b, c = add(1), add(1), add(1)
    a.squadId, b.squadId, c.squadId = 3, 4, 3
    m.OnLevelLoaded()
    m.OnEngineUpdate(1/60)
    assert(a.teamId == c.teamId and a.teamId ~= b.teamId)
    assert(a.squadId == 3 and c.squadId == 3 and b.squadId == 4)
    checkDakar(m, pm, "DakarDuo0", 60)
    assert(m.RemoveCount(8, 0) == 8)
    checkDakar(m, pm, "DakarDuo0", 52)
    assert(m.QueueManualAdd(20, 1) == 8)
    checkDakar(m, pm, "DakarDuo0", 60)
    change("Conquest0")
    config.AutoBotCount = 0
    m.OnLevelLoaded()
    for _, bot in ipairs(m.GetBots()) do assert(bot.player.teamId <= 2) end
    print("PASS human party splits, automatic and manual team caps, high team removal and mode rotation")
end

for _, hz in ipairs({30, 60}) do
    local m, pm, add, config, st, clock = makeManager(0, 0, nil, "DakarSolo0")
    local human = add(1)
    human.soldier, human.isSpawnAllowed = nil, true
    local active, spawned, thoughts, regular = true, {}, 0, 0
    st.Clock.TickRate = function() return hz end
    st.Governor.Load = function() return 0 end
    local botNew = st.Bot.new
    st.Bot.new = function(player)
        local bot = botNew(player)
        player.isSpawnAllowed = true
        bot.Soldier = function() return player.soldier end
        bot.Update = function(_, _, _, _, warm)
            if warm then thoughts += 1 else regular += 1 end
        end
        return bot
    end
    local preparations = 0
    st.BotSpawner.PrepareDakarKit = function(bots, now)
        assert(m.InHangar() and now == clock.now and not st.Firestorm.CanDeploy(now))
        if #bots > 0 then preparations += 1 end
    end
    st.BotSpawner.Spawn = function(bot)
        table.insert(spawned, clock.now)
        bot.player.soldier = { isAlive = true }
        return true
    end
    function pm:SyncFirestormPreRound()
        if not active then return 0, 0, 0, 0, 0 end
        return 1, #m.GetBots()+1, #m.GetBots(), 2, 1, 1, 60, 30, 171, 0
    end
    m.OnLevelLoaded()
    local function simulate(seconds)
        for _ = 1, math.floor(seconds * hz) do
            m.OnPreRoundUpdate()
            m.OnEngineUpdate(1/hz)
        end
    end
    simulate(15)
    assert(#m.GetBots() == 59 and #spawned == 0 and m.InHangar() and preparations > 0)
    human.soldier = {isAlive=true}
    simulate(1.5)
    assert(#spawned == 0)
    simulate(24)
    assert(#spawned == 59)
    for i = 2, #spawned do assert(spawned[i] - spawned[i-1] >= 1/3 - 1e-6) end
    thoughts = 0
    simulate(1)
    assert(thoughts == 59 * 6 and regular == 0)
    active = false
    simulate(1)
    assert(not m.InHangar())
    regular = 0
    simulate(1)
    assert(regular == 0 and m.InTransit())
    local snapshots = 0
    st.Perception.Snapshot = function() snapshots += 1 return {} end
    for _, bot in ipairs(m.GetBots()) do
        bot.player.inVehicle = true
        bot.player.vehicle = {uniqueId=42, isValid=true, controllableType="VEH_Airplane_ParaSpawn"}
    end
    simulate(1)
    assert(regular == 0 and snapshots == 0 and not st.FirestormRound.NeedsPlanes())
    for _, bot in ipairs(m.GetBots()) do bot.player.inVehicle = false end
    simulate(1)
    regular = 0
    simulate(1)
    assert(regular == 59 * 10 and snapshots == 0)
    -- A stationary airborne sample alone cannot establish contact. Feed
    -- all participants the same descending sequence and sampled ground.
    for i=1,12 do
        clock.now += 0.3
        for _, bot in ipairs(m.GetBots()) do
            bot.dakar.floor = 0
            local height = math.max(0, 12-i*3)
            st.FirestormRound.Air(bot, {trans=vector.create(0,height,0)},clock.now,0.3,{Face=no},0)
            if height > 0 then assert(bot.dakar.state ~= "Alive") end
        end
    end
    for _, bot in ipairs(m.GetBots()) do assert(bot.dakar.state == "Alive") end
    regular = 0
    simulate(1)
    assert(not m.InTransit() and regular == 59 * 30 and snapshots >= 30 and snapshots <= 31, regular .. "/" .. snapshots)
    st.Firestorm.SetWarmup(true)
    assert(not st.Firestorm.CanDeploy(0) and st.Firestorm.CanDeploy(1.5))
    st.Firestorm.NoteSpawn(1.5, .025, 0)
    assert(not st.Firestorm.CanDeploy(2.4) and st.Firestorm.CanDeploy(2.5))
    print("PASS", hz, "Hz, hangar grace, 3/s, cost backoff, seated suppression, air 10 Hz, ground 30 Hz")
end

local manager, players = makeManager(0, 0)
assert(manager.Add(6, 1) == 6 and manager.Add(4, 2) == 4)
local removed, first, second = manager.RemoveCount(3, 0)
assert(removed == 3 and first == 3 and second == 0)
removed, first, second = manager.RemoveCount(9, 2)
assert(removed == 4 and first == 0 and second == 4)
assert(#players:GetPlayersByTeam(1) == 3 and #players:GetPlayersByTeam(2) == 0)
local one = manager.GetBots()[1]
assert(manager.RemoveById(one.player.id) and not manager.RemoveById(-1))
print("PASS manual count and ID removal only target Bot players")
manager, players = makeManager(0, 0)
local config
manager, players, _, config = makeManager(0, 0)
config.AutoBotCount, config.AutoBotDelay, config.AutoBotsWaitForHuman = 8, 0, false
manager.ApplyAutoBotCount()
settle(manager, players, 4, 4)
assert(manager.RemoveCount(2, 1) == 2)
settle(manager, players, 2, 4)
assert(manager.QueueManualAdd(3, 1) == 3)
settle(manager, players, 5, 4)
local gone = manager.GetBots()[1]
players:DeletePlayer(gone.player)
settle(manager, players, 5, 4)
print("PASS manual removal lowers targets, manual addition raises them and disconnected Bots refill to the new target")

local function manualBeforeFill()
    local manager, players, _, config = makeManager(0, 0)
    config.AutoBotCount, config.AutoBotDelay, config.AutoBotsWaitForHuman = 20, 0, false
    manager.ApplyAutoBotCount()
    for _ = 1, 4 do manager.OnEngineUpdate(0.25) end
    assert(#manager.GetBots() == 4)
    assert(manager.QueueManualAdd(2, 2) == 2)
    settle(manager, players, 2, 4)
    assert(manager.RemoveCount(99, 1) == 2)
    settle(manager, players, 0, 4)
    assert(manager.RemoveCount(99, 0) == 4)
    settle(manager, players, 0, 0)
    config.MaxBots = 3
    assert(manager.QueueManualAdd(5, nil) == 3)
    assert(manager.QueueManualAdd(1, 1) == 0)
    settle(manager, players, 2, 1)
end
manualBeforeFill()
print("PASS manual controls replace unfinished initial fill, preserve asymmetry, reach zero and respect MaxBots")

local function manualHumansAndLevelReset()
    local manager, players, addHuman, config, stubs = makeManager(0, 0)
    config.AutoBotsWaitForHuman = false
    assert(manager.QueueManualAdd(4, 1) == 4)
    settle(manager, players, 4, 0)
    local human = addHuman(1)
    settle(manager, players, 4, 0)
    assert(#manager.GetBots() == 3)
    players:DeletePlayer(human)
    settle(manager, players, 4, 0)
    assert(#manager.GetBots() == 4)
    for _, bot in ipairs(manager.GetBots()) do bot.ForgetLevel = no end
    for _, name in ipairs({"Heat", "NavMapExport", "Governor", "Perf", "ShotTracer"}) do stubs[name].Reset = no end
    stubs.Log.ResetLimits = no
    stubs.AntiTank, stubs.PlaneRecorder = { Reset = no }, { Reset = no }
    config.AutoBotCount, config.AutoBotDelay = 8, 0
    manager.OnLevelLoaded()
    settle(manager, players, 4, 4)
end
manualHumansAndLevelReset()
print("PASS manual targets retain human room-making and reset to upstream configuration on the next level")

local function giveUpTime(airborne, finalStand, team, seconds)
    local manager, players, _, config, stubs, clock = makeManager(0, 0)
    config.GiveUpSeconds = seconds
    stubs.GameMode.IsAirborne = function() return airborne end
    stubs.GameMode.IsFinalStand = function() return finalStand end
    stubs.Mcoms.Teams = function() return 1 end
    stubs.Revive.IsIncoming = function() return false end
    stubs.LocalNav.NoteDangerSpot = no
    assert(manager.Add(1, team) == 1)
    manager.OnEngineUpdate(0.25)
    local bot, gaveUpAt = manager.GetBots()[1], nil
    bot.Soldier = function() return nil end
    bot.IsHoldingFire = function() return false end
    bot.ReleaseInput = function(self) self.inputReleased = true end
    bot.player.soldier = { GiveUp = function() gaveUpAt = gaveUpAt or clock.now - 0.25; return true end }
    for _ = 1, 120 do manager.OnEngineUpdate(0.25) end
    return gaveUpAt
end
assert(giveUpTime(false, false, 1, 15) == 15)
assert(giveUpTime(true, false, 2, 1) == 25)
assert(giveUpTime(true, false, 1, 1) == 1)
assert(giveUpTime(false, true, 1, 1) == nil)
print("PASS original 25-second Airborne defender and Final Stand give-up overrides")

do
    local m, pm, add, config, st, clock, change = makeManager(1,0,nil,"DakarDuo0")
    local warm = true
    function pm:SyncFirestormPreRound() return warm and 1 or 0, 2, 1, 2, 1 end
    config.AutoBotCount = 3
    st.BotSpawner.Spawn = function() error("formal spawn must not reach the generic spawn pipeline") end
    m.OnLevelLoaded()
    m.OnPreRoundUpdate()
    assert(m.Add(1)==1)
    local bot = m.GetBots()[1]
    function bot:Soldier() return self.player.soldier end
    bot.player.soldier = {isAlive=true}
    clock.now = 1
    m.OnPreRoundUpdate()
    warm = false
    clock.now = 2
    m.QueueAdd(2)
    m.OnPreRoundUpdate()
    bot.player.soldier = nil
    for i=1,80 do m.OnEngineUpdate(0.25) end
    assert(#m.GetBots()==1 and m.QueuedAddCount()==0 and bot.dakar.state=="Waiting")
    assert(m.Add(5)==0 and m.QueueManualAdd(1,0)==0)
    bot.player.soldier = {isAlive=true}
    for _=1,6 do m.OnEngineUpdate(1/30) end
    assert(bot.dakar.state=="Waiting", "late hangar soldier is not an air deployment")
    bot.player.inVehicle = true
    bot.player.vehicle = {uniqueId=2,isValid=true,controllableType="VEH_Airplane_ParaSpawn"}
    for _=1,6 do m.OnEngineUpdate(1/30) end
    assert(bot.dakar.state=="OnPlane")
    bot.player.inVehicle = false
    for _=1,6 do m.OnEngineUpdate(1/30) end
    assert(bot.dakar.state=="FreeFall")
    bot.player.soldier = nil
    for i=1,100 do m.OnEngineUpdate(0.25) end
    assert(bot.dakar.state=="Eliminated" and #m.GetBots()==1)
    assert(m.RemoveById(bot.player.id))
    for i=1,40 do m.OnEngineUpdate(0.25) end
    assert(#m.GetBots()==0)
    m.OnLevelLoaded()
    assert(m.Add(1)==1)
    change("Conquest0")
    m.OnLevelLoaded()
    assert(m.QueueManualAdd(1,1)==1)
    print("PASS real manager locks pending and manual additions, no late fallback or refill, next map reset")
end
