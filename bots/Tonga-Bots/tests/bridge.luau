local files, modules, subscriptions = {}, {}, {}
local writes, failSave = 0, false
local host = setmetatable({
    File = {
        Read = function(_, name) return files[name] end,
        Write = function(_, name, data)
            if name == "settings.txt" and failSave then error("fake write failure") end
            files[name] = data
            if name == "settings.txt" then writes += 1 end
        end,
        Delete = function(_, name) files[name] = nil end,
    },
    Events = { Subscribe = function(_, name, fn) subscriptions[name] = fn end },
    UpdatePass = { UpdatePass_PreSim = 1 },
}, { __index = getfenv() })
function host.require(path)
    local name = path:match("([^/]+)$")
    if not modules[name] then
        if sources[name] then
            modules[name] = setfenv(assert(loadstring(sources[name], name)), host)()
        else modules[name] = {} end
    end
    return modules[name]
end
local legacy = host.require("Config")
legacy.AttackPressure, legacy.BattleAttraction, legacy.GiveUpSeconds = nil, nil, nil
host.require("Commands").Install({})
assert(legacy.AttackPressure == 50 and legacy.BattleAttraction == 50 and legacy.GiveUpSeconds == 15)
local behavior = host.require("Behavior")
local bridge = host.require("LauncherBridge")
local liveBots = { { name = "Bot Alpha", player = { id = 17, teamId = 1, name = "Bot Alpha" },
    IsValid = function() return true end } }
local teamPlayers = { 31, 30 }
local queuedTeam, queuedCount, requestedTeam, removedId = nil, 0, nil, nil
local manager = {
    GetBots = function() return liveBots end,
    QueueAdd = function(count, team)
        requestedTeam = team
        local accepted = 0
        for _ = 1, count do
            local target = team
            if target ~= 1 and target ~= 2 then
                if teamPlayers[1] <= teamPlayers[2] and teamPlayers[1] < 32 then target = 1
                elseif teamPlayers[2] < 32 then target = 2
                elseif teamPlayers[1] < 32 then target = 1 end
            end
            if not target or teamPlayers[target] >= 32 then break end
            teamPlayers[target] += 1
            queuedCount += 1
            queuedTeam = target
            accepted += 1
        end
        return accepted
    end,
    RemoveById = function(id)
        if id ~= 17 then return false end
        removedId = id
        liveBots = {}
        teamPlayers[1] -= 1
        return true
    end,
    RemoveCount = function(count, team)
        if team == 1 then return math.min(count, 2), math.min(count, 2), 0 end
        if team == 2 then return math.min(count, 1), 0, math.min(count, 1) end
        return math.min(count, 1), 0, math.min(count, 1)
    end,
}
files["tpv-request.txt"] = "TPV1 " .. string.rep("f", 32) .. " apply old\nall.AttackPressure=0\n"
bridge.Install(manager)
assert(files["tpv-request.txt"] == nil)
local tick = subscriptions["UpdateManager:Update"]
bridge.Install(manager)
assert(subscriptions["UpdateManager:Update"] == tick)
local counter = 0
local function request(op, body)
    counter += 1
    local id = string.format("%032x", counter)
    files["tpv-request.txt"] = "TPV1 " .. id .. " " .. op .. "\n" .. (body or "")
    bridge.Update(0.25)
    assert(files["tpv-request.txt"] == nil)
    return files["tpv-response.txt"], id
