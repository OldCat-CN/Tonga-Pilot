-- Actual integrated modules, with a fresh module environment per plugin reload.
local files, failSave, failReceipt = {}, false, false
local function boot()
    local modules, subscriptions = { Log = { Notice = function() end, Warn = function() end } }, {}
    local host = setmetatable({
        File = {
            Read = function(_, name) return files[name] end,
            Write = function(_, name, data)
                if name == "settings.txt" and failSave then error("save failed") end
                if name == "tpv-active-session.txt" and failReceipt then error("receipt failed") end
                files[name] = data
            end,
            Delete = function(_, name)
                if name == "settings.txt" and failSave then error("delete failed") end
                files[name] = nil
            end,
        },
        Events = { Subscribe = function(_, name, fn) subscriptions[name] = fn end },
        UpdatePass = { UpdatePass_PreSim = 1 },
    }, { __index = getfenv() })
    function host.require(path)
        local name = path:match("([^/]+)$")
        if not modules[name] then
            modules[name] = sources[name] and setfenv(assert(loadstring(sources[name], name)), host)() or {}
        end
        return modules[name]
    end
    local config = host.require("Config")
    config.AttackPressure, config.RespawnDelay, config.GiveUpSeconds = 91, 8, 33
    config.SquadSpawnChance, config.DefaultOrder, config.MaxBots = 0.9, "roam", 40
    local commands, behavior = host.require("Commands"), host.require("Behavior")
    commands.Install({})
    local bridge = host.require("LauncherBridge")
    bridge.Install({})
    return commands, behavior, config, bridge
end
local function defaultSnapshot(behavior)
    assert(#behavior.Keys == 20)
    for _, key in ipairs(behavior.Keys) do
        local expected = behavior.Default(key)
        assert(behavior.Value("global", key) == expected, key)
        for team = 1, 2 do
            assert(behavior.Value(team, key) == expected and behavior.Override(team, key) == nil, key)
        end
    end
end
files["settings.txt"] = 'AttackPressure 80\nteam1.Marksmanship 100\nteam2.RespawnDelay 12\nMaxBots 45\n'
local commands, behavior, config, bridge = boot()
assert(behavior.For(1).attack == 0.6 and behavior.For(1).aim == 1 and behavior.For(2).respawn == 12)
assert(config.MaxBots == 45)
print("PASS absence of a launcher session preserves standalone plugin settings")

local first = "TPV1 " .. string.rep("a",32) .. "\n"
files["tpv-launch-session.txt"] = first
bridge.Update(0.25)
defaultSnapshot(behavior)
assert(config.MaxBots == 45 and files["tpv-active-session.txt"] == first)
assert(not files["settings.txt"]:find("team1.",1,true) and not files["settings.txt"]:find("team2.",1,true))
assert(files["settings.txt"]:find("MaxBots 45",1,true))
print("PASS launcher restart resets all 60 effective values, overrides and custom Config behavior while preserving unrelated settings")

behavior.Set(1,"Marksmanship",100)
behavior.Set("global","RespawnDelay",2.75)
commands.SaveBehavior()
bridge.Update(1)
assert(behavior.For(1).aim == 1 and behavior.For(2).respawn == 2.75)
commands, behavior, config, bridge = boot()
assert(behavior.For(1).aim == 1 and behavior.For(2).respawn == 2.75)
assert(config.MaxBots == 45)
print("PASS same-launcher polling and plugin reloads retain current-session changes")

local probe = string.rep("1",32)
files["tpv-request.txt"] = "TPV1 " .. probe .. " probe\n"
bridge.Update(0.25)
assert(files["tpv-response.txt"]:find(" ok\n",1,true))
local second = "TPV1 " .. string.rep("b",32) .. "\n"
files["tpv-launch-session.txt"] = second
files["tpv-request.txt"] = "TPV1 " .. string.rep("2",32) .. " apply " .. probe .. "\nall.AttackPressure=0\n"
bridge.Update(0.25)
defaultSnapshot(behavior)
assert(files["tpv-response.txt"]:find(" error",1,true))
assert(files["tpv-active-session.txt"] == second)
print("PASS restarting launcher while plugin is loaded resets before the next request and invalidates old apply credentials")

behavior.Set(2,"VehicleUtilization",100)
commands.SaveBehavior()
for _, raw in ipairs({"", "garbage", "TPV1 abc\n", "TPV1 " .. string.rep("a",33) .. "\n",
    "TPV1 " .. string.rep("z",32) .. "\n", first .. "extra\n"}) do
    files["tpv-launch-session.txt"] = raw
    bridge.Update(0.25)
    assert(behavior.For(2).vehicle == 1 and files["tpv-active-session.txt"] == second)
end
print("PASS malformed markers never reset settings")

local third = "TPV1 " .. string.rep("c",32) .. "\n"
files["tpv-launch-session.txt"] = third
failSave = true
bridge.Update(0.25)
assert(behavior.For(2).vehicle == 1 and files["tpv-active-session.txt"] == second)
failSave = false
bridge.Update(0.25)
defaultSnapshot(behavior)
assert(files["tpv-active-session.txt"] == third)
print("PASS persistence failures restore runtime values and retry without acknowledging reset")

behavior.Set(1,"DefaultOrder","stop")
commands.SaveBehavior()
local fourth = "TPV1 " .. string.rep("d",32) .. "\n"
files["tpv-launch-session.txt"] = fourth
failReceipt = true
bridge.Update(0.25)
assert(behavior.For(1).order == "stop" and files["tpv-active-session.txt"] == third)
failReceipt = false
bridge.Update(0.25)
defaultSnapshot(behavior)
assert(files["tpv-active-session.txt"] == fourth)
print("PASS failed receipt is retried and never suppresses the next reset")

-- New launcher marker exists before plugin loading: old persisted adjustments must not reach a bot tick.
behavior.Set("all","AttackPressure",0)
behavior.Set(1,"Marksmanship",100)
commands.SaveBehavior()
files["tpv-launch-session.txt"] = "TPV1 " .. string.rep("e",32) .. "\n"
commands, behavior, config, bridge = boot()
defaultSnapshot(behavior)
assert(config.MaxBots == 45)
print("PASS plugin initialization applies new-launcher defaults before simulation callbacks")
print("PASS launcher behavior lifetime scenarios")
