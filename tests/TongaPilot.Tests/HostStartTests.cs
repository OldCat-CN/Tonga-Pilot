using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using TongaPilot.Application.Launcher;
using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static HostSettings CreateHostStartSettings() => new()
    {
        ServerName = "Offline test",
        Level = "Levels/MP/MP_Devastation/MP_Devastation",
        Mode = "Conquest0",
        TicketCountScale = 180,
        RoundTimeLimit = 250,
        DisablePreRound = false
    };

    private static async Task HostStartOrdering()
    {
        // Both initial creation and map restart use this same Core sequence.
        foreach (var prepareLan in new[] { false, true })
        {
            var host = CreateHostStartSettings();
            var rules = ServerSettingsProfile.CreateDefault();
            rules.ExtraLines.Add("Unknown.Test 1");
            var original = rules.FormatText();
            var events = new List<string>();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var confirmed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ServerSettingsProfile? saved = null;
            var start = HostStartSequence.RunAsync(host, rules,
                profile => { saved = profile; events.Add("save"); },
                async (profile, token) =>
                {
                    events.Add("rules");
                    Check(profile.FormatText() == saved!.FormatText(), "saved and sent rules differ");
                    Check(profile.FormatRuntimeText().Contains("GameSettings."), "GameSettings mirrors missing");
                    entered.SetResult();
                    await confirmed.Task.WaitAsync(token);
                    events.Add("confirm");
                },
                (command, _) =>
                {
                    if ((string?)command["command"] == "consolecmd")
                    {
                        Check((string?)command["m_Value"] == "Game.DisablePreRound 0", "wrong pre-round command");
                        events.Add("preround");
                        return Task.CompletedTask;
                    }
                    Check((string?)command["command"] == "server", "wrong final command");
                    Check((string?)command["m_DisablePreRound"] == "0", "room pre-round request");
                    Check((string?)command["m_TicketCountScale"] == "180", "host command changed during await");
                    events.Add("server");
                    return Task.CompletedTask;
                }, prepareLan ? () => events.Add("lan") : null);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Check(events.SequenceEqual(prepareLan
                ? new[] { "save", "lan", "preround", "server", "rules" }
                : new[] { "save", "preround", "server", "rules" }), "unsafe rules execution before the server command");
            Check(rules.FormatText() == original, "input rules were mutated");
            Check(saved!.GetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey]) == 180,
                "host ticket count did not override draft");
            Check(saved.GetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.RoundTimeLimitKey]) == 250,
                "host round time did not override draft");
            Check(!saved.Values.ContainsKey("Game.DisablePreRound"), "pre-round must remain room-owned");
            host.TicketCountScale = 300;
            rules.ExtraLines.Clear();
            confirmed.SetResult();
            var result = await start.WaitAsync(TimeSpan.FromSeconds(3));
            Check(result.RulesConfirmed, "matched rules were not confirmed");
            Check(events.SequenceEqual(prepareLan
                ? new[] { "save", "lan", "preround", "server", "rules", "confirm" }
                : new[] { "save", "preround", "server", "rules", "confirm" }), "wrong host start order");
            Check(saved.ExtraLines.Contains("Unknown.Test 1"), "captured extra lines changed during await");
        }
    }

    private static async Task HostNativeRuleSnapshot()
    {
        var host = CreateHostStartSettings();
        var profile = ServerSettingsProfile.CreateDefault();
        profile.ExtraLines.Add("GameSettings.Unknown 1");
        var melee = ServerSettingsCatalog.ByKey["GameSettings.Generic_EnableMeleeWeapons"];
        var transport = ServerSettingsCatalog.ByKey["GameSettings.Vehicle_AllowTransportLand"];
        var snapshots = new List<JsonObject>();
        foreach (var enabled in new[] { false, true })
        {
            profile.SetBoolean(melee, enabled);
            profile.SetBoolean(transport, enabled);
            profile.SetBoolean(ServerSettingsCatalog.ByKey["GameSettings.Vehicle_AllowTransportSea"], !enabled);
            profile.SetBoolean(ServerSettingsCatalog.ByKey["GameSettings.EnableHUD"], enabled);
            await HostStartSequence.RunAsync(host, profile, _ => { }, (_, _) => Task.CompletedTask,
                (command, _) =>
                {
                    if ((string?)command["command"] == "consolecmd")
                        return Task.CompletedTask;
                    var rules = (JsonObject)command["m_TPRulesV1"]!;
                    snapshots.Add(rules);
                    Check(rules.Count == 49 && !rules.ContainsKey("GameSettings.Unknown"), "invalid host setting set");
                    var flag = enabled ? "1" : "0";
                    Check((string?)rules["GameSettings.Generic_EnableMeleeWeapons"] == flag &&
                          (string?)rules["GameSettings.EnableHUD"] == flag, "wrong polarity");
                    Check((string?)rules["GameSettings.Vehicle_AllowTransportLand"] == flag &&
                          (string?)rules["GameSettings.Vehicle_AllowTransportSea"] == (enabled ? "0" : "1") &&
                          (string?)rules["GameSettings.Vehicle_AllowCombatLand"] == "1" &&
                          (string?)rules["GameSettings.Vehicle_AllowCombatAir"] == "1", "vehicle categories crossed");
                    Check((string?)rules["GameSettings.Generic_TicketCountScale"] == "180" &&
                          (string?)rules["GameSettings.Generic_RoundTimeLimit"] == "250", "wrong wire unit");
                    var prepared = HostSettingsRuleSync.PrepareForHost(host, profile);
                    foreach (var definition in ServerSettingsCatalog.Supported)
                    foreach (var key in ServerSettingsCatalog.GameSettingKeysFor(definition))
                        Check(definition.Kind == ServerSettingValueKind.Boolean
                            ? (string?)rules[key] == (prepared.GetBoolean(definition) ? "1" : "0")
                            : (string?)rules[key] == prepared.GetPercent(definition).ToString(CultureInfo.InvariantCulture),
                            "missing or wrong " + key);
                    var frame = RconFraming.Encode(command);
                    var decoded = (JsonObject)RconFraming.TryParse(frame.AsSpan(4))!;
                    Check(((JsonObject)decoded["m_TPRulesV1"]!).All(pair =>
                        pair.Value is JsonValue value && value.TryGetValue<string>(out var text)),
                        "nested request scalars must use TONGA string values");
                    return Task.CompletedTask;
                });
        }
        Check((string?)snapshots[0]["GameSettings.Generic_EnableMeleeWeapons"] == "0", "map change mutated prior snapshot");
        profile.Values[melee.Key] = "invalid";
        try
        {
            await HostStartSequence.RunAsync(host, profile, _ => Check(false, "invalid snapshot saved"),
                (_, _) => Task.CompletedTask, (_, _) => throw new Exception("invalid snapshot sent"));
            Check(false, "invalid host rule was ignored");
        }
        catch (InvalidDataException) { }
    }

    private static async Task HostPreRoundRecreation()
    {
        foreach (var prepareLan in new[] { false, true })
        foreach (var initial in new[] { false, true })
        foreach (var mode in new[] { "Conquest0", "DakarSolo0", "DakarDuo0", "DakarSquad0" })
        {
            var runtimeDisabled = initial;
            var host = CreateHostStartSettings();
            host.Level = mode == "Conquest0" ? host.Level : "Levels/MP/MP_Halvoy/MP_Halvoy";
            host.Mode = mode;
            foreach (var disabled in new[] { initial, !initial, initial })
            {
                // Returning to the lobby can retain game settings in the same process.
                // The next room must explicitly replace the previous value before loading.
                host.DisablePreRound = disabled;
                var captured = LauncherRoomProfile.FromHostSettings(host)
                    .ToHostSettings(ServerSettingsProfile.CreateDefault());
                var events = new List<string>();
                var result = await HostStartSequence.RunAsync(captured, ServerSettingsProfile.CreateDefault(),
                    _ => events.Add("save"),
                    (rules, _) =>
                    {
                        Check(!rules.Values.ContainsKey("Game.DisablePreRound"), "pre-round became a server rule");
                        Check(runtimeDisabled == disabled, "rule confirmation hid stale pre-round state");
                        events.Add("rules");
                        return Task.CompletedTask;
                    },
                    (command, _) =>
                    {
                        if ((string?)command["command"] == "consolecmd")
                        {
                            Check((string?)command["m_Value"] == "Game.DisablePreRound " + (disabled ? "1" : "0"),
                                "wrong pre-round synchronization command");
                            runtimeDisabled = disabled;
                            events.Add("preround");
                        }
                        else
                        {
                            Check((string?)command["command"] == "server", "unexpected host command");
                            Check(runtimeDisabled == disabled, "new room inherited the previous room's pre-round state");
                            Check((string?)command["m_DisablePreRound"] == (disabled ? "1" : "0"),
                                "server and runtime pre-round values differ");
                            events.Add("server");
                        }
                        return Task.CompletedTask;
                    }, prepareLan ? () => events.Add("lan") : null);
                Check(result.RulesConfirmed, "recreated room rules were not confirmed");
                Check(events.SequenceEqual(prepareLan
                    ? new[] { "save", "lan", "preround", "server", "rules" }
                    : new[] { "save", "preround", "server", "rules" }), "pre-round synchronization order");
            }
        }
    }

    private static async Task HostPreRoundSnapshotAndCancellation()
    {
        foreach (var cancelBeforeServer in new[] { false, true })
        {
            using var cancellation = new CancellationTokenSource();
            var host = CreateHostStartSettings();
            host.DisablePreRound = true;
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var servers = 0;
            var start = HostStartSequence.RunAsync(host, ServerSettingsProfile.CreateDefault(), _ => { },
                (_, _) => Task.CompletedTask,
                async (command, token) =>
                {
                    if ((string?)command["command"] == "consolecmd")
                    {
                        Check((string?)command["m_Value"] == "Game.DisablePreRound 1", "pre-round snapshot changed");
                        entered.SetResult();
                        await resume.Task.WaitAsync(token);
                    }
                    else
                    {
                        Check((string?)command["m_DisablePreRound"] == "1", "host mutated during synchronization");
                        servers++;
                    }
                }, cancellationToken: cancellation.Token);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            host.DisablePreRound = false;
            if (cancelBeforeServer)
                cancellation.Cancel();
            resume.SetResult();
            try
            {
                await start.WaitAsync(TimeSpan.FromSeconds(3));
                Check(!cancelBeforeServer && servers == 1, "cancelled synchronization started a room");
            }
            catch (OperationCanceledException) when (cancelBeforeServer)
            {
                Check(servers == 0, "server command escaped cancellation");
            }
        }
    }

    private static async Task HostRecreationOptions()
    {
        var directory = Path.Combine(Path.GetTempPath(), "TongaPilot-host-options-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            foreach (var saveDefaults in new[] { false, true })
            foreach (var lan in new[] { false, true })
            {
                var rules = ServerSettingsProfile.CreateDefault();
                for (var revision = 0; revision < 6; revision++)
                {
                    var host = CreateHostStartSettings();
                    host.ServerName = "Offline room " + revision;
                    host.ServerPassword = revision % 2 == 0 ? "offline-test-password" : "";
                    host.DisablePreRound = revision % 2 == 0;
                    host.IsSpectator = revision % 2 != 0;
                    host.UseProxy = !lan && revision % 2 == 0;
                    host.TickRate = ServerRefreshRate.HostRefreshRates[revision % 3];
                    var rotation = new MapRotationState(new MapRotationEntry(host.Level, host.Mode, 1));
                    var captured = rotation.BuildInitialHost(host);
                    HostSettingsRuleSync.ApplyHostToRules(captured, rules);
                    var expected = RconCommands.Server(captured).ToJsonString();
                    if (saveDefaults)
                    {
                        var path = Path.Combine(directory, "room.json");
                        LauncherRoomProfileStore.Save(path, LauncherRoomProfile.FromHostSettings(captured));
                        Check(!File.ReadAllText(path).Contains(host.ServerPassword.Length > 0
                            ? host.ServerPassword : "offline-test-password"), "room defaults persisted a password");
                        captured = LauncherRoomProfileStore.Load(path)!.ToHostSettings(rules, host.ServerPassword);
                        Check(RconCommands.Server(captured).ToJsonString() == expected, "room defaults changed host options");
                    }
                    var expectedSnapshot = HostSettingsCopy.Clone(captured);
                    var serverCount = 0;
                    await HostStartSequence.RunAsync(captured, rules, _ => { }, (_, _) => Task.CompletedTask,
                        (command, _) =>
                        {
                            if ((string?)command["command"] == "consolecmd")
                            {
                                // Changes after the first await must not alter any part of this operation.
                                captured.ServerName = "Later draft";
                                captured.ServerPassword = "";
                                captured.TickRate = 30;
                                captured.DisablePreRound = !expectedSnapshot.DisablePreRound;
                                captured.IsSpectator = !expectedSnapshot.IsSpectator;
                                captured.UseProxy = !expectedSnapshot.UseProxy;
                            }
                            else
                            {
                                var actual = (JsonObject)command.DeepClone();
                                actual.Remove("m_TPRulesV1");
                                Check(actual.ToJsonString() == expected, "host operation reused stale or changed options");
                                serverCount++;
                            }
                            return Task.CompletedTask;
                        });
                    Check(serverCount == 1, "host creation did not send exactly one server request");
                }
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task HostStartFailures()
    {
        foreach (var failure in new[] { "save", "send-preround", "cancel-preround", "send-server", "send-rules", "missing", "different", "cancel", "lan", "invalid-host" })
        {
            var host = CreateHostStartSettings();
            if (failure == "invalid-host") host.ServerName = "";
            using var cancel = new CancellationTokenSource();
            var events = new List<string>();
            Exception? observed = null;
            HostStartResult? result = null;
            try
            {
                result = await HostStartSequence.RunAsync(host, ServerSettingsProfile.CreateDefault(),
                    _ =>
                    {
                        events.Add("save");
                        if (failure == "save") throw new IOException("offline save failure");
                    },
                    (_, _) =>
                    {
                        events.Add("rules");
                        if (failure == "send-rules") throw new IOException("offline send failure");
                        if (failure == "missing") throw new ServerRulesConfirmationException(new[] { "test" }, Array.Empty<string>());
                        if (failure == "different") throw new ServerRulesConfirmationException(Array.Empty<string>(), new[] { "test" });
                        if (failure == "cancel") { cancel.Cancel(); cancel.Token.ThrowIfCancellationRequested(); }
                        return Task.CompletedTask;
                    },
                    (command, _) =>
                    {
                        if ((string?)command["command"] == "consolecmd")
                        {
                            events.Add("preround");
                            if (failure == "send-preround") throw new IOException("offline pre-round send failure");
                            if (failure == "cancel-preround") cancel.Cancel();
                            return Task.CompletedTask;
                        }
                        events.Add("server");
                        if (failure == "send-server") throw new IOException("offline server send failure");
                        return Task.CompletedTask;
                    },
                    () => { events.Add("lan"); if (failure == "lan") throw new IOException("offline LAN failure"); },
                    cancel.Token);
            }
            catch (Exception ex) { observed = ex; }
            var postSendFailure = failure is "send-rules" or "missing" or "different" or "cancel";
            Check(postSendFailure ? observed is null && result?.RulesError is not null : observed is not null && result is null,
                "failure phase was not preserved for " + failure);
            if (!postSendFailure && failure != "send-server")
                Check(!events.Contains("server"), "map command escaped preparation failure for " + failure);
            if (postSendFailure)
                Check(events.SequenceEqual(new[] { "save", "lan", "preround", "server", "rules" }), "incorrect post-send state for " + failure);
            if (failure == "send-server") Check(!events.Contains("rules"), "rules sent after server send failure");
            if (failure == "save") Check(events.Count == 1, "rules sent after save failure");
            if (failure == "invalid-host") Check(events.Count == 0, "side effect before host validation");
        }

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var effects = 0;
        try
        {
            await HostStartSequence.RunAsync(CreateHostStartSettings(), ServerSettingsProfile.CreateDefault(),
                _ => effects++, (_, _) => { effects++; return Task.CompletedTask; },
                (_, _) => { effects++; return Task.CompletedTask; }, () => effects++, cancelled.Token);
            Check(false, "pre-cancelled start was accepted");
        }
        catch (OperationCanceledException) { }
        Check(effects == 0, "pre-cancelled start had side effects");

        using var cancelAfterSave = new CancellationTokenSource();
        effects = 0;
        try
        {
            await HostStartSequence.RunAsync(CreateHostStartSettings(), ServerSettingsProfile.CreateDefault(),
                _ => cancelAfterSave.Cancel(), (_, _) => { effects++; return Task.CompletedTask; },
                (_, _) => { effects++; return Task.CompletedTask; }, () => effects++, cancelAfterSave.Token);
            Check(false, "cancellation after save was accepted");
        }
        catch (OperationCanceledException) { }
        Check(effects == 0, "cancellation after save started LAN or sent commands");
    }

    private static JsonObject BuildServerRulesReadback(ServerSettingsProfile profile, string command = "mainsettings")
    {
        var settings = new JsonObject();
        foreach (var definition in ServerSettingsCatalog.Supported)
        {
            var group = settings;
            foreach (var segment in definition.RuntimeGroup.Split('/'))
            {
                if (group[segment] is not JsonObject child)
                    group[segment] = child = new JsonObject();
                group = child;
            }
            group[definition.RuntimeField] = definition.Kind switch
            {
                ServerSettingValueKind.Boolean => JsonValue.Create(profile.GetBoolean(definition)),
                ServerSettingValueKind.PercentFactor => JsonValue.Create(profile.GetPercent(definition) / 100d),
                _ => JsonValue.Create(profile.GetPercent(definition))
            };
        }
        return new JsonObject { ["command"] = command, ["settings"] = settings };
    }

    private static async Task ServerRulesReadbackConfirmation()
    {
        await RunServerRulesScenario("match");
        await RunServerRulesScenario("snapshot");
        await RunServerRulesScenario("missing");
        await RunServerRulesScenario("legacy-melee");
        await RunServerRulesScenario("settings-only");
        await RunServerRulesScenario("greeting-only");
        await RunServerRulesScenario("disconnect");
        await RunServerRulesScenario("cancel");
        await RunServerRulesScenario("stale-then-match");
        await RunServerRulesScenario("equivalent-values");
        await RunServerRulesScenario("float-roundoff");
        await RunServerRulesScenario("fractional-mismatch");
        await RunServerRulesScenario("non-finite");
        await RunServerRulesScenario("toggled-booleans");
        foreach (var definition in ServerSettingsCatalog.Supported)
            await RunServerRulesScenario("different", definition);
    }

    private static async Task RunServerRulesScenario(string scenario, ServerSettingDefinition? changed = null)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var cancel = new CancellationTokenSource();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var profile = HostSettingsRuleSync.PrepareForHost(CreateHostStartSettings(), ServerSettingsProfile.CreateDefault());
        if (scenario == "toggled-booleans")
        {
            foreach (var setting in ServerSettingsCatalog.Supported.Where(setting =>
                         setting.Kind == ServerSettingValueKind.Boolean))
                profile.SetBoolean(setting, !profile.GetBoolean(setting));
        }
        var expected = profile.Clone();
        var greetingSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rulesSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseReply = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var mapCommands = 0;
        var server = Task.Run(async () =>
        {
            using var peer = await listener.AcceptTcpClientAsync(deadline.Token);
            using var stream = peer.GetStream();
            await ReadFrameAsync(stream);
            await WriteFrameAsync(stream, BuildServerRulesReadback(expected));
            while (await ReadFrameAsync(stream) is { } frame)
            {
                if ((string?)frame["command"] == "server") Interlocked.Increment(ref mapCommands);
                if ((string?)frame["command"] != "serversettings") continue;
                Check((string?)frame["m_Value"] == expected.FormatRuntimeText(), "sent rules changed for " + scenario);
                Check(frame["m_TPRulesV1"] is JsonObject snapshot && snapshot.Count == 49 &&
                      (string?)snapshot["GameSettings.Generic_EnableMeleeWeapons"] ==
                      (expected.GetBoolean(ServerSettingsCatalog.ByKey["GameSettings.Generic_EnableMeleeWeapons"]) ? "1" : "0"),
                      "runtime update and host request disagree");
                rulesSeen.TrySetResult();
                await releaseReply.Task.WaitAsync(deadline.Token);
                if (scenario == "disconnect") return;
                if (scenario == "cancel") { cancel.Cancel(); continue; }
                if (scenario == "greeting-only") continue;
                var reply = BuildServerRulesReadback(expected, scenario == "settings-only" ? "settings" : "mainsettings");
                if (scenario == "missing")
                    ((JsonObject)reply["settings"]!).Remove("official");
                if (scenario == "legacy-melee")
                {
                    ((JsonObject)reply["settings"]!["official"]!["weapons"]!).Remove("Generic_EnableMeleeWeapons");
                    reply["settings"]!["weapons"] = new JsonObject { ["melee"] = true };
                }
                if (scenario == "different")
                {
                    var group = (JsonObject)reply["settings"]!;
                    foreach (var part in changed!.RuntimeGroup.Split('/')) group = (JsonObject)group[part]!;
                    group[changed.RuntimeField] = changed.Kind == ServerSettingValueKind.Boolean
                        ? JsonValue.Create(!expected.GetBoolean(changed))
                        : JsonValue.Create(0);
                }
                if (scenario == "stale-then-match")
                {
                    var stale = BuildServerRulesReadback(expected);
                    ((JsonObject)stale["settings"]!).Remove("official");
                    await WriteFrameAsync(stream, stale);
                }
                if (scenario == "equivalent-values")
                {
                    foreach (var definition in ServerSettingsCatalog.Supported)
                    {
                        var group = (JsonObject)reply["settings"]!;
                        foreach (var part in definition.RuntimeGroup.Split('/')) group = (JsonObject)group[part]!;
                        group[definition.RuntimeField] = definition.Kind switch
                        {
                            ServerSettingValueKind.Boolean => JsonValue.Create(expected.GetBoolean(definition) ? "TRUE" : "false"),
                            ServerSettingValueKind.PercentFactor => JsonValue.Create((expected.GetPercent(definition) / 100d)
                                .ToString("0.000000E+00", CultureInfo.InvariantCulture)),
                            _ => JsonValue.Create(expected.GetPercent(definition).ToString("0.000", CultureInfo.InvariantCulture))
                        };
                    }
                }
                if (scenario is "float-roundoff" or "fractional-mismatch" or "non-finite")
                {
                    var definition = ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey];
                    var group = (JsonObject)reply["settings"]!;
                    foreach (var part in definition.RuntimeGroup.Split('/')) group = (JsonObject)group[part]!;
                    group[definition.RuntimeField] = scenario switch
                    {
                        "float-roundoff" => JsonValue.Create(1.7999999523162842),
                        "fractional-mismatch" => JsonValue.Create(1.799),
                        _ => JsonValue.Create("NaN")
                    };
                }
                await WriteFrameAsync(stream, reply);
            }
        }, deadline.Token);
        await using var rcon = await RconClient.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port,
            "offline", deadline.Token, keepAliveInterval: TimeSpan.FromMinutes(1),
            messageHandler: message => { if (message.Command == "mainsettings") greetingSeen.TrySetResult(); });
        await greetingSeen.Task.WaitAsync(deadline.Token);
        var start = HostStartSequence.RunAsync(CreateHostStartSettings(), profile, _ => { },
            (rules, _) => rcon.ApplyServerRulesAsync(rules, cancel.Token, TimeSpan.FromMilliseconds(160)),
            rcon.SendAsync, cancellationToken: deadline.Token);
        await rulesSeen.Task.WaitAsync(deadline.Token);
        Check(!start.IsCompleted, "cached greeting confirmed a new application");
        if (scenario == "snapshot") profile.Values.Clear();
        releaseReply.SetResult();
        var result = await start.WaitAsync(deadline.Token);
        var failure = result.RulesError;
        var success = scenario is "match" or "snapshot" or "stale-then-match" or "equivalent-values" or "float-roundoff" or "toggled-booleans";
        Check(success == (failure is null), "wrong confirmation result for " + scenario + "/" + changed?.Key);
        if (scenario == "different")
            Check(failure is ServerRulesConfirmationException mismatch && mismatch.DifferentKeys.Contains(changed!.Key),
                "mismatched setting missing from diagnostic");
        if (scenario == "fractional-mismatch")
            Check(failure is ServerRulesConfirmationException fraction &&
                  fraction.DifferentKeys.Contains(ServerSettingsCatalog.TicketCountScaleKey),
                "fractional difference was hidden by display rounding");
        if (scenario == "non-finite")
            Check(failure is ServerRulesConfirmationException invalid &&
                  invalid.MissingKeys.Contains(ServerSettingsCatalog.TicketCountScaleKey), "non-finite value confirmed");
        if (scenario is "missing" or "legacy-melee" or "greeting-only" or "settings-only")
            Check(failure is ServerRulesConfirmationException missing && missing.MissingKeys.Count > 0,
                "missing readback was not reported");
        if (scenario == "disconnect") Check(failure is RconConnectionException, "disconnect was not distinguished");
        if (scenario == "cancel") Check(failure is OperationCanceledException, "cancellation was not propagated");
        await rcon.DisposeAsync();
        await server.WaitAsync(deadline.Token);
        Check(mapCommands == 1, "a rules failure lost the already-sent map command for " + scenario);
    }
}