end
local response, lease = request("probe")
assert(response:find("TPV1 " .. lease .. " ok", 1, true))
local lines = 0
for _ in response:gmatch("[^\n]+") do lines += 1 end
assert(lines == 61)
response = request("apply " .. lease, "team1.BattleAttraction=90\nteam1.FlankingAbility=100\n")
assert(response:find(" ok\n", 1, true))
assert(behavior.For(1).battle == 0.8 and behavior.For(1).flank == 1 and behavior.For(2).battle == 0)
assert(writes == 1 and files["settings.txt"]:find("team1.BattleAttraction 90", 1, true))
print("PASS bridge applies validated batch, refreshes profiles, persists once and reports all teams")
response = request("apply " .. lease, "all.BattleAttraction=0\n")
assert(response:find(" error", 1, true) and behavior.For(1).battle == 0.8)
for _, body in ipairs({
    "team1.BattleAttraction=20\nteam2.Unknown=40\n",
    "team3.BattleAttraction=20\n",
    "all.Marksmanship=101\n",
    "all.Marksmanship=1.5\n",
    "all.SquadSpawnChance=1.1\n",
    "all.RespawnDelay=-1\n",
    "all.DefaultOrder=unknown\n",
    "all.Marksmanship=80\nall.Marksmanship=90\n",
    "all.attack=80\n",
}) do
    _, lease = request("probe")
    response = request("apply " .. lease, body)
    assert(response:find(" error", 1, true), body)
    assert(behavior.For(1).battle == 0.8 and behavior.For(2).battle == 0 and writes == 1)
end
print("PASS bridge rejects invalid and duplicate batches without partial changes or replay")
_, lease = request("probe")
bridge.Update(6)
response = request("apply " .. lease, "all.Marksmanship=80\n")
assert(response:find(" error", 1, true))
print("PASS bridge lease expires")
_, lease = request("probe")
failSave = true
response = request("apply " .. lease, "all.Marksmanship=80\n")
failSave = false
assert(response:find(" error", 1, true) and behavior.For(1).aim == 0 and writes == 1)
print("PASS bridge rolls back runtime profile when persistence throws")
_, lease = request("probe")
response = request("apply " .. lease, "all.BattleAttraction=50\nall.DefaultOrder=objective\nall.RespawnDelay=1.5\n")
assert(response:find(" ok\n", 1, true) and behavior.Override(1, "BattleAttraction") == nil)
assert(behavior.For(1).battle == 0 and behavior.For(2).respawn == 1.5)
print("PASS bridge all scope clears team overrides")
_, lease = request("probe")
response = request("bots " .. lease, "list\n")
assert(response:find("bot|17|1|426f7420416c706861", 1, true))
_, lease = request("probe")
response = request("bots " .. lease, "add 2 2\n")
assert(response:find("added=2", 1, true) and queuedCount == 2 and queuedTeam == 2 and requestedTeam == 2)
_, lease = request("probe")
response = request("bots " .. lease, "add 2 2\n")
assert(response:find("added=0", 1, true) and teamPlayers[2] == 32 and queuedCount == 2)
_, lease = request("probe")
response = request("bots " .. lease, "add 1 0\n")
assert(response:find("added=1", 1, true) and teamPlayers[1] == 32 and queuedTeam == 1 and requestedTeam == nil)
_, lease = request("probe")
response = request("bots " .. lease, "add 1 0\n")
assert(response:find("added=0", 1, true) and teamPlayers[1] == 32 and teamPlayers[2] == 32)
_, lease = request("probe")
response = request("bots " .. lease, "remove 17\n")
assert(response:find("removed=1", 1, true) and removedId == 17 and teamPlayers[1] == 31 and teamPlayers[2] == 32)
_, lease = request("probe")
response = request("bots " .. lease, "remove 2 1\n")
assert(response:find("removed=2|2|0", 1, true))
_, lease = request("probe")
response = request("bots " .. lease, "remove 32 2\n")
assert(response:find("removed=1|0|1", 1, true))
_, lease = request("probe")
response = request("bots " .. lease, "remove 3 0\n")
assert(response:find("removed=1|0|1", 1, true))
_, lease = request("probe")
response = request("bots " .. lease, "add 999 4\n")
assert(response:find(" error", 1, true) and queuedCount == 3)
_, lease = request("probe")
response = request("bots " .. lease, "remove 1 4\n")
assert(response:find(" error", 1, true))
for _, invalid in ipairs({ "remove 0 2", "remove 33 1", "remove 2 -1", "remove 1 2 extra" }) do
    _, lease = request("probe")
    response = request("bots " .. lease, invalid .. "\n")
    assert(response:find(" error", 1, true), invalid)
end
print("PASS launcher Bot list, per-team cap, balanced add, counted removal and validation")
print("PASS launcher bridge scenarios")
