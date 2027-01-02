using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Presentation;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static int _passed;
    private static readonly List<string> Failures = new();

    private static async Task<int> Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "--live-env", StringComparison.OrdinalIgnoreCase))
            return PrintLiveEnvironment();
        if (args.Length > 0 && string.Equals(args[0], "--rcon-probe", StringComparison.OrdinalIgnoreCase))
            return await ProbeRconAsync();
        if (args.Length > 0 && string.Equals(args[0], "--inject-selftest", StringComparison.OrdinalIgnoreCase))
            return await InjectSelfTestAsync(args.Length > 1 ? args[1] : null);

        await RunAsync("URI form", UriForm);
        await RunAsync("password hash test vector", PasswordHashVector);
        await RunAsync("command payload shapes", CommandPayloads);
        await RunAsync("auto offline runtime contract and frontend level", AutoOfflineRuntimeContract);
        await RunAsync("frame encoding", FrameEncoding);
        await RunAsync("Tonga.cfg round-trip and unknown retention", ConfigRoundTrip);
        await RunAsync("preround flag mapping", PreRoundMapping);
        await RunAsync("launcher settings round-trip", LauncherSettingsRoundTrip);
        await RunAsync("launcher portable data migration", LauncherDataMigrationImport);
        await RunAsync("runtime DLL resolution order", RuntimeDllResolution);
        await RunAsync("launcher language and English catalog", LanguageSupport);
        await RunAsync("server list display metadata", ServerListDisplayMetadata);
        await RunAsync("LAN room protocol and lookups", LanProtocolAndLookups);
        await RunAsync("LAN loopback directory handshake", LanLoopbackDirectory);
        await RunAsync("LAN runtime session file", LanRuntimeSessionFile);
        await RunAsync("LAN firewall rule evaluation", LanFirewallRuleEvaluation);
        await RunAsync("RCON room roster push parsing", RconRoomRosterParsing);
        await RunAsync("runtime faction labels", RuntimeFactionLabels);
        await RunAsync("log remote-control port", LogRemoteControlPort);
        await RunAsync("Steam metadata parsing", SteamMetadata);
        await RunAsync("API paging and de-duplication", ApiPaging);
        await RunAsync("API second-page partial result", ApiPartial);
        await RunAsync("API detail endpoint", ApiDetail);
        await RunAsync("public room detail projection", PublicRoomDetailProjection);
        await RunAsync("public room detail empty player-list compatibility", PublicRoomDetailPlayerListCompatibility);
        await RunAsync("public room detail identity and shape", ApiDetailIdentity);
        await RunAsync("API first-page failure", ApiFailure);
        await RunAsync("presence heartbeat client", PresenceHeartbeatClient);
        await RunAsync("TCP listener lookup", TcpListenerLookup);
        await RunAsync("RCON auth, greeting, console and keepalive", RconHappyPath);
        await RunAsync("RCON auth-phase greeting handler", RconAuthMessageHandler);
        await RunAsync("host start saves before server and then confirms rules", HostStartOrdering);
        await RunAsync("host start preserves preparation and post-send failure phases", HostStartFailures);
        await RunAsync("Host native rule snapshot", HostNativeRuleSnapshot);
        await RunAsync("host recreation synchronizes pre-round in both directions", HostPreRoundRecreation);
        await RunAsync("host pre-round synchronization captures input and honors cancellation", HostPreRoundSnapshotAndCancellation);
        await RunAsync("recreated rooms capture every current host option", HostRecreationOptions);
        await RunAsync("RCON complete server rules readback confirmation", ServerRulesReadbackConfirmation);
        await RunAsync("RCON rejected password", RconAuthFailure);
        await RunAsync("Injection argument validation", InjectionValidation);
        await RunAsync("module state of current process", CurrentProcessModuleState);
        await RunAsync("BFV launch method options", LaunchMethodOptions);
        await RunAsync("custom BFV launch method options", CustomLaunchMethodOptions);
        await RunAsync("BFV installation kind classification", BfvInstallKindClassification);
        await RunAsync("pending launch request reuse window", PendingLaunchReuse);
        await RunAsync("MOD launch argument transport", ModLaunchArgumentTransport);
        await RunAsync("MOD package header metadata", ModPackageHeaderMetadata);
        await RunAsync("MOD local catalog search", LocalModCatalogSearch);
        await RunAsync("MOD pending install validation", ModPendingInstallValidation);
        await RunAsync("MOD leave prompt state", ModLeavePromptState);
        await RunAsync("MOD library import update and persistence", ModLibraryImportAndUpdate);
        await RunAsync("MOD catalog parsing, cache, fallback and download", ModCatalogCore);
        await RunAsync("MOD catalog release ordering", ModCatalogReleaseOrdering);
        await RunAsync("MOD catalog queue imports verified packages", ModCatalogDownloadQueue);
        await RunAsync("MOD catalog queue appends while downloading", ModCatalogDownloadQueueAppend);
        await RunAsync("MOD catalog detail snapshots preserve exact-version provenance", ApplicationModCatalogDetailLifecycle);
        await RunAsync("MOD build cache identity and launch link", ModBuildCacheAndLaunchPath);
        await RunAsync("MOD game loader layout", ModGameLoaderLayout);
        await RunAsync("MOD manifest comparison and required load order", ModManifestComparisonPolicy);
        await RunAsync("LAN MOD exchange loopback handshake", LanModLoopbackExchange);
        await RunAsync("MOD launch session snapshot", ModLaunchSessionSnapshot);
        await RunAsync("read-only applied MOD projections and LAN MOD list state", ApplicationAppliedModReadOnlyProjection);
        await RunAsync("EAAC temporary rename and restore", EaacRenameFlow);
        await RunAsync("background process cleanup allowlist", BackgroundProcessCleanupTests);
        await RunAsync("closing tracked BFV before launcher exit", BfvGameShutdownTests);
        await RunAsync("BFV process exit wait polling", BfvProcessExitWaitTests);
        await RunAsync("process exit watcher", ProcessExitWatcherTests);
        await RunAsync("server settings file store", ServerSettingsStoreRoundTrip);
        await RunAsync("server settings catalog, units and profile", ServerSettingsCatalogAndProfile);
        await RunAsync("BFV kit mapping and existing profile compatibility", ServerSettingsKitMapping);
        await RunAsync("server rules editor has one control per value", ServerRulesEditorSurfaces);
        await RunAsync("runtime structured settings snapshot", RuntimeSettingsSnapshotParsing);
        await RunAsync("launcher room profile isolation", LauncherRoomProfileIsolation);
        await RunAsync("Battlefield V map catalog and backend paths", BattlefieldMapCatalogTests);
        await RunAsync("map rotation text normalization", RotationTextParsing);
        await RunAsync("map rotation queue state", MapRotationStateTests);
        await RunAsync("room map preview follows committed target while loading", RoomMapPreviewResolutionTests);
        await RunAsync("observable collection reconciliation preserves bound items", ObservableCollectionReconcilerTests);
        await RunAsync("bot behavior catalog and midpoint mappings", BotBehaviorCatalogTests);
        await RunAsync("Bot behavior launcher restart marker", BotBehaviorLaunchSessionTests);
        await RunAsync("bot behavior confirmed values and team drafts", BotBehaviorEditorTests);
        await RunAsync("bot behavior file bridge acknowledgements", BotBehaviorBridgeTests);
        await RunAsync("Bot room control bridge", BotControlBridgeTests);
        await RunAsync("Bot repository selection", BotPluginRepositoryTests);
        await RunAsync("bot repository legacy default migration", BotPluginRepositoryLegacyMigrationTests);
        await RunAsync("bot plugin CNB mirror fallback", BotPluginMirrorFallbackTests);
        await RunAsync("bot plugin progress throttles chunk bursts", BotPluginProgressThrottleTests);
        await RunAsync("bot plugin installation failure classification", BotPluginInstallFailureClassificationTests);
        await RunAsync("bot plugin installation preserves user files", BotPluginInstallerTests);
        await RunAsync("bot plugin uninstall backs up and unregisters", BotPluginUninstallTests);
        await RunAsync("launcher semantic version and update repository", LauncherSemanticVersionAndRepository);
        await RunAsync("launcher update manifest validation", LauncherUpdateManifestValidation);
        await RunAsync("launcher release notes localization", LauncherUpdateNotesLocalization);
        await RunAsync("release notes markdown subset", ReleaseNotesMarkdownSubset);
        await RunAsync("launcher update client download", LauncherUpdateClientDownload);
        await RunAsync("launcher update progress throttles chunk bursts", LauncherUpdateProgressThrottle);
        await RunAsync("launcher update CNB mirror client", LauncherUpdateCnbMirrorClient);
        await RunAsync("launcher update manifest cache", LauncherUpdateManifestCache);
        await RunAsync("launcher update package extraction", LauncherUpdatePackageExtraction);
        await RunAsync("launcher update applier apply and rollback", LauncherUpdateApplierApplyAndRollback);
        await RunAsync("launcher update settings fields", LauncherUpdateSettingsFields);
        await RunAsync("application navigation cancel preserves history", ApplicationNavigationCancel);
        await RunAsync("application access gate rejects unauthenticated and host-only actions", ApplicationAccessGate);
        await RunAsync("application forced offline runtime gate rejects unsupported runtimes", ApplicationForcedOfflineRuntimeGate);
        await RunAsync("application player actions allow in-flight validation after their busy gate is set", ApplicationPlayerActionGate);
        await RunAsync("application joined guest cannot gain host capabilities", ApplicationGuestIsolation);
        await RunAsync("application duplicate commands and stale session callbacks", ApplicationReentrancyAndStaleCallbacks);
        await RunAsync("application progress coalescing keeps only the latest UI callback", ApplicationProgressCoalescing);
        await RunAsync("application language theme and profile compatibility", ApplicationPreferenceCompatibility);
        await RunAsync("application mode and map wrappers preserve internal values", ApplicationCatalogExactness);
        await RunAsync("application map display names mark US variants", ApplicationMapDisplayNames);
        await RunAsync("application update package protects user data and accepts runtime files", ApplicationUpdateFilePolicy);
        await RunAsync("application LAN session close clears state after callback failure", ApplicationLanCloseCleanup);
        await RunAsync("application remembers the room map without changing other defaults", ApplicationRoomMapMemory);
        await RunAsync("application return to launch closes tracked game and handles failures", ApplicationReturnToStartClosesGame);
        await RunAsync("application MOD management waits for game exit", ApplicationModManagementWaitsForGameExit);
        await RunAsync("application bot install action follows installation state and language", ApplicationBotInstallActionLabel);
        await RunAsync("application update notes follow language without refetch", ApplicationUpdateNotesFollowLanguage);
        await RunAsync("application release page does not depend on manifest", ApplicationReleasePageDoesNotDependOnManifest);
        await RunAsync("application launcher update uses CNB mirror", ApplicationLauncherUpdateUsesCnbMirror);
        await RunAsync("application online join refreshes the latest room password", ApplicationOnlineJoinRefreshUsesLatestPassword);
        await RunAsync("application online room detail gate rejects stale rooms", ApplicationOnlineRoomDetailRequestGate);
        await RunAsync("application LAN firewall preflight flow", ApplicationLanFirewallFlow);
        await RunAsync("application presence backoff and availability", ApplicationPresenceBackoffAndAvailability);
        await RunAsync("application launcher logging noise filtering", ApplicationLauncherLogNoiseFiltering);

        Console.WriteLine();
        Console.WriteLine($"Passed: {_passed}; Failed: {Failures.Count}");
        foreach (var failure in Failures)
            Console.WriteLine("FAIL " + failure);
        return Failures.Count == 0 ? 0 : 1;
    }

    private static int PrintLiveEnvironment()
    {
        var paths = AppPaths.Default;
        var config = TongaConfig.Load(paths);
        var running = BfvLocator.FindRunning();
        Console.WriteLine("Tonga.cfg exists: " + File.Exists(paths.ConfigPath));
        Console.WriteLine("RCON password present: " + !string.IsNullOrEmpty(config.RconPassword));
        Console.WriteLine("Tonga.dll installed: " + (paths.FindRuntimeDll() ?? "(not found)"));
        Console.WriteLine("EAAC processes: " + string.Join(", ", BfvLocator.GetEaacProcessNames()));
        Console.WriteLine("BFV running: " + (running is null
            ? "no"
            : $"yes (PID {running.Pid}, Tonga={running.TongaModuleState})"));
        if (running is not null)
        {
            var listeners = TcpListenerTable.GetListeningPorts(running.Pid);
            Console.WriteLine("TCP listeners for BFV: " + string.Join(", ", listeners));
            var log = TongaLogReader.FindLatestLog(paths);
            Console.WriteLine("Latest TONGA log: " + (log ?? "(none)"));
            Console.WriteLine("Log remote-control port: " + (TongaLogReader.ReadRemoteControlPort(log)?.ToString() ?? "(none)"));
            Console.WriteLine("Config lanip port: " + (config.TryGetLanEndpointPort()?.ToString() ?? "(none)"));
        }

        return 0;
    }

    private static async Task<int> InjectSelfTestAsync(string? dllPath)
    {
        if (string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath))
        {
            Console.Error.WriteLine("Usage: TongaPilot.Tests.exe --inject-selftest <path-to-harmless-test.dll>");
            return 2;
        }

        var fullPath = Path.GetFullPath(dllPath);
        using var target = Process.Start(new ProcessStartInfo(
            Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
            "/c ping -n 30 127.0.0.1 >nul")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        });
        if (target is null)
        {
            Console.Error.WriteLine("Could not start the harmless target process.");
            return 2;
        }

        try
        {
            await Task.Delay(400);
            if (target.HasExited)
            {
                Console.Error.WriteLine("The harmless target process exited before injection.");
                return 2;
            }

            var result = DllInjector.EnsureInjected(target, fullPath);
            Console.WriteLine($"Injection result: {result.Outcome}: {result.Message}");
            if (!result.Succeeded)
                return 3;

            target.Refresh();
            var moduleName = Path.GetFileName(fullPath);
            var loaded = target.Modules.Cast<ProcessModule>().Any(m =>
                string.Equals(m.ModuleName, moduleName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(m.FileName, fullPath, StringComparison.OrdinalIgnoreCase));
            Console.WriteLine("Test module appears in target module list: " + loaded);
            return loaded ? 0 : 4;
        }
        finally
        {
            try
            {
                if (!target.HasExited)
                    target.Kill(entireProcessTree: true);
            }
            catch
            {
            }
        }
    }

    private static async Task<int> ProbeRconAsync()
    {
        var paths = AppPaths.Default;
        var config = TongaConfig.Load(paths);
        var running = BfvLocator.FindRunning();
        if (running is null)
        {
            Console.Error.WriteLine("No running BFV process was found.");
            return 2;
        }

        if (string.IsNullOrEmpty(config.RconPassword))
        {
            Console.Error.WriteLine("rcon_pass is missing from Tonga.cfg.");
            return 2;
        }

        var listeners = TcpListenerTable.GetListeningPorts(running.Pid);
        var logPort = TongaLogReader.ReadRemoteControlPort(TongaLogReader.FindLatestLog(paths));
        int? port = null;
        if (logPort is not null && listeners.Contains(logPort.Value))
            port = logPort;
        else if (config.TryGetLanEndpointPort() is { } configPort && listeners.Contains(configPort))
            port = configPort;
        else if (listeners.Count == 1)
            port = listeners[0];

        if (port is null)
        {
            Console.Error.WriteLine("Could not determine the TONGA remote-control port.");
            Console.Error.WriteLine("Listeners: " + string.Join(", ", listeners) + "; log port: " +
                                    (logPort?.ToString() ?? "(none)"));
            return 2;
        }

        try
        {
            await using var rcon = await RconClient.ConnectAsync(
                "127.0.0.1", port.Value, config.RconPassword, CancellationToken.None);
            Console.WriteLine($"RCON authentication succeeded on 127.0.0.1:{port.Value}.");
            Console.WriteLine($"Connected={rcon.IsConnected}; Authenticated={rcon.IsAuthenticated}.");
            Console.WriteLine("No join, host, or console command was sent.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("RCON probe failed: " + ex.GetType().Name + ": " + ex.Message);
            return 3;
        }
    }

    private static async Task RunAsync(string name, Func<Task> test)
    {
        try
        {
            await test().WaitAsync(TimeSpan.FromSeconds(15));
            _passed++;
            Console.WriteLine($"PASS {name}");
        }
        catch (Exception ex)
        {
            Failures.Add($"{name}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static Task UriForm()
    {
        Check(TongaUri.TryParse("tonga://10010/0", out var link), "canonical link was rejected");
        Check(link.RoomId == 10010 && !link.Spectator, "room id or spectator flag is wrong");
        Check(TongaUri.TryParse("tonga://10010/1", out var spectator), "spectator link was rejected");
        Check(spectator.Spectator, "spectator flag is wrong");
        Check(TongaUri.Format(10010) == "tonga://10010/0", "format output changed");
        Check(!TongaUri.TryParse("https://10010/0", out _), "non-tonqa scheme accepted");
        Check(!TongaUri.TryParse("tonga://0/0", out _), "zero room accepted");
        Check(!TongaUri.TryParse("tonga://10010/2", out _), "invalid flag accepted");
        Check(!TongaUri.TryParse("tonga://abc/0", out _), "non-numeric room accepted");
        return Task.CompletedTask;
    }

    private static Task PasswordHashVector()
    {
        Check(RconCommands.HashRconPassword("password") ==
              "2cb9e98ba0e2f5d52e78a9fbe4e7caf0ae86d5859e5051bea9531d668318ce8f",
            "lowercase salted SHA-256 vector does not match");
        var auth = RconCommands.Authentication("password");
        Check((string?)auth["command"] == "authenticate", "auth command is wrong");
        Check((string?)auth["m_Password"] ==
              "2cb9e98ba0e2f5d52e78a9fbe4e7caf0ae86d5859e5051bea9531d668318ce8f",
            "auth m_Password value is wrong");
        Check(auth.ContainsKey("password") == false, "unexpected alias field");
        return Task.CompletedTask;
    }

    private static Task CommandPayloads()
    {
        var plainKeepAlive = RconCommands.KeepAlive();
        Check((string?)plainKeepAlive["command"] == "keepalive" &&
              !plainKeepAlive.ContainsKey("m_TPAutoOffline"),
            "a normal keepalive must not carry the auto-offline marker");
        var autoOfflineKeepAlive = RconCommands.KeepAlive(requestAutoOffline: true);
        Check((string?)autoOfflineKeepAlive["command"] == "keepalive" &&
              autoOfflineKeepAlive["m_TPAutoOffline"]!.GetValue<string>() == "1",
            "an auto-offline keepalive must carry the string marker");

        var join = RconCommands.Client("203.0.113.10", 25200, spectator: true, "pw");
        Check((string?)join["command"] == "client", "join command is wrong");
        Check((string?)join["m_Ip"] == "203.0.113.10", "join m_Ip is wrong");
        Check(join["m_Port"]!.GetValue<string>() == "25200", "join m_Port must be a decimal string");
        Check(join["m_IsSpectator"]!.GetValue<string>() == "1", "join m_IsSpectator must be the string 1");
        Check((string?)join["m_Password"] == "pw", "join m_Password is wrong");

        var host = RconCommands.Server(new HostSettings
        {
            ServerName = "Unit Test",
            ServerPassword = "join-secret",
            Level = "Levels/MP/MP_Rotterdam/MP_Rotterdam",
            Mode = "Conquest0",
            MaxPlayers = 64,
            TicketCountScale = 199,
            RoundTimeLimit = 100,
            TickRate = 1,
            DisablePreRound = true,
            UseProxy = false
        });
        Check((string?)host["command"] == "server", "host command is wrong");
        Check((string?)host["m_ServerName"] == "Unit Test", "host name is wrong");
        Check((string?)host["m_Password"] == "join-secret", "host player password is wrong");
        Check(!host.ContainsKey("m_ServerPassword"), "server command must not use m_ServerPassword");
        Check((string?)host["m_Level"] == "Levels/MP/MP_Rotterdam/MP_Rotterdam", "host level is wrong");
        Check((string?)host["m_Mode"] == "Conquest0", "host mode is wrong");
        Check(host["m_MaxClientCount"]!.GetValue<string>() == "64", "host player count must be a decimal string");
        Check(host["m_TicketCountScale"]!.GetValue<string>() == "199", "host ticket count must be a decimal string");
        Check(host["m_RoundTimeLimit"]!.GetValue<string>() == "100", "host round time must be a decimal string");
        Check(host["m_Tickrate"]!.GetValue<string>() == "1", "host tickrate must be a decimal string");
        Check(host["m_DisablePreRound"]!.GetValue<string>() == "1", "host pre-round flag must be the string 1");
        Check(host["m_UseProxy"]!.GetValue<string>() == "0", "host proxy flag must be the string 0");

        foreach (var mode in new[] { "DakarSquad0", "DakarDuo0", "DakarSolo0" })
        {
            var firestormHost = RconCommands.Server(new HostSettings
            {
                ServerName = "Firestorm Unit Test",
                Level = "Dakar/Levels/DK_Norway/DK_Norway",
                Mode = mode,
                MaxPlayers = 128,
                DisablePreRound = false
            });
            Check(firestormHost["m_MaxClientCount"]!.GetValue<string>() == "60",
                mode + " host request must cap combined human and Bot slots at 60");
            Check(firestormHost["m_DisablePreRound"]!.GetValue<string>() == "0",
                mode + " host request must preserve the selected pre-round setting");
        }

        var regularHost = RconCommands.Server(new HostSettings
        {
            ServerName = "Regular Unit Test",
            Level = "Levels/MP/MP_Rotterdam/MP_Rotterdam",
            Mode = "Conquest0",
            MaxPlayers = 42,
            DisablePreRound = false
        });
        Check(regularHost["m_MaxClientCount"]!.GetValue<string>() == "64" &&
              regularHost["m_DisablePreRound"]!.GetValue<string>() == "0",
            "regular host settings must not be changed by Firestorm overrides");

        var update = RconCommands.UpdateServer(new HostSettings
        {
            ServerName = "Unit Test",
            ServerPassword = "join-secret",
            MaxPlayers = 32,
            TicketCountScale = 150,
            RoundTimeLimit = 80,
            DisablePreRound = false
        });
        Check((string?)update["command"] == "updateserver", "update command is wrong");
        Check((string?)update["m_MaxClientCount"] == "64", "regular update player count must use the 64-player default");
        Check((string?)update["m_TicketCountScale"] == "150", "update ticket count is wrong");
        Check((string?)update["m_RoundTimeLimit"] == "80", "update round time is wrong");
        Check((string?)update["m_DisablePreRound"] == "0", "update pre-round flag is wrong");
        Check((string?)update["m_Password"] == "join-secret", "update password is wrong");
        Check((string?)RconCommands.RestartRound()["command"] == "restartround", "restartround command is wrong");
        var firestormUpdate = RconCommands.UpdateServer(new HostSettings
        {
            ServerName = "Firestorm Unit Test",
            Mode = "DakarSquad0",
            MaxPlayers = 128,
            DisablePreRound = false
        });
        Check(firestormUpdate["m_MaxClientCount"]!.GetValue<string>() == "60" &&
              firestormUpdate["m_DisablePreRound"]!.GetValue<string>() == "0",
            "Firestorm room updates must preserve the 60-player cap and selected pre-round setting");

        var switchTeam = RconCommands.SwitchTeam("ExamplePlayer");
        Check((string?)switchTeam["command"] == "switchteam" && (string?)switchTeam["m_Player"] == "ExamplePlayer",
            "switchteam command is wrong");
        var ban = RconCommands.BanPlayer("ExamplePlayer");
        Check((string?)ban["command"] == "banplayer" && (string?)ban["m_Player"] == "ExamplePlayer" &&
              !ban.ContainsKey("m_ReasonText"), "banplayer command is wrong");
        var kick = RconCommands.KickPlayer("ExamplePlayer", "test reason");
        Check((string?)kick["command"] == "kickplayer" && (string?)kick["m_Player"] == "ExamplePlayer" &&
              (string?)kick["m_ReasonText"] == "test reason", "kickplayer command is wrong");
        var rotation = RconCommands.MapRotation("Levels/MP/MP_Arras/MP_Arras;Conquest0;3\n");
        Check((string?)rotation["command"] == "maprotation" &&
              (string?)rotation["m_Value"] == "Levels/MP/MP_Arras/MP_Arras;Conquest0;3\n",
            "maprotation command is wrong");
        var serverSettings = RconCommands.ServerSettings("SyncedBFSettings.RoundTimeLimit 101\n");
        Check((string?)serverSettings["command"] == "serversettings" &&
              (string?)serverSettings["m_Value"] == "SyncedBFSettings.RoundTimeLimit 101\n",
            "serversettings command is wrong");

        var console = RconCommands.ConsoleCommand("status");
        Check((string?)console["command"] == "consolecmd" && (string?)console["m_Value"] == "status",
            "console command shape is wrong");
        var lobby = RconCommands.ReturnToLobby();
        Check((string?)lobby["command"] == "consolecmd" && (string?)lobby["m_Value"] == "disconnect",
            "return-to-lobby command must use BFV's disconnect console command");
        var lobbyKeyValue = RconCommands.ReturnToLobbyKeyValue();
        Check((string?)lobbyKeyValue["command"] == "consolecmd" &&
              (string?)lobbyKeyValue["m_Value"] == "disconnect 1",
            "return-to-lobby Key Value fallback is wrong");
        return Task.CompletedTask;
    }

    private static Task FrameEncoding()
    {
        var frame = RconFraming.Encode(new JsonObject { ["command"] = "keepalive" });
        var length = BinaryPrimitives.ReadInt32LittleEndian(frame);
        Check(length == frame.Length - 4, "header must include the trailing NUL");
        Check(frame[^1] == 0, "payload must end with NUL");
        Check(RconFraming.TryDecodeHeader(frame.AsSpan(0, 4), out var decoded) && decoded == length,
            "header decoder disagrees");
        var node = RconFraming.TryParse(frame.AsSpan(4, length));
        Check((string?)node?["command"] == "keepalive", "frame payload did not round-trip");
        return Task.CompletedTask;
    }

    private static Task ConfigRoundTrip()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "roaming", "TONGA"));
        try
        {
            var paths = new AppPaths(Path.Combine(root, "roaming"), Path.Combine(root, "local"), root);
            File.WriteAllText(paths.ConfigPath,
                "{\"server_name\":\"old\",\"unknown\":{\"keep\":true},\"max_players\":\"32\",\"rcon_pass\":\"abc\"}",
                new UTF8Encoding(false));

            var config = TongaConfig.Load(paths);
            Check(config.ServerName == "old" && config.MaxPlayers == 32, "config did not load");
            config.ServerName = "new";
            config.ServerPassword = "secret";
            config.DisablePreRound = true;
            TongaConfigStore.Save(config, paths);

            var reloaded = TongaConfig.Load(paths);
            Check(reloaded.ServerName == "new", "server_name was not saved");
            Check(reloaded.ServerPassword == "secret", "server_password was not saved");
            Check(reloaded.DisablePreRound, "preround was not saved");
            Check(reloaded.Root["unknown"]?["keep"]?.GetValue<bool>() == true, "unknown config object was not retained");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static Task PreRoundMapping()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "roaming", "TONGA"));
        try
        {
            var paths = new AppPaths(Path.Combine(root, "roaming"), Path.Combine(root, "local"), root);
            File.WriteAllText(paths.ConfigPath, "{\"preround\":\"1\"}", new UTF8Encoding(false));

            var config = TongaConfig.Load(paths);
            Check(config.DisablePreRound, "preround=1 must mean the preparation period is disabled");

            var rules = ServerSettingsProfile.CreateDefault();
            var room = LauncherRoomProfile.CreateDefault();
            room.DisablePreRound = true;
            var host = room.ToHostSettings(rules);
            Check(host.DisablePreRound, "the room profile lost the preround flag");
            host.ServerName = "test";
            host.Level = "Levels/MP/MP_Rotterdam/MP_Rotterdam";
            host.Mode = "Conquest0";
            Check(RconCommands.Server(host)["m_DisablePreRound"]?.GetValue<string>() == "1",
                "server command must forward the preround flag as the string 1");

            room.DisablePreRound = false;
            host = room.ToHostSettings(rules);
            host.ServerName = "test";
            host.Level = "Levels/MP/MP_Rotterdam/MP_Rotterdam";
            host.Mode = "Conquest0";
            Check(!host.DisablePreRound && RconCommands.Server(host)["m_DisablePreRound"]?.GetValue<string>() == "0",
                "preround=0 must mean the preparation period is enabled");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static Task LauncherSettingsRoundTrip()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotSettingsTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "settings.json");
            var settings = new LauncherSettings
            {
                BfvPath = @"C:\Games\Battlefield V\bfv.exe",
                TongaDllPath = @"C:\Games\Tonga.dll",
                TongaDllPathExplicit = true,
                ControlPort = 11790,
                RconAuthTimeoutSeconds = 25,
                AutoRefresh = true,
                RoomListPageSize = 50,
                AllowCrossSubnetLanQueries = true,
                LanDiscoveryModes = new Dictionary<string, string>
                {
                    ["adapter-guid"] = LauncherSettings.LanDiscoveryAutomatic,
                    ["other-adapter"] = LauncherSettings.LanDiscoveryManual
                },
                LaunchMethod = "ea",
                CustomLaunchUri = "steam://run/1238810",
                Language = LauncherLocalization.English,
                ModCatalogRepositoryUrl = "https://github.com/TestFork/Tonga-Pilot-Mod",
                ModCatalogMirrorUrl = "https://cnb.cool/TestFork/Tonga-Pilot-Mod",
                ModCatalogBranch = "refs/heads/dev/catalog"
            };
            settings.Save(path);
            Check(!File.ReadAllText(path).Contains("\"maxPages\"", StringComparison.OrdinalIgnoreCase),
                "the removed max-page cap must no longer be persisted");
            var loaded = LauncherSettings.Load(path);
            Check(loaded.BfvPath == settings.BfvPath && loaded.ControlPort == 11790 &&
                  loaded.RconAuthTimeoutSeconds == 25 &&
                  loaded.AutoRefresh &&
                  loaded.RoomListPageSize == 50 &&
                  loaded.AllowCrossSubnetLanQueries &&
                  loaded.LanDiscoveryModes.TryGetValue("adapter-guid", out var adapterMode) &&
                  adapterMode == LauncherSettings.LanDiscoveryAutomatic &&
                  loaded.LanDiscoveryModes.TryGetValue("other-adapter", out var otherMode) &&
                  otherMode == LauncherSettings.LanDiscoveryManual &&
                  loaded.LaunchMethod == "ea" &&
                  loaded.CustomLaunchUri == "steam://run/1238810" &&
                  loaded.Language == LauncherLocalization.English &&
                  loaded.ModCatalogRepositoryUrl == "https://github.com/TestFork/Tonga-Pilot-Mod" &&
                  loaded.ModCatalogMirrorUrl == "https://cnb.cool/TestFork/Tonga-Pilot-Mod" &&
                  loaded.ModCatalogBranch == "dev/catalog" &&
                  loaded.TongaDllPath == settings.TongaDllPath && loaded.TongaDllPathExplicit,
                "launcher settings did not round-trip");
            var missing = LauncherSettings.Load(Path.Combine(root, "missing-settings.json"));
            Check(missing.Language == LauncherLocalization.SimplifiedChinese &&
                  missing.RconAuthTimeoutSeconds == RconClient.DefaultAuthenticationTimeoutSeconds &&
                  missing.RoomListPageSize == LauncherSettings.DefaultRoomListPageSize &&
                  missing.LaunchMethod == BfvLaunchOptions.DefaultSettingValue &&
                  missing.ModCatalogRepositoryUrl == ModCatalogRepository.DefaultGitHubUrl &&
                  missing.ModCatalogMirrorUrl == ModCatalogRepository.DefaultCnbUrl &&
                  missing.ModCatalogBranch == ModCatalogBranchPolicy.DefaultBranch,
                "a missing settings file must default to Simplified Chinese, a 10 second RCON timeout, 20 rooms per page and Steam launch");
            File.WriteAllText(path,
                "{\"modCatalogRepositoryUrl\":\"https://github.com/TestFork/Tonga-Pilot-Mod\"}");
            Check(LauncherSettings.Load(path).ModCatalogMirrorUrl.Length == 0,
                "a custom MOD catalog repository must not inherit the official CNB mirror");
            File.WriteAllText(path,
                "{\"modCatalogRepositoryUrl\":\"https://github.com/TestFork/Tonga-Pilot-Mod\"," +
                "\"modCatalogMirrorUrl\":\"" + ModCatalogRepository.DefaultCnbUrl + "\"}");
            Check(LauncherSettings.Load(path).ModCatalogMirrorUrl.Length == 0,
                "a custom MOD catalog must not keep the official project's CNB mirror");
            File.WriteAllText(path, "{\"modCatalogBranch\":\"refs/heads/dev/catalog\"}");
            Check(LauncherSettings.Load(path).ModCatalogBranch == "dev/catalog",
                "a valid MOD catalog branch setting must use the canonical branch name");
            File.WriteAllText(path, "{\"modCatalogBranch\":\"bad branch\"}");
            Check(LauncherSettings.Load(path).ModCatalogBranch == ModCatalogBranchPolicy.DefaultBranch,
                "an invalid MOD catalog branch setting must normalize to main");
            Check(typeof(LauncherSettings).GetProperty("AutoOfflineAfterLaunch") is null,
                "launcher settings must not expose an optional auto-offline switch");
            File.WriteAllText(path, "{\"autoOfflineAfterLaunch\":true,\"controlPort\":11790}");
            var legacy = LauncherSettings.Load(path);
            legacy.Save(path);
            Check(legacy.ControlPort == 11790 &&
                  !File.ReadAllText(path).Contains("autoOfflineAfterLaunch", StringComparison.Ordinal),
                "a legacy auto-offline setting must be ignored and removed when settings are saved again");
            File.WriteAllText(path, "{\"roomListPageSize\":30}");
            Check(LauncherSettings.Load(path).RoomListPageSize == LauncherSettings.DefaultRoomListPageSize,
                "an unsupported room-list page size must fall back to 20");
            File.WriteAllText(path, "{\"roomListPageSize\":10}");
            Check(LauncherSettings.Load(path).RoomListPageSize == 10,
                "a supported room-list page size must be preserved");
            File.WriteAllText(path,
                "{\"lanDiscoveryModes\":{\"adapter-a\":\"AUTO\",\"adapter-b\":\"invalid\",\"\":\"manual\"},\"allowCrossSubnetLanQueries\":true}");
            var lanModes = LauncherSettings.Load(path);
            Check(lanModes.AllowCrossSubnetLanQueries &&
                  lanModes.LanDiscoveryModes.Count == 1 &&
                  lanModes.LanDiscoveryModes.TryGetValue("adapter-a", out var normalizedMode) &&
                  normalizedMode == LauncherSettings.LanDiscoveryAutomatic,
                "LAN discovery preferences did not normalize or round-trip");
            File.WriteAllText(path, "{\"maxPages\":1,\"roomListPageSize\":50}");
            Check(LauncherSettings.Load(path).RoomListPageSize == 50,
                "an obsolete maxPages value in an existing settings file must be ignored");
            File.WriteAllText(path, "{\"launchMethod\":\"EA\"}");
            Check(LauncherSettings.Load(path).LaunchMethod == "ea",
                "a case-insensitive EA launch method must normalize to the saved value");
            File.WriteAllText(path, "{\"launchMethod\":\"manual\"}");
            Check(LauncherSettings.Load(path).LaunchMethod == "steam",
                "an unsupported launch method must fall back to Steam");
            File.WriteAllText(path, "{\"launchMethod\":\"custom\",\"customLaunchUri\":\" steam://custom \"}");
            var custom = LauncherSettings.Load(path);
            Check(custom.LaunchMethod == "custom" &&
                  custom.CustomLaunchUri == "steam://custom",
                "custom launch method settings must normalize and round-trip");
            File.WriteAllText(path, "{\"launchMethod\":\"custom\",\"customLaunchUri\":\"not-a-uri\"}");
            Check(LauncherSettings.Load(path).LaunchMethod == "steam",
                "an invalid custom URI must not remain the selected launch method");
            File.WriteAllText(path, "{\"controlPort\":11790}");
            Check(LauncherSettings.Load(path).RconAuthTimeoutSeconds == RconClient.DefaultAuthenticationTimeoutSeconds,
                "settings without a timeout field must default to 10 seconds");
            File.WriteAllText(path, "{\"rconAuthTimeoutSeconds\":999}");
            Check(LauncherSettings.Load(path).RconAuthTimeoutSeconds == RconClient.DefaultAuthenticationTimeoutSeconds,
                "out-of-range RCON timeouts must fall back to the 10 second default");
            File.WriteAllText(path, "not json");
            var malformed = LauncherSettings.Load(path);
            Check(malformed.ControlPort == 0 &&
                  malformed.RconAuthTimeoutSeconds == RconClient.DefaultAuthenticationTimeoutSeconds,
                "malformed settings must fall back to defaults");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static Task AutoOfflineRuntimeContract()
    {
        Check(AutoOfflineRuntime.IsFrontendLevel("Levels/FrontEnd/FrontEnd"),
            "the front-end level must be recognized");
        Check(AutoOfflineRuntime.IsFrontendLevel("levels/frontend/frontend"),
            "front-end detection must be case-insensitive");
        Check(!AutoOfflineRuntime.IsFrontendLevel("Levels/MP/MP_Arras/MP_Arras"),
            "a map level must not be treated as the front-end");
        Check(!AutoOfflineRuntime.IsFrontendLevel(null) && !AutoOfflineRuntime.IsFrontendLevel("   "),
            "an unavailable level must not be treated as the front-end");

        var root = Path.Combine(Path.GetTempPath(), "TongaPilotAutoOfflineTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var marked = Path.Combine(root, "Tonga-marked.dll");
            File.WriteAllBytes(marked, Encoding.ASCII.GetBytes("prefix " + AutoOfflineRuntime.RuntimeMarker + " suffix"));
            Check(AutoOfflineRuntime.RuntimeSupports(marked),
                "the auto-offline runtime marker must be detected");
            var plain = Path.Combine(root, "Tonga-plain.dll");
            File.WriteAllBytes(plain, Encoding.ASCII.GetBytes(LanRuntimeMode.RuntimeMarker));
            Check(!AutoOfflineRuntime.RuntimeSupports(plain),
                "the LAN-only runtime marker must not be treated as auto-offline support");
            Check(!AutoOfflineRuntime.RuntimeSupports(Path.Combine(root, "missing.dll")),
                "a missing runtime must not be treated as supporting auto-offline");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
        return Task.CompletedTask;
    }

    private static Task LauncherDataMigrationImport()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotDataTests-" + Guid.NewGuid().ToString("N"));
        var roaming = Path.Combine(root, "roaming");
        var local = Path.Combine(root, "local");
        var launcher = Path.Combine(root, "launcher");
        var legacy = Path.Combine(local, "TongaLan");
        Directory.CreateDirectory(legacy);
        Directory.CreateDirectory(launcher);
        Directory.CreateDirectory(Path.Combine(roaming, "TONGA"));
        try
        {
            File.WriteAllText(Path.Combine(roaming, "TONGA", "Tonga.cfg"),
                "{\"rcon_pass\":\"abc\"}", new UTF8Encoding(false));

            File.WriteAllText(Path.Combine(legacy, "settings.json"),
                "{\"controlPort\":11111,\"language\":\"en-US\"}", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(legacy, "launcher.log"), "legacy old log\n",
                new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(launcher, "settings.json"),
                "{\"controlPort\":12345,\"language\":\"en-US\",\"hostLevel\":\"Levels/MP/MP_Rotterdam/MP_Rotterdam\"," +
                "\"hostMode\":\"Conquest0\",\"hostUseProxy\":true}", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(launcher, "launcher.log"), "portable log line\n",
                new UTF8Encoding(false));

            var defaultPaths = new AppPaths(roaming, local, launcher);
            var expectedData = Path.Combine(local, "TongaPilot");
            Check(!defaultPaths.IsPortableLauncherData,
                "launcher data must default to LocalAppData rather than the executable directory");
            Check(string.Equals(defaultPaths.LauncherDataDirectory, expectedData, StringComparison.OrdinalIgnoreCase),
                "default launcher data directory must be %LOCALAPPDATA%\\TongaPilot");
            Check(string.Equals(defaultPaths.LauncherLogPath,
                    Path.Combine(expectedData, "logs", "launcher.log"), StringComparison.OrdinalIgnoreCase),
                "launcher logs must live under the logs subdirectory");
            Check(string.Equals(defaultPaths.RoomProfilePath,
                    Path.Combine(expectedData, "profiles", "room.json"), StringComparison.OrdinalIgnoreCase),
                "room profile must live under profiles");
            Check(string.Equals(defaultPaths.ServerSettingsProfilePath,
                    Path.Combine(expectedData, "profiles", "server-settings.json"), StringComparison.OrdinalIgnoreCase),
                "server-settings profile must live under profiles");
            Check(defaultPaths.CanImportPortableLauncherData,
                "the old executable-directory data must be an import source");
            Check(string.Equals(defaultPaths.LegacyLauncherDataDirectory, legacy, StringComparison.OrdinalIgnoreCase),
                "the old TongaLan directory must remain an import source");

            var imported = LauncherDataMigration.ImportLegacyIfNeeded(defaultPaths);
            Check(imported.Contains("settings.json") && imported.Contains("logs/launcher.log") &&
                  imported.Contains("profiles/room.json"),
                "expected launcher files and room defaults were not imported");
            Check(File.Exists(defaultPaths.LauncherSettingsPath) && File.Exists(defaultPaths.LauncherLogPath) &&
                  File.Exists(defaultPaths.RoomProfilePath),
                "imported launcher files are missing from the new directory");
            var loaded = LauncherSettings.Load(defaultPaths.LauncherSettingsPath);
            Check(loaded.ControlPort == 12345 && loaded.Language == LauncherLocalization.English,
                "the old portable settings were not preferred/loaded from the new path");
            Check(File.ReadAllText(defaultPaths.LauncherLogPath) == "portable log line\n",
                "migrated launcher log content changed");
            var room = LauncherRoomProfileStore.Load(defaultPaths.RoomProfilePath);
            Check(room is not null &&
                  room.Level == "Levels/MP/MP_Rotterdam/MP_Rotterdam" &&
                  room.Mode == "Conquest0" && room.UseProxy,
                "old host map/mode/UseProxy values were not migrated into the room profile");
            Check(File.Exists(Path.Combine(launcher, "settings.json")) &&
                  File.Exists(Path.Combine(launcher, "launcher.log")),
                "old portable launcher files must be kept as a backup");
            Check(File.Exists(Path.Combine(roaming, "TONGA", "Tonga.cfg")) &&
                  !File.Exists(Path.Combine(launcher, "Tonga.cfg")) &&
                  !File.Exists(Path.Combine(expectedData, "Tonga.cfg")),
                "Tonga.cfg must stay in %APPDATA%\\TONGA");
            Check(!File.Exists(Path.Combine(expectedData, "launcher.log")),
                "the migrated launcher log must not be placed at the data root");

            File.WriteAllText(defaultPaths.LauncherSettingsPath,
                "{\"language\":\"zh-CN\"}", new UTF8Encoding(false));
            var second = LauncherDataMigration.ImportLegacyIfNeeded(defaultPaths);
            Check(second.Count == 0, "existing launcher files must not be overwritten");
            Check(LauncherSettings.Load(defaultPaths.LauncherSettingsPath).Language ==
                  LauncherLocalization.SimplifiedChinese,
                "the existing launcher settings file was replaced by legacy data");

            var local2 = Path.Combine(root, "local2");
            var legacy2 = Path.Combine(local2, "TongaLan");
            var emptyBase = Path.Combine(root, "empty-base");
            Directory.CreateDirectory(legacy2);
            Directory.CreateDirectory(emptyBase);
            File.WriteAllText(Path.Combine(legacy2, "settings.json"),
                "{\"controlPort\":22222,\"language\":\"zh-CN\"}", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(legacy2, "launcher.log"), "older legacy log\n",
                new UTF8Encoding(false));
            var legacyOnlyPaths = new AppPaths(roaming, local2, emptyBase);
            var legacyImported = LauncherDataMigration.ImportLegacyIfNeeded(legacyOnlyPaths);
            Check(legacyImported.Contains("settings.json") && legacyImported.Contains("logs/launcher.log"),
                "the old TongaLan directory must still be imported when portable data is absent");
            Check(LauncherSettings.Load(legacyOnlyPaths.LauncherSettingsPath).ControlPort == 22222,
                "the old TongaLan settings were not imported");
            Check(File.Exists(legacyOnlyPaths.LauncherLogPath),
                "the old TongaLan log was not migrated into logs");

            var portablePaths = new AppPaths(roaming, local, launcher, launcher);
            Check(portablePaths.IsPortableLauncherData, "explicit portable mode must be preserved");
            Check(!portablePaths.CanImportPortableLauncherData,
                "an explicit portable data directory must not import onto itself");

            var selfLegacyPaths = new AppPaths(roaming, local, launcher, legacy);
            Check(!selfLegacyPaths.CanImportLegacyLauncherData,
                "a legacy data directory must not import onto itself");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static Task RuntimeDllResolution()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotRuntimeDllTests-" + Guid.NewGuid().ToString("N"));
        var roaming = Path.Combine(root, "roaming");
        var local = Path.Combine(root, "local");
        var launcher = Path.Combine(root, "launcher");
        Directory.CreateDirectory(Path.Combine(roaming, "TONGA"));
        Directory.CreateDirectory(launcher);
        try
        {
            var paths = new AppPaths(roaming, local, launcher, launcher);
            Check(paths.FindRuntimeDll() is null, "missing Tonga.dll should resolve to null");

            File.WriteAllText(paths.InstalledRuntimeDllPath, "appdata-runtime", new UTF8Encoding(false));
            Check(string.Equals(paths.FindRuntimeDll(), paths.InstalledRuntimeDllPath, StringComparison.OrdinalIgnoreCase),
                "legacy %APPDATA% Tonga.dll should be the fallback");

            File.WriteAllText(paths.LauncherRuntimeDllPath, "launcher-runtime", new UTF8Encoding(false));
            Check(string.Equals(paths.FindRuntimeDll(), paths.LauncherRuntimeDllPath, StringComparison.OrdinalIgnoreCase),
                "launcher-directory Tonga.dll must be preferred");
            Check(string.Equals(paths.FindRuntimeDll(paths.InstalledRuntimeDllPath), paths.InstalledRuntimeDllPath,
                    StringComparison.OrdinalIgnoreCase),
                "an explicit Tonga.dll path must win");

            var oldRelease = Path.Combine(root, "old-release", "Tonga.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(oldRelease)!);
            File.WriteAllText(oldRelease, "previous-runtime");
            Check(paths.FindConfiguredRuntimeDll(oldRelease, false) == paths.LauncherRuntimeDllPath,
                "an automatically saved old release path must not override the bundled runtime");
            Check(paths.FindConfiguredRuntimeDll(oldRelease, true) == oldRelease,
                "a manually chosen old runtime must remain an explicit user choice");
            Check(paths.FindConfiguredRuntimeDll(Path.Combine(root, "missing.dll"), true) == paths.LauncherRuntimeDllPath,
                "a missing explicit path keeps the existing bundled fallback");

            File.Delete(paths.LauncherRuntimeDllPath);
            Check(string.Equals(paths.FindRuntimeDll(), paths.InstalledRuntimeDllPath, StringComparison.OrdinalIgnoreCase),
                "missing launcher Tonga.dll should fall back to %APPDATA%");

            var nestedLauncher = Path.Combine(root, "nested-launcher");
            Directory.CreateDirectory(Path.Combine(nestedLauncher, "runtime"));
            var nestedPaths = new AppPaths(
                roaming, local, nestedLauncher, nestedLauncher, useRuntimeDirectoryLayout: true);
            Check(string.Equals(
                      nestedPaths.LauncherRuntimeDllPath,
                      Path.Combine(nestedLauncher, "runtime", "Tonga.dll"),
                      StringComparison.OrdinalIgnoreCase) &&
                  string.Equals(nestedPaths.BaseDirectory, nestedLauncher, StringComparison.OrdinalIgnoreCase),
                "the framework-dependent runtime directory layout should keep its install root and use runtime\\Tonga.dll");
            File.WriteAllText(nestedPaths.LauncherRuntimeDllPath, "nested-runtime", new UTF8Encoding(false));
            Check(string.Equals(nestedPaths.FindRuntimeDll(), nestedPaths.LauncherRuntimeDllPath, StringComparison.OrdinalIgnoreCase),
                "nested layout Tonga.dll should be preferred over %APPDATA%");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static Task LanguageSupport()
    {
        var previous = LauncherLocalization.CurrentLanguage;
        try
        {
            Check(LauncherLocalization.SupportedLanguages.Select(option => option.Code)
                      .SequenceEqual(new[] { "zh-CN", "en-US" }),
                "supported launcher languages changed");
            Check(LauncherLocalization.NormalizeLanguage(null) == "zh-CN", "missing language must default to zh-CN");
            Check(LauncherLocalization.NormalizeLanguage("en") == "en-US", "English language alias was rejected");
            Check(LauncherLocalization.NormalizeLanguage("zh-TW") == "zh-CN",
                "Simplified Chinese must be the only zh language");
            Check(LauncherLocalization.EnglishTranslations.Count > 0, "English catalog was not embedded");
            Check(LauncherLocalization.EnglishTranslations.All(pair => !string.IsNullOrWhiteSpace(pair.Value)),
                "English catalog contains an empty translation");

            LauncherLocalization.SetLanguage(LauncherLocalization.SimplifiedChinese);
            Check(LauncherLocalization.T("启动游戏") == "启动游戏", "Chinese source text was altered");

            LauncherLocalization.SetLanguage(LauncherLocalization.English);
            Check(LauncherLocalization.T("启动游戏") == "Start Game", "English UI text was not translated");
            Check(LauncherLocalization.T("Battlefield V 私有服务器启动器") == "Battlefield V Private Server Launcher",
                "private-server subtitle was not translated");
            Check(LauncherLocalization.T("主菜单") == "Main Menu", "main-menu label was not translated");
            Check(LauncherLocalization.T("语言") == "Language", "language label was not translated");
            Check(LauncherLocalization.T("更多工具") == "More Tools", "tools heading was not translated");
            Check(LauncherLocalization.T("在线对战") == "Online Match" &&
                  LauncherLocalization.T("局域网对战") == "LAN Match" &&
                  LauncherLocalization.T("通过 TONGA 服务创建或加入在线房间。") == "Create or join an online room through TONGA." &&
                  LauncherLocalization.T("发现、创建或加入局域网房间。") == "Find, create or join LAN rooms." &&
                  LauncherLocalization.F("已启用 Mod：{0}", 2) == "Enabled MODs: 2" &&
                  LauncherLocalization.T("安装") == "Install" &&
                  LauncherLocalization.EnglishTranslations.ContainsKey(
                      "左侧勾选要安装的本地插件，点击“安装”；安装成功后在右侧管理顺序和启用状态，修改后点击“保存修改”生效。") &&
                  LauncherLocalization.EnglishTranslations.ContainsKey(
                      "有 {0} 项切换或排序尚未保存；点击“保存修改”后生效。") &&
                  LauncherLocalization.T("MOD 有尚未保存的更改") == "Unsaved MOD Changes" &&
                  LauncherLocalization.T("前往保存") == "Go to Save Changes" &&
                  LauncherLocalization.T("舍弃更改并启动") == "Discard Changes and Launch" &&
                  LauncherLocalization.EnglishTranslations.ContainsKey(
                      "MOD 启用列表有尚未安装的更改。前往 MOD 管理页保存后将按新列表启动；舍弃更改将恢复为当前已安装的 MOD 配置并直接启动。"),
                "dual-theater main-menu copy was not translated");
            Check(LauncherLocalization.T("搜索本地插件、作者、分类或文件名") ==
                      "Search local plugins, authors, categories, or file names" &&
                  LauncherLocalization.F("显示 {0} / {1} 个", 1, 3) == "Showing 1 of 3" &&
                  LauncherLocalization.T("不改变勾选") == "Selection is kept" &&
                  LauncherLocalization.T("没有找到匹配的本地插件。请调整关键词或清除搜索。") ==
                      "No local plugins match. Adjust the search or clear it.",
                "local catalog search text was not translated");
            Check(LauncherLocalization.T("暂未安装插件") == "No plugins installed",
                "MOD management empty-state label was not translated");
            Check(LauncherLocalization.T(
                      "使用前请先仔细阅读详情页面或来源页的模组说明，运行相关问题可在GitHub反馈，模组相关问题请联系原作者") ==
                  "Read the MOD details or source page first. Report runtime issues on GitHub; contact the original author for MOD issues.",
                "MOD management usage notice was not translated");
            Check(LauncherLocalization.T("详情") == "Details" &&
                  LauncherLocalization.T("查看插件详情") == "View plugin details",
                "plugin details button label was not translated");
            Check(LauncherLocalization.T("依赖与兼容") == "Dependencies & Compatibility" &&
                  LauncherLocalization.T("项不兼容") == "incompatible items" &&
                  LauncherLocalization.F("{0} 项不兼容", 4) == "4 incompatible items" &&
                  LauncherLocalization.F("{0} 项依赖提示", 2) == "2 dependency notes" &&
                  LauncherLocalization.T("更新日期") == "Updated",
                "plugin details redesign labels were not translated");
            Check(LauncherLocalization.T("移除") == "Remove" &&
                  LauncherLocalization.T("卸载") == "Uninstall",
                "MOD row action labels were not translated");
            Check(LauncherLocalization.T("安装风险确认") == "Confirm Install Risks" &&
                  LauncherLocalization.T("了解风险并安装") == "Install with Risks" &&
                  LauncherLocalization.F("发现 {0} 个需要确认的风险项：", 1) ==
                      "Risks requiring confirmation: 1" &&
                  LauncherLocalization.F(
                      "有 {0} 项改动，确认后点击“保存修改”；有 {1} 个风险项需要确认。",
                      2,
                      1) ==
                      "2 changes. Review them, then click “Save Changes”; risks requiring confirmation: 1.",
                "MOD install risk confirmation text was not translated");
            Check(LauncherLocalization.T("继续等待") == "Continue Waiting", "continue-waiting label was not translated");
            Check(LauncherLocalization.T(
                      "BFV 已运行并加载 Tonga.dll；点击“启动游戏”将尝试连接。若 TONGA 已停止接受新连接，需要完全退出 BFV 后重新启动。") ==
                  "BFV is running with Tonga.dll loaded; click “Start Game” to attempt a connection. If TONGA has stopped accepting new connections, fully exit BFV and start the game again.",
                "reattempt status text was not translated");
            Check(LauncherLocalization.T("需要重启 BFV") == "Restart BFV Required",
                "control-closed dialog title was not translated");
            Check(LauncherLocalization.T(
                      "正在启动或连接游戏，请等待当前流程完成后再安装或更新人机插件。") ==
                  "The game is starting or connecting. Wait for the current process to finish before installing or updating the bot plugin.",
                "bot plugin wait prompt was not translated");
            Check(LauncherLocalization.T("一键更新") == "One-click update" &&
                  LauncherLocalization.T("一键安装") == "One-click install" &&
                  LauncherLocalization.T("更新完成") == "Updated" &&
                  LauncherLocalization.T("安装完成") == "Installed" &&
                  LauncherLocalization.T("本地") == "Local" &&
                  LauncherLocalization.T("正在检测插件…") == "Inspecting plugin…" &&
                  LauncherLocalization.T("插件需要修复") == "Plugin needs repair",
                "one-click Bot update text was not translated");
            Check(LauncherLocalization.T("CNB 镜像仓库") == "CNB mirror repository" &&
                  LauncherLocalization.T("保存修改") == "Save Changes" &&
                  LauncherLocalization.T("CNB 镜像") == "CNB mirror" &&
                  LauncherLocalization.T("已是最新（CNB 镜像）") == "Up to date (CNB mirror)" &&
                  LauncherLocalization.T("发现更新（CNB 镜像）") == "Update available (CNB mirror)",
                "CNB mirror and settings-save labels were not translated");
            Check(LauncherLocalization.T("清理后台进程") == "Clean Up Background Processes" &&
                  LauncherLocalization.T("清理后台进程？") == "Clean Up Background Processes?" &&
                  LauncherLocalization.T("不会结束 Steam，也不会结束 EAAC 服务。") ==
                  "Steam and the EAAC service will not be ended.",
                "background process cleanup text was not translated");
            Check(LauncherLocalization.T("关闭游戏并退出？") == "Close Game and Exit?" &&
                  LauncherLocalization.T("确认关闭") == "Close Game and Exit" &&
                  LauncherLocalization.T("正在关闭游戏…") == "Closing the game..." &&
                  LauncherLocalization.T("无法关闭游戏") == "Could Not Close the Game",
                "launcher exit confirmation text was not translated");
            Check(LauncherLocalization.T("返回启动页并关闭游戏？") == "Return to Launch Page and Close Game?" &&
                  LauncherLocalization.T("关闭游戏并返回") == "Close Game and Return" &&
                  LauncherLocalization.T(
                      "将关闭由本次启动器启动的 Battlefield V，未保存的游戏进度可能丢失。\n\n" +
                      "游戏无响应时会被强制结束；当前房间和房主控制也会结束。\n\n" +
                      "不会结束 Steam 或 EAAC 服务。") ==
                  "This will close the Battlefield V instance launched by this launcher. Unsaved game progress may be lost.\n\n" +
                  "If the game does not respond, it will be force-ended; the current room and host control will also end.\n\n" +
                  "Steam and EAAC services will not be ended." &&
                  LauncherLocalization.T("无法关闭 Battlefield V。启动器将保持在当前页面，请手动退出游戏后重试。") ==
                  "Could not close Battlefield V. The launcher will stay on the current page; exit the game manually and try again.",
                "return-to-launch close-game confirmation text was not translated");
            Check(LauncherLocalization.T("游戏已退出") == "The Game Exited" &&
                  LauncherLocalization.T("控制连接已断开") == "Control Connection Lost" &&
                  LauncherLocalization.T(
                      "Battlefield V 已退出。\n\n启动器已返回启动页。请重新启动游戏。") ==
                  "Battlefield V has exited.\n\nThe launcher has returned to the start page. Start the game again." &&
                  LauncherLocalization.T(
                      "与游戏的控制连接已断开。\n\n启动器已返回启动页。请完全退出 Battlefield V 并重新启动游戏。") ==
                  "The control connection to the game was lost.\n\nThe launcher has returned to the start page. Fully exit Battlefield V and start the game again.",
                "runtime-loss confirmation text was not translated");
            Check(LauncherLocalization.EnglishTranslations.ContainsKey(
                      "关闭启动器将同时关闭正在运行的 Battlefield V，未保存的游戏进度可能丢失。\n\n" +
                      "如果游戏没有及时响应关闭，将被强制结束。不会结束 Steam 或 EAAC 服务。\n\n" +
                      "是否关闭游戏并退出启动器？"),
                "launcher exit confirmation body was not translated");
            Check(LauncherLocalization.T(
                      "BFV 正在运行并加载了 Tonga.dll，但 TONGA 控制连接已关闭；请完全退出 BFV 后重新启动。") ==
                  "BFV is running with Tonga.dll loaded, but the TONGA control connection is closed; fully exit BFV and start the game again.",
                "control-closed status text was not translated");
            Check(LauncherLocalization.EnglishTranslations.ContainsKey(
                      "BFV 正在运行并加载了 Tonga.dll，但 TONGA 本地控制连接已关闭。\n\n" +
                      "关闭启动器或断开控制连接会使最后一个控制连接断开；TONGA 随后停止本地控制监听。" +
                      "请完全退出 BFV 后重新启动游戏。"),
                "control-closed dialog text was not translated");
            Check(LauncherLocalization.T("等待 Steam/EA 拉起 BFV") ==
                  "Waiting for Steam/EA to start BFV", "Steam launch stage text was not translated");
            Check(LauncherLocalization.T(
                      "等待 BFV 初始化；长时间无进展时请检查 Steam/EA 启动链和登录状态") ==
                  "Waiting for BFV initialization; if this takes unusually long, check the Steam/EA launch chain and sign-in state",
                "long-wait BFV initialization text was not translated");
            Check(LauncherLocalization.T("菲耶尔 652") == "Fjell 652", "official map name was not translated");
            Check(LauncherLocalization.T("艾尔舒丹") == "Al Sundan" &&
                  !LauncherLocalization.EnglishTranslations.ContainsKey("阿尔苏丹"),
                "Al Sundan's official Simplified Chinese name was changed or mistranslated");
            Check(LauncherLocalization.T("下一张地图") == "Next Map" &&
                  LauncherLocalization.F("{0} 项轮转", 3) == "3 rotation item(s)" &&
                  LauncherLocalization.F("{0}  ·  {1} 回合", "Conquest", 2) == "Conquest  ·  2 round(s)" &&
                  LauncherLocalization.T("轮转队列") == "Rotation Queue",
                "map rotation preview text was not translated");
            Check(LauncherLocalization.F("{0} · 第 {1} / {2} 回合", "Conquest", 2, 3) ==
                  "Conquest · Round 2 / 3" &&
                  LauncherLocalization.T("后续轮换（可选 · 循环）") ==
                  "Follow-up Rotation (Optional · Loops)" &&
                  LauncherLocalization.T("主地图始终保留且可编辑；每个回合进行一局，开始下一回合时由游戏自动换边。后续轮换可以为空，非空队列会按顺序循环轮换。") ==
                  "The primary map stays present and editable; each round plays one match, and the game swaps sides automatically on Start Next Round. The follow-up rotation may be empty, and a non-empty queue cycles in order.",
                "map rotation one-round and looping text was not translated");
            Check(LauncherLocalization.T("游戏加载中") == "Game Loading" &&
                  LauncherLocalization.T("开局预览") == "Starting Map Preview" &&
                  LauncherLocalization.T(
                      "缩略图、地图名和模式先按房间目标显示；运行时确认后标记为当前地图。") ==
                  "The thumbnail, map name and mode follow the room target first; they are marked as the current map after runtime confirmation.",
                "room map preview loading-state text was not translated");
            Check(LauncherLocalization.T("下一个空位") == "Next empty slot" &&
                  LauncherLocalization.F("已排 {0} 张 · 可继续添加", 2) == "Queued: 2 · Add more" &&
                  LauncherLocalization.F("{0} 张地图", 2) == "2 map(s)" &&
                  LauncherLocalization.T("重复当前地图") == "Repeat Current Map" &&
                  LauncherLocalization.T("循环回队首") == "Loop to Queue Start" &&
                  LauncherLocalization.F("待轮换 {0} 张 · 循环", 2) == "2 map(s) pending · Loops" &&
                  LauncherLocalization.T("后续轮换为空，将重复当前地图。") ==
                  "The follow-up rotation is empty; the current map repeats.",
                "rotation summary and empty-slot text was not translated");
            Check(LauncherLocalization.F("首次发现 {0:HH:mm:ss}", new DateTime(2026, 12, 26, 9, 8, 7)) ==
                  "First seen 09:08:07" &&
                  LauncherLocalization.T("首次延迟") == "First Ping",
                "LAN room first-seen text was not translated");
            Check(LauncherLocalization.T("迷你地图标记") == "Minimap Spotting" &&
                  LauncherLocalization.T("医疗兵") == "Medic" &&
                  LauncherLocalization.T("配备") == "Gadgets" &&
                  LauncherLocalization.T("其他") == "Other" &&
                  LauncherLocalization.T("侦察兵") == "Recon" &&
                  LauncherLocalization.T("反载具发射器") == "Anti-Vehicle Launcher" &&
                  LauncherLocalization.T("副武器/手枪") == "Sidearms" &&
                  LauncherLocalization.T("主持者观战") == "Host as Spectator" &&
                  LauncherLocalization.T("当前 Tonga.dll 尚未提供此设置字段；控件保留但暂不可用。") ==
                  "The current Tonga.dll does not expose this setting field yet; the control is disabled for now.",
                "BFV server setting labels were not translated");
            Check(LauncherLocalization.T("大规模行动") == "Grand Operations" &&
                  LauncherLocalization.T("突破模式") == "Breakthrough" &&
                  LauncherLocalization.T("前哨") == "Outpost" &&
                  LauncherLocalization.T("火线风暴") == "Firestorm" &&
                  LauncherLocalization.T("最终之战") == "Final Stand",
                "BFV visible mode names were not translated");
            Check(LauncherLocalization.T("游戏模式示例：Conquest0") == "Game mode example: Conquest0",
                "mode example hint was not translated");
            Check(LauncherLocalization.T("服务器设置页仅房主可以进入；请先创建并主持在线或局域网房间。") ==
                  "The Server Settings page is only available to the room host. Create and host an online or LAN room first.",
                "server settings page host-only text was not translated");
            Check(LauncherLocalization.T("局域网房间设置") == "LAN Match Setup",
                "LAN English overlay was not loaded");
            Check(LauncherLocalization.T("局域网房间控制") == "LAN Room Control",
                "LAN room control English text was not loaded");
            Check(LauncherLocalization.T(
                      "本机主持") == "Local Host" &&
                  LauncherLocalization.T("房间参数和规则将在“开始下一回合”时应用。") ==
                  "Room options and rules apply when you start the next round.",
                "LAN room control compact status text was not translated");
            Check(LauncherLocalization.T("局域网房间详情") == "LAN Room Details" &&
                  LauncherLocalization.T("查看详情") == "View Details" &&
                  LauncherLocalization.T("房间未广播") == "Not Broadcast" &&
                  LauncherLocalization.T("允许旁观") == "Spectators Allowed" &&
                  LauncherLocalization.F("已向局域网房间 {0} 发送请求；连接结果请查看游戏或控制台。", "ABCDEF012345") ==
                  "Request sent to LAN room ABCDEF012345. Check the game or console for the connection result." &&
                  LauncherLocalization.F("加入局域网房间？\n\n{0}\n{1}:{2}", "Room", "192.168.10.20", 25200) ==
                  "Join the LAN room?\n\nRoom\n192.168.10.20:25200",
                "LAN detail English text was not loaded");
            Check(LauncherLocalization.T("未找到可用的局域网或虚拟局域网网卡。") ==
                  "No usable LAN or virtual LAN adapter was found." &&
                  LauncherLocalization.T("请输入有效的房主 IP（可跨子网）或完整查房码。") ==
                  "Enter a valid host IP (it may be on another subnet) or a full share code." &&
                  LauncherLocalization.T("仅手动查询") == "Manual Lookup Only" &&
                  LauncherLocalization.T("自动发现") == "Auto Discovery" &&
                  LauncherLocalization.T("允许跨子网联机") == "Allow Cross-Subnet Play" &&
                  LauncherLocalization.T("跨子网联机：允许") == "Cross-subnet play: Allowed" &&
                  LauncherLocalization.T("/32 点对点网卡（如 Tailscale）没有子网广播地址，仅支持输入房主 IP 或查房码定向查询。") ==
                  "A point-to-point /32 adapter (such as Tailscale) has no subnet broadcast address, so only targeted lookup with a host IP or share code is available." &&
                  LauncherLocalization.T("当前为 /32 点对点网卡（如 Tailscale），定向查询必须开启本选项，已自动按开启处理。") ==
                  "This is a point-to-point /32 adapter (such as Tailscale); targeted queries require this option, so it is treated as enabled automatically.",
                "virtual LAN adapter text was not translated");
            Check(LauncherLocalization.T(
                      "房主和加入者需使用相同版本的 Tonga-Pilot 和 Tonga.dll，并保持 EA/Steam 登录。普通小网段和可转发广播的虚拟局域网（如 Radmin VPN）可自动发现；跨子网时由成员输入房主 IP 或查房码定向查询，房主需在局域网设置中开启“允许跨子网联机”；Tailscale 等 /32 点对点网卡仅支持定向查询，房主端会自动按定向查询处理；首次联机请允许 Windows 防火墙在所选网卡所在网络上的访问。") ==
                  "The host and joining players must use the same version of Tonga-Pilot and Tonga.dll and keep EA/Steam signed in. Small local subnets and virtual LANs that carry subnet broadcasts (such as Radmin VPN) can use automatic discovery; for cross-subnet rooms, members enter the host IP or share code for a targeted lookup, and the host must enable “Allow Cross-Subnet Play” in LAN setup. Point-to-point /32 adapters such as Tailscale support targeted lookup only and are handled automatically on the host side. Allow Windows Firewall access on the network of the selected adapter the first time you play.",
                "virtual LAN help text was not translated");
            Check(LauncherLocalization.T("玩家") == "Player",
                "LAN roster column translation was not loaded");
            Check(LauncherLocalization.T("延迟") == "Latency" &&
                  LauncherLocalization.T("NAT") == "NAT",
                "server list latency/NAT headings were not translated");
            Check(LauncherLocalization.F("{0} ms", 28) == "28 ms" &&
                  LauncherLocalization.F("{0} Hz", 60) == "60 Hz",
                "server list latency/refresh-rate formats were not translated");
            Check(LauncherLocalization.T("房间号") == "Room ID" &&
                  LauncherLocalization.T("搜索") == "Search" &&
                  LauncherLocalization.T("全部") == "All" &&
                  LauncherLocalization.T("有密码") == "Has Password",
                "online server-list filter text was not translated");
            Check(LauncherLocalization.T("大洋洲") == "Oceania" &&
                  LauncherLocalization.T("亚洲") == "Asia" &&
                  LauncherLocalization.T("欧洲") == "Europe" &&
                  LauncherLocalization.T("北美洲") == "North America" &&
                  LauncherLocalization.T("南美洲") == "South America" &&
                  LauncherLocalization.T("非洲") == "Africa" &&
                  LauncherLocalization.T("中东") == "Middle East",
                "server region names were not translated");
            Check(LauncherLocalization.T("在线房间列表") == "Online Matches",
                "online English overlay was not loaded");
            Check(LauncherLocalization.T("未提供的文本") == "未提供的文本", "missing English text must fall back to Chinese");
            Check(LauncherLocalization.F("目录: {0} 个房间 / {1} 页{2}", 5, 2, " (partial)") ==
                  "Directory: 5 rooms / 2 pages (partial)", "English format text was not applied");
        }
        finally
        {
            LauncherLocalization.SetLanguage(previous);
        }

        return Task.CompletedTask;
    }

    private static Task ServerListDisplayMetadata()
    {
        Check(ServerRefreshRate.GetDisplayHertz(0) == 30,
            "the legacy 30 Hz refresh-rate index was not mapped");
        Check(ServerRefreshRate.GetDisplayHertz(1) == 60,
            "the legacy 60 Hz refresh-rate index was not mapped");
        Check(ServerRefreshRate.GetDisplayHertz(2) == 144,
            "the legacy 144 Hz refresh-rate index was not mapped");
        Check(ServerRefreshRate.GetDisplayHertz(60) == 60 &&
              ServerRefreshRate.GetDisplayHertz(144) == 144,
            "direct refresh-rate values above the legacy range were altered");
        Check(ServerRefreshRate.NormalizeHostRefreshRate(1) == 60 &&
              ServerRefreshRate.NormalizeHostRefreshRate(30) == 30 &&
              ServerRefreshRate.NormalizeHostRefreshRate(120) == 144,
            "host refresh-rate values were not mapped to the fixed choices");
        Check(ServerRefreshRate.GetDisplayHertz(-1) is null,
            "a negative refresh-rate value must not be displayed");

        var greenNat = ServerNatPresentation.For(0);
        Check(greenNat is { Bars: 3, Tone: ServerBadgeTone.Success } &&
              ServerNatPresentation.For(1) == greenNat,
            "NAT types 0/1 must render as three success bars");
        Check(ServerNatPresentation.For(2) is { Bars: 2, Tone: ServerBadgeTone.Warning } &&
              ServerNatPresentation.For(3) is { Bars: 1, Tone: ServerBadgeTone.Danger },
            "NAT types 2/3 must render as two warning bars and one danger bar");
        Check(ServerNatPresentation.For(-1) is null &&
              ServerNatPresentation.For(4) is null &&
              ServerNatPresentation.For(null) is null,
            "an unknown NAT value must stay missing instead of being displayed as a number");

        Check(HostLatencyProbe.TryParseHost("112.0.145.195", out var key, out var address) &&
              key == "112.0.145.195" &&
              address is not null &&
              address.Equals(IPAddress.Parse("112.0.145.195")),
            "an IPv4 host literal was not accepted for the latency probe");
        Check(HostLatencyProbe.TryParseHost(" 112.0.145.195 ", out var trimmedKey, out _) &&
              trimmedKey == "112.0.145.195",
            "surrounding whitespace in a latency host literal was not trimmed");
        Check(!HostLatencyProbe.TryParseHost("", out _, out _) &&
              !HostLatencyProbe.TryParseHost("example.com", out _, out _),
            "a missing or non-literal latency host was accepted");

        return Task.CompletedTask;
    }

    private static Task LanProtocolAndLookups()
    {
        Check(LanWire.IsValidLabel("Tonga-Pilot room"), "a valid LAN room label was rejected");
        Check(LanWire.IsValidLabel("中文房间"), "a valid UTF-8 LAN room label was rejected");
        Check(!LanWire.IsValidLabel(" leading"), "leading whitespace in a LAN label was accepted");
        Check(!LanWire.IsValidLabel(new string('x', 33)), "an oversized LAN label was accepted");
        Check(!LanWire.IsValidLabel("bad\nlabel"), "a control character in a LAN label was accepted");
        Check(LanWire.IsHex("ABCDEF012345", 12), "a valid room id was rejected");
        Check(!LanWire.IsHex("ABCDEF01234G", 12), "a non-hex room id was accepted");

        var host = IPAddress.Parse("192.168.10.20");
        var rules = ServerSettingsProfile.CreateDefault();
        rules.SetBoolean(ServerSettingsCatalog.ByKey["GameSettings.EnableHUD"], false);
        rules.SetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey], 137);
        var rulesToken = LanRoomRuleCodec.Encode(rules);
        Check(LanRoomRuleCodec.TryDecode(rulesToken, out var decodedRules) && decodedRules is not null &&
              ServerSettingsCatalog.All.All(definition =>
                  decodedRules.GetRaw(definition) == rules.GetRaw(definition)),
            "the compact LAN rule snapshot must round-trip all 49 launcher keys");
        Check(rulesToken.Length == 24 && rulesToken.All(c => c is > (char)32 and < (char)127 && c != '|'),
            "the LAN rule token must fit the ASCII offer field");
        Check(!LanRoomRuleCodec.TryDecode(string.Empty, out _) &&
              !LanRoomRuleCodec.TryDecode("not-a-snapshot", out _) &&
              !LanRoomRuleCodec.TryDecode("AAAAAAAAAAAAAAAAAAAAAAAA", out _),
            "an absent or malformed LAN rule snapshot must stay unknown");

        var presence = new LanRoomPresence(
            "Levels/MP/MP_Rotterdam/MP_Rotterdam",
            "Conquest0",
            7,
            64,
            144,
            PasswordRequired: true,
            PlayersKnown: true,
            SpectatorAllowed: false,
            RulesToken: rulesToken);
        var room = new LanRoom(host, LanWire.NewRoomId(), "中文房间", LanWire.GamePort, presence);
        var query = LanWire.NewNonce();
        var challenge = LanWire.NewNonce();
        var offer = LanWire.Offer(query, challenge, room);
        var bytes = Encoding.ASCII.GetBytes(offer);
        Check(LanWire.TryParse(bytes, bytes.Length, out var packet) && packet is not null,
            "a valid LL1 offer was rejected");
        Check(offer.StartsWith("LL1|R|3|", StringComparison.Ordinal),
            "the LAN offer version carrying rules must be LL1 v3");
        Check(packet?.Type == LanPacketType.Offer &&
              packet.Query == query &&
              packet.Challenge == challenge &&
              packet.RoomId == room.Id &&
              packet.GamePort == LanWire.GamePort &&
              packet.Label == room.Label &&
              packet.Presence == presence,
            "the LL1 offer fields were decoded incorrectly");
        Check(LanWire.TryDecodeOffer(host, packet!, out var decoded) && decoded is not null &&
              decoded.Id == room.Id && decoded.Label == room.Label && decoded.Host.Equals(host) &&
              decoded.Presence == presence,
            "the LL1 offer did not reconstruct the room");
        Check(decoded!.ShareCode == $"LL1/{host}/{room.Id}", "the LAN share code changed shape");

        var invalid = LanWire.Offer(query, challenge, room).Replace(room.Id, "XYZ");
        var invalidBytes = Encoding.ASCII.GetBytes(invalid);
        Check(!LanWire.TryParse(invalidBytes, invalidBytes.Length, out _), "a malformed room id was accepted");
        var previousVersion = Encoding.ASCII.GetBytes(offer.Replace("LL1|R|3|", "LL1|R|2|"));
        Check(!LanWire.TryParse(previousVersion, previousVersion.Length, out _),
            "the previous LL1 v2 offer without a rule token must not be accepted");
        var invalidRules = offer[..(offer.LastIndexOf('|') + 1)] + "AAAAAAAAAAAAAAAAAAAAAAAA";
        var invalidRulesBytes = Encoding.ASCII.GetBytes(invalidRules);
        Check(!LanWire.TryParse(invalidRulesBytes, invalidRulesBytes.Length, out _),
            "an offer with a malformed rule snapshot must be rejected");
        var extraField = Encoding.ASCII.GetBytes(LanWire.Offer(query, challenge, room) + "|extra");
        Check(!LanWire.TryParse(extraField, extraField.Length, out _),
            "an offer with unexpected extra fields was accepted");
        Check(!LanWire.TryParse(new byte[] { 0xff, 0x00, 0x41 }, 3, out _), "a non-ASCII packet was accepted");
        Check(LanWire.Message(LanPacketType.Ack, query, challenge, room.Id).StartsWith("LL1|A|", StringComparison.Ordinal),
            "the LL1 acknowledgement shape changed");

        Check(LanNetworkAdapter.TryCreate("test", "test adapter", IPAddress.Parse("192.168.10.10"),
            IPAddress.Parse("255.255.255.0"), 1, out var adapter) && adapter is not null,
            "could not construct a private test adapter");
        Check(adapter!.Contains(host), "same-subnet host was not accepted");
        Check(!adapter.Contains(IPAddress.Parse("192.168.11.20")), "off-subnet host was accepted");
        Check(!adapter.Contains(IPAddress.Parse("192.168.10.0")), "network address was accepted as a peer");
        Check(!adapter.Contains(IPAddress.Parse("192.168.10.255")), "broadcast address was accepted as a peer");

        Check(LanWire.TryParseLookup(adapter, room.ShareCode, out var pinned) && pinned is not null &&
              pinned.Host.Equals(host) && pinned.Pinned && pinned.RoomId == room.Id,
            "an LL1 share code was not parsed");
        Check(LanWire.TryParseLookup(adapter, host.ToString(), out var plain) && plain is not null &&
              plain.Host.Equals(host) && !plain.Pinned,
            "a plain host IPv4 lookup was not parsed");
        Check(LanWire.TryParseLookup(adapter, "192.168.11.20", out var crossSubnet) && crossSubnet is not null &&
              crossSubnet.Host.Equals(IPAddress.Parse("192.168.11.20")) && !crossSubnet.Pinned,
            "a cross-subnet private host lookup was not parsed");
        Check(LanWire.TryParseLookup(adapter, "100.64.10.20", out var overlayTarget) && overlayTarget is not null &&
              overlayTarget.Host.Equals(IPAddress.Parse("100.64.10.20")),
            "a CGNAT/overlay host lookup was not parsed");
        Check(!LanWire.TryParseLookup(adapter, "203.0.113.20", out _),
            "a public host lookup was accepted from a private adapter");
        Check(!LanWire.TryParseLookup(adapter, "127.0.0.1", out _),
            "a loopback host lookup was accepted from a private adapter");
        Check(!LanWire.TryParseLookup(adapter, "LL1/192.168.10.20/not-an-id", out _),
            "a malformed share code was accepted");
        Check(!LanWire.TryParseLookup(adapter, "192.168.10.20:25200", out _),
            "an endpoint with a port was accepted as a lookup");
        Check(adapter.PrefersAutomaticDiscovery,
            "a small physical private subnet must prefer automatic discovery");
        Check(LanNetworkAdapter.TryCreate("test", "test adapter", IPAddress.Parse("192.168.10.10"),
                  IPAddress.Parse("255.255.0.0"), 5, "adapter-guid", out var largeAdapter) &&
              largeAdapter is not null && !largeAdapter.PrefersAutomaticDiscovery &&
              largeAdapter.DiscoveryPreferenceKey == "adapter-guid",
            "a large private subnet must prefer manual lookup and keep its interface key");
        Check(LanNetworkAdapter.IsPrivateOrOverlayHostAddress(IPAddress.Parse("10.0.0.1")) &&
              LanNetworkAdapter.IsPrivateOrOverlayHostAddress(IPAddress.Parse("172.16.0.1")) &&
              LanNetworkAdapter.IsPrivateOrOverlayHostAddress(IPAddress.Parse("192.168.1.1")) &&
              LanNetworkAdapter.IsPrivateOrOverlayHostAddress(IPAddress.Parse("100.64.1.1")) &&
              LanNetworkAdapter.IsPrivateOrOverlayHostAddress(IPAddress.Parse("25.1.2.3")) &&
              LanNetworkAdapter.IsPrivateOrOverlayHostAddress(IPAddress.Parse("26.1.2.3")),
            "private or recognized overlay host addresses were rejected");
        Check(!LanNetworkAdapter.IsPrivateOrOverlayHostAddress(IPAddress.Parse("203.0.113.10")) &&
              !LanNetworkAdapter.IsPrivateOrOverlayHostAddress(IPAddress.Parse("127.0.0.1")) &&
              !LanNetworkAdapter.IsPrivateOrOverlayHostAddress(IPAddress.Parse("169.254.1.2")) &&
              !LanNetworkAdapter.IsPrivateOrOverlayHostAddress(IPAddress.Parse("224.0.0.1")) &&
              !LanNetworkAdapter.IsPrivateOrOverlayHostAddress(IPAddress.Parse("0.0.0.0")) &&
              !LanNetworkAdapter.IsPrivateOrOverlayHostAddress(IPAddress.Parse("255.255.255.255")),
            "a non-private or non-unicast host address was accepted");

        Check(LanNetworkAdapter.TryCreate("Radmin VPN", "Famatech Radmin VPN Ethernet Adapter",
            IPAddress.Parse("26.10.20.30"), IPAddress.Parse("255.0.0.0"), 2, out var radmin) && radmin is not null,
            "could not construct a Radmin virtual LAN adapter");
        Check(radmin!.IsVirtual && radmin.IsOverlay && !radmin.IsPrivate &&
              radmin.IsLanEligible && radmin.PrefixLength == 8,
            "a Radmin virtual LAN adapter was not recognized as an eligible overlay");
        Check(radmin.PrefersAutomaticDiscovery,
            "a virtual/overlay adapter must prefer automatic discovery");
        Check(radmin.Contains(IPAddress.Parse("26.10.20.31")),
            "a same-subnet virtual LAN host was not accepted");
        Check(!radmin.Contains(IPAddress.Parse("27.10.20.31")),
            "an off-subnet virtual LAN host was accepted");
        Check(!radmin.Contains(IPAddress.Parse("26.0.0.0")) &&
              !radmin.Contains(IPAddress.Parse("26.255.255.255")),
            "virtual LAN network or broadcast addresses were accepted as peers");
        Check(LanWire.TryParseLookup(radmin, "26.10.20.31", out var radminLookup) && radminLookup is not null &&
              radminLookup.Host.Equals(IPAddress.Parse("26.10.20.31")) && !radminLookup.Pinned,
            "a manual lookup on a Radmin subnet was not parsed");
        Check(LanWire.TryParseLookup(radmin, $"LL1/26.10.20.31/{room.Id}", out var radminPinned) &&
              radminPinned is not null && radminPinned.Pinned && radminPinned.RoomId == room.Id,
            "a share code on a Radmin subnet was not parsed");
        Check(LanNetworkAdapter.TryCreate("Tailscale", "Tailscale Tunnel",
                  IPAddress.Parse("100.64.0.10"), IPAddress.Parse("255.192.0.0"), 3, out var tailscale) &&
              tailscale is not null && tailscale.IsOverlay && tailscale.IsLanEligible &&
              tailscale.Contains(IPAddress.Parse("100.64.0.11")) && tailscale.PrefersAutomaticDiscovery &&
              LanNetworkAdapter.TryCreate("VMware Network Adapter VMnet8", "VMware Virtual Ethernet Adapter",
                  IPAddress.Parse("192.168.80.1"), IPAddress.Parse("255.255.255.0"), 4, out var vmware) &&
              vmware is not null && vmware.IsVirtual && vmware.PrefersAutomaticDiscovery,
            "virtual/overlay adapters must default to automatic discovery");
        Check(LanNetworkAdapter.TryCreate("ASGame", "ASGame Tunnel",
            IPAddress.Parse("100.100.100.148"), IPAddress.Parse("255.255.255.0"), 6,
            "asgame-guid", true, out var asgame) && asgame is not null &&
            asgame.IsVirtual && asgame.IsOverlay && !asgame.IsPrivate &&
            asgame.IsLanEligible && asgame.PrefersAutomaticDiscovery &&
            asgame.Contains(IPAddress.Parse("100.100.100.149")) &&
            LanWire.TryParseLookup(asgame, "100.100.100.149", out var asgameLookup) &&
            asgameLookup is not null && asgameLookup.Host.Equals(IPAddress.Parse("100.100.100.149")),
            "a Windows-reported virtual adapter with a non-RFC1918 address was not admitted");
        Check(LanNetworkAdapter.TryCreate("Future Mesh", "Future Mesh Tunnel",
                  IPAddress.Parse("100.100.100.148"), IPAddress.Parse("255.255.255.0"), 7,
                  "future-guid", true, out var futureMesh) &&
              futureMesh is not null && futureMesh.IsVirtual && futureMesh.IsOverlay &&
              futureMesh.IsLanEligible && futureMesh.PrefersAutomaticDiscovery,
            "an adapter with an unknown product name was not recognized from the Windows virtual flag");
        Check(LanNetworkAdapter.TryCreate("Ethernet", "Intel(R) Ethernet Connection",
                  IPAddress.Parse("100.100.100.148"), IPAddress.Parse("255.255.255.0"), 8,
                  "physical-cgnat-guid", false, out var physicalCgnat) &&
              physicalCgnat is not null && !physicalCgnat.IsVirtual && !physicalCgnat.IsOverlay &&
              !physicalCgnat.IsLanEligible,
            "a physical CGNAT adapter was accepted through the virtual interface path");
        Check(LanNetworkAdapter.TryCreate("Radmin VPN", "Famatech Radmin VPN Ethernet Adapter",
                  IPAddress.Parse("26.10.20.30"), IPAddress.Parse("255.0.0.0"), 9,
                  "physical-radmin-guid", false, out var physicalRadmin) &&
              physicalRadmin is not null && !physicalRadmin.IsVirtual && !physicalRadmin.IsLanEligible,
            "the legacy name fallback overrode a successful Windows hardware-interface result");
        Check(LanNetworkAdapter.TryCreate("Ethernet", "Intel(R) Ethernet Connection",
            IPAddress.Parse("203.0.113.10"), IPAddress.Parse("255.255.255.0"), 4, out var publicAdapter) &&
            publicAdapter is not null && !publicAdapter.IsOverlay && !publicAdapter.IsPrivate &&
            !publicAdapter.IsLanEligible,
            "a public physical adapter was accepted as a LAN adapter");
        Check(!LanWire.TryParseLookup(publicAdapter!, "203.0.113.11", out _),
            "a public physical adapter accepted a manual lookup");
        Check(LanNetworkAdapter.TryCreate("Tailscale", "Tailscale Tunnel",
                  IPAddress.Parse("100.64.0.10"), IPAddress.Parse("255.255.255.255"), 3,
                  "tailscale-host-route-guid", true, out var tailscaleHostRoute) &&
              tailscaleHostRoute is not null && tailscaleHostRoute.IsVirtual &&
              tailscaleHostRoute.IsOverlay && tailscaleHostRoute.IsLanEligible &&
              tailscaleHostRoute.PrefixLength == 32 &&
              !tailscaleHostRoute.SupportsBroadcastDiscovery &&
              tailscaleHostRoute.RequiresTargetedLookup &&
              !tailscaleHostRoute.PrefersAutomaticDiscovery &&
              !tailscaleHostRoute.Contains(IPAddress.Parse("100.64.0.11")) &&
              tailscaleHostRoute.AcceptsLookupFrom(IPAddress.Parse("100.64.0.11"), false) &&
              tailscaleHostRoute.AcceptsLookupFrom(IPAddress.Parse("100.64.0.11"), true) &&
              !tailscaleHostRoute.AcceptsLookupFrom(IPAddress.Parse("203.0.113.10"), false) &&
              !tailscaleHostRoute.AcceptsLookupFrom(IPAddress.Parse("203.0.113.10"), true) &&
              LanWire.TryParseLookup(tailscaleHostRoute, "100.64.0.11", out var tailscaleHostRouteLookup) &&
              tailscaleHostRouteLookup is not null &&
              tailscaleHostRouteLookup.Host.Equals(IPAddress.Parse("100.64.0.11")) &&
              !LanWire.TryParseLookup(tailscaleHostRoute, "100.64.0.10", out _),
            "a virtual /32 overlay adapter was not admitted as a targeted-lookup host route");
        Check(!LanNetworkAdapter.TryCreate("Ethernet", "Intel(R) Ethernet Connection",
                  IPAddress.Parse("100.64.0.10"), IPAddress.Parse("255.255.255.255"), 10,
                  "physical-host-route-guid", false, out _),
            "a physical /32 adapter was accepted");
        var hostRouteBroadcastRejected = false;
        try
        {
            using var _ = new LanDirectoryBrowser(tailscaleHostRoute!);
        }
        catch (ArgumentException)
        {
            hostRouteBroadcastRejected = true;
        }
        Check(hostRouteBroadcastRejected, "a /32 adapter accepted broadcast-only discovery");

        return Task.CompletedTask;
    }

    private static async Task LanLoopbackDirectory()
    {
        var loopback = NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(nic => nic.NetworkInterfaceType == NetworkInterfaceType.Loopback);
        var interfaceIndex = loopback?.GetIPProperties().GetIPv4Properties()?.Index ?? 0;
        Check(interfaceIndex > 0, "no loopback IPv4 interface is available for the LAN loopback test");
        if (interfaceIndex <= 0)
            return;

        LanNetworkAdapter.TryCreate("loopback-host", "loopback host",
            IPAddress.Loopback, IPAddress.Parse("255.0.0.0"), interfaceIndex, out var hostAdapter);
        LanNetworkAdapter.TryCreate("loopback-guest", "loopback guest",
            IPAddress.Parse("127.0.0.2"), IPAddress.Parse("255.0.0.0"), interfaceIndex, out var guestAdapter);
        Check(hostAdapter is not null && guestAdapter is not null, "loopback adapters could not be constructed");
        if (hostAdapter is null || guestAdapter is null)
            return;

        using (var crossSubnetBrowser = new LanDirectoryBrowser(guestAdapter, IPAddress.Parse("10.0.0.1"), null, 42618))
        {
            Check(crossSubnetBrowser.ManualTarget?.Equals(IPAddress.Parse("10.0.0.1")) == true,
                "a private cross-subnet manual lookup target was rejected");
        }
        var publicTargetRejected = false;
        try
        {
            using var _ = new LanDirectoryBrowser(guestAdapter, IPAddress.Parse("203.0.113.1"), null, 42618);
        }
        catch (ArgumentException)
        {
            publicTargetRejected = true;
        }
        Check(publicTargetRejected, "a public manual lookup target was accepted");

        int port;
        using (var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
        {
            probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            port = ((IPEndPoint)probe.LocalEndPoint!).Port;
        }

        var root = Path.Combine(Path.GetTempPath(), "TongaPilotLanHostFlow-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(
            Path.Combine(root, "roaming"),
            Path.Combine(root, "local"),
            Path.Combine(root, "launcher"),
            Path.Combine(root, "launcher"));
        Directory.CreateDirectory(paths.RoamingDirectory);

        var presence = new LanRoomPresence(
            "Levels/MP/MP_Rotterdam/MP_Rotterdam",
            "Conquest0",
            5,
            64,
            60,
            PasswordRequired: false,
            PlayersKnown: true,
            SpectatorAllowed: true);
        using var host = LanHostFlow.CreateDirectoryHost(
            paths, hostAdapter, "Tonga-Pilot loopback room", () => presence, port,
            allowCrossSubnetQueries: true);
        using var browser = new LanDirectoryBrowser(guestAdapter, IPAddress.Loopback, null, port);
        try
        {
            host.Start();
            browser.Start();

            var deadline = DateTime.UtcNow.AddSeconds(6);
            LanDiscoveredRoom? found = null;
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(100);
                found = browser.GetRooms().FirstOrDefault(item =>
                    item.Room.Label == "Tonga-Pilot loopback room" &&
                    item.Room.Host.Equals(IPAddress.Loopback) &&
                    item.Room.GamePort == LanWire.GamePort);
                if (found is not null)
                    break;
            }

            Check(found is not null,
                $"the browser did not complete the loopback LL1 handshake (host={host.LastError}; browser={browser.LastError})");
            if (found is not null)
            {
                Check(found.Room.Id.Length == LanWire.RoomIdLength, "the discovered room id has the wrong length");
                Check(found.Room.Id == host.Room.Id, "the discovered room id differs from the host room id");
                Check(found.Room.IsDirectJoinable, "the discovered room is not marked directly joinable");
                Check(found.Room.Presence == presence,
                    "the discovered room did not carry the advertised map/mode/player metadata");
                Check(found.LatencyMs is >= 0,
                    "the discovered room did not carry the measured LL1 query/offer latency");

                var hostSession = File.ReadAllBytes(LanRuntimeMode.GetConfigPath(paths));
                var expectedMaterial = LanRuntimeMode.DeriveMaterial(found.Room.Id, found.Room.GamePort);
                Check(hostSession.Length == LanRuntimeMode.ConfigSize &&
                      BinaryPrimitives.ReadUInt32LittleEndian(hostSession.AsSpan(0)) == 0x314E414C &&
                      BinaryPrimitives.ReadUInt32LittleEndian(hostSession.AsSpan(48)) == LanRuntimeMode.HostFlag,
                    "the LAN host session file was not armed for the directory room");
                Check(hostSession.Length == LanRuntimeMode.ConfigSize &&
                      hostSession.AsSpan(16, 16).SequenceEqual(expectedMaterial.Key) &&
                      hostSession.AsSpan(32, 16).SequenceEqual(expectedMaterial.Iv) &&
                      BinaryPrimitives.ReadUInt32LittleEndian(hostSession.AsSpan(52)) == expectedMaterial.ServerId,
                    "the host LAN session material does not match the advertised room id");

                var revision = browser.Revision;
                var firstSeenUtc = found.FirstSeenUtc;
                var firstLatencyMs = found.LatencyMs;
                Check(revision > 0, "confirming a visible room did not advance the directory revision");
                _ = browser.GetRooms();
                Check(browser.Revision == revision,
                    "reading the visible rooms without new packets must not advance the revision");

                // Wait past the 4-second query interval so an identical room is
                // confirmed again. Lease renewal must not look like new room data.
                await Task.Delay(5000);
                var renewed = browser.GetRooms().SingleOrDefault(item =>
                    item.Room.Id == found.Room.Id && item.Room.Host.Equals(IPAddress.Loopback));
                Check(renewed is not null, "the room disappeared during an identical renewal");
                Check(browser.Revision == revision,
                    "an identical periodic confirmation must not advance the directory revision");
                Check(renewed is null || renewed.FirstSeenUtc == firstSeenUtc,
                    "an identical periodic confirmation changed the first-seen time");
                Check(renewed is null || renewed.LatencyMs == firstLatencyMs,
                    "an identical periodic confirmation replaced the first latency sample");

                presence = presence with { CurrentPlayers = 6 };
                var presenceDeadline = DateTime.UtcNow.AddSeconds(6);
                while (DateTime.UtcNow < presenceDeadline && browser.Revision == revision)
                    await Task.Delay(100);
                var updated = browser.GetRooms().SingleOrDefault(item =>
                    item.Room.Id == found.Room.Id && item.Room.Host.Equals(IPAddress.Loopback));
                Check(browser.Revision > revision,
                    "changed room metadata did not advance the directory revision");
                Check(updated is not null && updated.Room.Presence.CurrentPlayers == 6,
                    "the renewal did not publish the updated room metadata");
                Check(updated is null || updated.FirstSeenUtc == firstSeenUtc,
                    "changed room metadata replaced the original first-seen time");
                Check(updated is null || updated.LatencyMs == firstLatencyMs,
                    "changed room metadata replaced the original first latency sample");
                revision = browser.Revision;

                using (var detailBrowser = new LanDirectoryBrowser(guestAdapter, IPAddress.Loopback, found.Room.Id, port))
                {
                    detailBrowser.Start();
                    LanDiscoveredRoom? detailFound = null;
                    var detailDeadline = DateTime.UtcNow.AddSeconds(6);
                    while (DateTime.UtcNow < detailDeadline)
                    {
                        await Task.Delay(100);
                        detailFound = detailBrowser.GetRooms().FirstOrDefault(item =>
                            item.Room.Id == found.Room.Id && item.Room.Host.Equals(IPAddress.Loopback));
                        if (detailFound is not null)
                            break;
                    }
                    Check(detailFound is not null,
                        $"the pinned LAN detail browser did not complete the handshake (browser={detailBrowser.LastError})");
                    Check(detailFound is null || detailFound.Room.Presence == presence,
                        "the pinned LAN detail browser did not retain the room metadata");
                }

                host.Dispose();
                var withdrawDeadline = DateTime.UtcNow.AddSeconds(3);
                while (DateTime.UtcNow < withdrawDeadline &&
                       browser.GetRooms().Any(item => item.Room.Id == found.Room.Id))
                {
                    await Task.Delay(50);
                }
                Check(browser.GetRooms().All(item => item.Room.Id != found.Room.Id),
                    "the host withdrawal was not reflected in the visible rooms");
                Check(browser.Revision > revision,
                    "withdrawing a visible room did not advance the directory revision");
            }
        }
        finally
        {
            browser.Dispose();
            host.Dispose();
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static Task RconRoomRosterParsing()
    {
        var roster = new RconRoomRoster();
        var changedEvents = 0;
        roster.Changed += (_, _) => changedEvents++;
        Check(roster.LastUpdateUtc is null && roster.Snapshot().Count == 0,
            "a new room roster must start empty");

        var stats = new RconMessage(new JsonObject
        {
            ["command"] = "playerstats",
            ["m_Name"] = "Alice",
            ["m_Rank"] = "12",
            ["m_Kills"] = "7",
            ["m_Deaths"] = "3",
            ["m_Score"] = "1400",
            ["m_Latency"] = "28"
        });
        Check(roster.Apply(stats), "the first playerstats push must add a player");
        Check(changedEvents == 1, "a changed roster push must raise one change event");
        Check(roster.LastUpdateUtc is not null, "playerstats did not mark roster data as observed");
        var alice = roster.Snapshot().Single();
        Check(alice.Name == "Alice" && alice.TeamId is null && alice.Kills == "7" &&
              alice.Deaths == "3" && alice.Score == "1400" && alice.Latency == "28",
            "playerstats fields were not retained");

        Check(!roster.Apply(stats), "an identical playerstats push should not report a change");
        Check(roster.Apply(new RconMessage(new JsonObject
        {
            ["command"] = "switchteam",
            ["m_Name"] = "alice",
            ["m_TeamId"] = 2
        })), "switchteam must update the existing player case-insensitively");
        alice = roster.Snapshot().Single();
        Check(alice.TeamId == 2 && alice.Kills == "7", "switchteam changed unrelated player fields");

        Check(roster.Apply(new RconMessage(new JsonObject
        {
            ["command"] = "playerstats",
            ["m_Name"] = "Alice",
            ["m_Kills"] = "8"
        })), "a changed playerstats field must be reported");
        alice = roster.Snapshot().Single();
        Check(alice.TeamId == 2 && alice.Kills == "8" && alice.Deaths == "3",
            "partial playerstats update lost team or previous fields");

        Check(roster.Apply(new RconMessage(new JsonObject
        {
            ["command"] = "playerstats",
            ["m_Name"] = "Bob",
            ["m_Latency"] = "45"
        })), "a second player was not added");
        Check(roster.Snapshot().Count == 2, "the roster should contain two players");

        Check(roster.Apply(new RconMessage(new JsonObject
        {
            ["command"] = "removeplayer",
            ["m_Name"] = "ALICE"
        })), "removeplayer must remove the matching player");
        Check(roster.Snapshot().Select(player => player.Name).SequenceEqual(new[] { "Bob" }),
            "removeplayer removed the wrong player");

        Check(roster.Apply(new RconMessage(new JsonObject
        {
            ["command"] = "switchteam",
            ["m_Name"] = "Bob",
            ["m_TeamId"] = 1
        })), "the remaining player must receive a team before resync testing");
        Check(roster.ClearTeamAssignments(), "manual team resync must invalidate a cached team assignment");
        var bob = roster.Snapshot().Single();
        Check(bob.TeamId is null && bob.Latency == "45" && roster.LastUpdateUtc is not null,
            "team resync must keep player rows, statistics and the observed timestamp");
        Check(!roster.ClearTeamAssignments(), "a second team resync without assignments must report no change");
        Check(roster.Apply(new RconMessage(new JsonObject
        {
            ["command"] = "switchteam",
            ["m_Name"] = "bob",
            ["m_TeamId"] = 2
        })), "a switchteam push after resync must restore the team");
        Check(roster.Snapshot().Single().TeamId == 2,
            "a switchteam push after resync did not restore the current team");

        Check(roster.Apply(new RconMessage(new JsonObject
        {
            ["command"] = "clientstate",
            ["m_Level"] = "Levels/MP/MP_IwoJima/MP_IwoJima",
            ["m_LevelName"] = "Iwo Jima",
            ["m_Mode"] = "Breakthrough0",
            ["m_Team1Faction"] = "4",
            ["m_Team2Faction"] = "1"
        })), "clientstate must track the current level");
        Check(roster.CurrentLevel == "Levels/MP/MP_IwoJima/MP_IwoJima",
            "clientstate level was not retained");
        Check(roster.CurrentMode == "Breakthrough0",
            "clientstate mode was not retained");
        Check(roster.Team1FactionId == 4 && roster.Team2FactionId == 1,
            "runtime team faction ids were not retained");
        Check(roster.Apply(new RconMessage(new JsonObject
        {
            ["command"] = "clientstate",
            ["m_Level"] = "Levels/MP/MP_IwoJima/MP_IwoJima",
            ["m_Mode"] = "Breakthrough0",
            ["m_Team1Faction"] = "0",
            ["m_Team2Faction"] = "999"
        })), "invalid runtime faction ids must be cleared");
        Check(roster.Team1FactionId is null && roster.Team2FactionId is null,
            "invalid runtime faction ids must not become labels");
        Check(roster.Apply(new RconMessage(new JsonObject
        {
            ["command"] = "clientstate",
            ["m_Level"] = "Levels/MP/MP_IwoJima/MP_IwoJima",
            ["m_Mode"] = "Breakthrough0",
            ["m_Team1Faction"] = "4",
            ["m_Team2Faction"] = "1"
        })), "runtime faction ids must be accepted again after an invalid push");
        Check(roster.Apply(new RconMessage(new JsonObject
        {
            ["command"] = "clientstate",
            ["m_Level"] = "Levels/MP/MP_IwoJima/MP_IwoJima",
            ["m_Mode"] = "Breakthrough0"
        })), "a clientstate without faction fields must clear old faction values");
        Check(roster.Team1FactionId is null && roster.Team2FactionId is null,
            "missing runtime faction fields must fall back instead of keeping stale ids");
        Check(!roster.Apply(new RconMessage(new JsonObject
        {
            ["command"] = "modlist",
            ["m_List"] = "[]"
        })), "non-roster pushes must be ignored");
        Check(!roster.Apply(new RconMessage(new JsonObject
        {
            ["command"] = "playerstats",
            ["m_Name"] = " "
        })), "an empty player name must be ignored");

        roster.Clear();
        Check(roster.LastUpdateUtc is null && roster.Snapshot().Count == 0 &&
              roster.CurrentLevel is null && roster.CurrentMode is null &&
              roster.Team1FactionId is null && roster.Team2FactionId is null,
            "clearing the roster left state behind");
        Check(changedEvents > 1, "clearing a populated roster must raise a change event");
        return Task.CompletedTask;
    }

    private static Task RuntimeFactionLabels()
    {
        var previousLanguage = LauncherLocalization.CurrentLanguage;
        try
        {
            LauncherLocalization.SetLanguage(LauncherLocalization.SimplifiedChinese);
            Check(MapFactions.FactionName(3, 1) == "德军",
                "Arras TeamId 1 must map from its runtime German faction id");
            Check(MapFactions.FactionName(2, 2) == "英军",
                "Arras TeamId 2 must map from its runtime British faction id");
            Check(MapFactions.FactionName(4, 1) == "美军" && MapFactions.FactionName(1, 2) == "日军",
                "Pacific runtime faction ids must map to US and Japanese labels");
            Check(MapFactions.FactionName(5, 2) == "美军",
                "the second US faction id must share the US label");
            Check(MapFactions.FactionName(null, 1) == "队伍 1" &&
                  MapFactions.FactionName(null, 2) == "队伍 2" &&
                  MapFactions.FactionName(99, 2) == "队伍 2",
                "missing or unknown runtime faction ids must use neutral team labels");
            Check(MapFactions.FactionFlagAssetName(1) == "faction-jp.png" &&
                  MapFactions.FactionFlagAssetName(2) == "faction-uk.png" &&
                  MapFactions.FactionFlagAssetName(3) == "faction-de.png" &&
                  MapFactions.FactionFlagAssetName(4) == "faction-us.png" &&
                  MapFactions.FactionFlagAssetName(5) == "faction-us.png",
                "recognized runtime faction ids must map to their national flag assets");
            Check(MapFactions.FactionFlagAssetName(null) is null &&
                  MapFactions.FactionFlagAssetName(0) is null &&
                  MapFactions.FactionFlagAssetName(99) is null,
                "missing or unknown runtime faction ids must not select a national flag");
            Check(MapFactions.TeamName(1) == "队伍 1" && MapFactions.TeamName(2) == "队伍 2",
                "neutral team labels must use stable team numbers");
            Check(MapFactions.BotTeamOptionNames(4, 1).SequenceEqual(new[] { "均衡分配", "美军", "日军" }),
                "Bot target team options must use the current faction names");
            Check(MapFactions.BotTeamOptionNames(null, 99).SequenceEqual(new[] { "均衡分配", "队伍 1", "队伍 2" }),
                "Bot target team options must fall back to neutral team labels without faction ids");
            Check(MapFactions.BotTeamOptionNames(4, 5).SequenceEqual(new[] { "均衡分配", "队伍 1", "队伍 2" }),
                "Bot target team options must stay distinct when both teams resolve to the same faction label");

            LauncherLocalization.SetLanguage(LauncherLocalization.English);
            Check(MapFactions.FactionName(2, 2) == "British forces" &&
                  MapFactions.FactionName(null, 1) == "Team 1",
                "runtime faction labels must localize into English");
            Check(MapFactions.BotTeamOptionNames(2, 1).SequenceEqual(new[] { "Balance teams", "British forces", "Japanese forces" }),
                "Bot target team options must localize into English");
        }
        finally
        {
            LauncherLocalization.SetLanguage(previousLanguage);
        }

        return Task.CompletedTask;
    }

    private static Task LanRuntimeSessionFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotLanRuntimeTests-" + Guid.NewGuid().ToString("N"));
        var roaming = Path.Combine(root, "roaming");
        var local = Path.Combine(root, "local");
        var launcher = Path.Combine(root, "launcher");
        Directory.CreateDirectory(Path.Combine(roaming, "TONGA"));
        Directory.CreateDirectory(launcher);
        try
        {
            var paths = new AppPaths(roaming, local, launcher, launcher);
            const string roomId = "8CF181EDF8D8";
            var now = new DateTimeOffset(2026, 12, 22, 0, 0, 0, TimeSpan.Zero);
            var material = LanRuntimeMode.DeriveMaterial(roomId, LanWire.GamePort);
            Check(material.Key.Length == 16 && material.Iv.Length == 16,
                "the derived LAN key and IV must be 16 bytes each");
            Check(material.ServerId != 0, "the derived LAN server id must be non-zero");
            var lowercaseMaterial = LanRuntimeMode.DeriveMaterial(roomId.ToLowerInvariant(), LanWire.GamePort);
            Check(lowercaseMaterial.ServerId == material.ServerId &&
                  lowercaseMaterial.Key.AsSpan().SequenceEqual(material.Key) &&
                  lowercaseMaterial.Iv.AsSpan().SequenceEqual(material.Iv),
                "room id case changed the LAN session material");

            LanRuntimeMode.ArmHost(paths, roomId, LanWire.GamePort, "LAN Test Server", now);
            var configPath = LanRuntimeMode.GetConfigPath(paths);
            Check(File.Exists(configPath), "host LAN runtime session file was not created");
            var hostBytes = File.ReadAllBytes(configPath);
            Check(hostBytes.Length == LanRuntimeMode.ConfigSize, "LAN runtime session file has the wrong size");
            Check(BinaryPrimitives.ReadUInt32LittleEndian(hostBytes.AsSpan(0)) == 0x314E414C,
                "LAN runtime session magic is wrong");
            Check(BinaryPrimitives.ReadUInt32LittleEndian(hostBytes.AsSpan(4)) == 1,
                "LAN runtime session version is wrong");
            Check(BinaryPrimitives.ReadUInt64LittleEndian(hostBytes.AsSpan(8)) ==
                  (ulong)now.UtcDateTime.AddMinutes(15).ToFileTimeUtc(),
                "LAN runtime session expiry is wrong");
            Check(BinaryPrimitives.ReadUInt32LittleEndian(hostBytes.AsSpan(48)) == LanRuntimeMode.HostFlag,
                "LAN runtime session host flag is wrong");
            Check(BinaryPrimitives.ReadUInt32LittleEndian(hostBytes.AsSpan(52)) == material.ServerId,
                "LAN runtime session server id is wrong");
            Check(hostBytes.AsSpan(16, 16).SequenceEqual(material.Key) &&
                  hostBytes.AsSpan(32, 16).SequenceEqual(material.Iv),
                "LAN runtime session key/IV is wrong");
            var hostTargetLength = Array.IndexOf(hostBytes, (byte)0, 56, 256);
            Check(hostTargetLength == 56 + Encoding.UTF8.GetByteCount("LAN Test Server") &&
                  Encoding.UTF8.GetString(hostBytes, 56, hostTargetLength - 56) == "LAN Test Server",
                "LAN runtime session host target is wrong");

            var clientNow = now.AddMinutes(5);
            LanRuntimeMode.ArmClient(paths, roomId.ToLowerInvariant(), IPAddress.Parse("192.168.1.111"),
                LanWire.GamePort, clientNow);
            var clientBytes = File.ReadAllBytes(configPath);
            Check(BinaryPrimitives.ReadUInt32LittleEndian(clientBytes.AsSpan(48)) == LanRuntimeMode.ClientFlag,
                "LAN runtime session client flag is wrong");
            Check(BinaryPrimitives.ReadUInt64LittleEndian(clientBytes.AsSpan(8)) ==
                  (ulong)clientNow.UtcDateTime.AddMinutes(15).ToFileTimeUtc(),
                "LAN runtime client session expiry is wrong");
            Check(clientBytes.AsSpan(16, 32).SequenceEqual(hostBytes.AsSpan(16, 32)),
                "host and client LAN session material differs");
            var clientTargetLength = Array.IndexOf(clientBytes, (byte)0, 56, 256);
            Check(clientTargetLength == 56 + Encoding.UTF8.GetByteCount("192.168.1.111:25200") &&
                  Encoding.UTF8.GetString(clientBytes, 56, clientTargetLength - 56) == "192.168.1.111:25200",
                "LAN runtime session client target is wrong");

            LanRuntimeMode.Clear(paths);
            Check(!File.Exists(configPath), "LAN runtime session file was not cleared");

            var markerPath = Path.Combine(root, "runtime-test.bin");
            File.WriteAllBytes(markerPath,
                Encoding.ASCII.GetBytes("prefix-" + LanRuntimeMode.RuntimeMarker + "-suffix"));
            Check(LanRuntimeMode.RuntimeSupportsLan(markerPath), "runtime marker was not recognized");
            File.WriteAllBytes(markerPath, Encoding.ASCII.GetBytes("unpatched runtime"));
            Check(!LanRuntimeMode.RuntimeSupportsLan(markerPath), "an unpatched runtime passed the LAN check");
            Check(!LanRuntimeMode.RuntimeSupportsLan(Path.Combine(root, "missing.dll")),
                "a missing runtime passed the LAN check");

            var rejected = false;
            try { LanRuntimeMode.DeriveMaterial("not-a-room", LanWire.GamePort); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "an invalid LAN room id was accepted");

            rejected = false;
            try { LanRuntimeMode.ArmHost(paths, roomId, LanWire.GamePort, new string('x', 256), now); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "an oversized LAN runtime target was accepted");
            Check(!File.Exists(configPath), "an invalid LAN runtime target wrote a session file");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static Task LogRemoteControlPort()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotLogTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var log = Path.Combine(root, "12-21-2026-TONGA.log");
        try
        {
            File.WriteAllText(log,
                "[11:17:30] [Info] Remote control is listening on port 11790.\r\n" +
                "No RCON password is configured. Generated password: \"TestOnlyPassword16\"\r\nLater text\r\n",
                new UTF8Encoding(false));
            Check(TongaLogReader.ReadRemoteControlPort(log) == 11790, "remote control port was not found");
            Check(TongaLogReader.ReadRemoteControlPort(Path.Combine(root, "missing.log")) is null, "missing log should return null");
            Check(TongaLogReader.TryReadGeneratedRconPassword(log, out var generated) && generated == "TestOnlyPassword16",
                "generated RCON password was not found");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static Task SteamMetadata()
    {
        const string vdf = "\"libraryfolders\" { \"0\" { \"path\" \"C:\\\\Program Files (x86)\\\\Steam\" } \"1\" { \"path\" \"F:\\\\SteamLibrary\" } }";
        var paths = BfvLocator.ParseSteamLibraryPaths(vdf);
        Check(paths.Count == 2 && paths[1] == @"F:\SteamLibrary", "Steam library paths were not parsed");
        Check(BfvLocator.ParseSteamInstallDir("\"AppState\" { \"installdir\" \"Battlefield V\" }") == "Battlefield V",
            "Steam install directory was not parsed");
        return Task.CompletedTask;
    }

    private static async Task ApiPaging()
    {
        var requests = new List<string>();
        var handler = new StubHandler(request =>
        {
            requests.Add(request.RequestUri!.PathAndQuery);
            var json = request.RequestUri!.Query.Contains("page=1")
                ? "{\"data\":[{\"id\":1,\"name\":\"One\",\"mapName\":\"Levels/MP/MP_A/MP_A\",\"gameMode\":\"Conquest0\",\"maxPlayers\":64,\"currentPlayers\":1,\"ipAddress\":\"203.0.113.1\",\"port\":25200},{\"id\":2,\"name\":\"Two\",\"mapName\":\"Levels/MP/MP_B/MP_B\",\"gameMode\":\"Conquest0\",\"maxPlayers\":64,\"currentPlayers\":2,\"ipAddress\":\"203.0.113.2\",\"port\":25200}],\"pagination\":{\"page\":1,\"pageSize\":100,\"total\":3,\"totalPages\":2,\"hasNext\":true}}"
                : "{\"data\":[{\"id\":2,\"name\":\"Two again\"},{\"id\":3,\"name\":\"Three\"}],\"pagination\":{\"page\":2,\"pageSize\":100,\"total\":3,\"totalPages\":2,\"hasNext\":false}}";
            return JsonResponse(json);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var api = new TongaApiClient(http, new Uri("https://api.test/"));
        var result = await api.GetServersAsync();
        Check(result.Servers.Count == 3, "duplicate id was not de-duplicated");
        Check(result.Servers.Select(s => s.Id).SequenceEqual(new[] { 1, 2, 3 }), "server order changed");
        Check(result.PagesLoaded == 2 && result.Total == 3 && !result.Partial, "pagination metadata is wrong");
        Check(requests.Count == 2 && requests[0].Contains("page=1&pageSize=50") && requests[1].Contains("page=2&pageSize=50"),
            "request query strings are wrong");
        Check(result.Servers[0].DisplayMap == "MP_A", "display map extraction failed");

        var firstPage = await api.GetServerPageAsync(page: 1);
        Check(firstPage.Page == 1 && firstPage.Total == 3 && firstPage.TotalPages == 2 && firstPage.HasNext &&
              firstPage.Servers.Select(server => server.Id).SequenceEqual(new[] { 1, 2 }),
            "single-page loading must expose the first page and its continuation metadata");

        var uncappedQueries = new List<string>();
        var uncappedHandler = new StubHandler(request =>
        {
            var query = request.RequestUri!.Query;
            uncappedQueries.Add(query);
            var page = int.Parse(query.TrimStart('?').Split('&')
                .First(part => part.StartsWith("page=", StringComparison.Ordinal))["page=".Length..]);
            var json = JsonSerializer.Serialize(new
            {
                data = new[] { new { id = page, name = "Room " + page } },
                pagination = new { page, pageSize = 50, total = 30, totalPages = 30, hasNext = page < 30 }
            });
            return JsonResponse(json);
        });
        using var uncappedHttp = new HttpClient(uncappedHandler) { BaseAddress = new Uri("https://api.test/") };
        var uncappedApi = new TongaApiClient(uncappedHttp, new Uri("https://api.test/"));
        var uncapped = await uncappedApi.GetServersAsync();
        Check(uncapped.PagesLoaded == 30 && uncapped.Servers.Count == 30 && !uncapped.Partial &&
              uncappedQueries.Count == 30 && uncappedQueries.All(query => query.Contains("pageSize=50")),
            "directory paging must continue beyond the old 25-page limit and request 50 rooms per page");
    }

    private static async Task ApiPartial()
    {
        var handler = new StubHandler(request =>
        {
            if (request.RequestUri!.Query.Contains("page=1"))
            {
                return JsonResponse("{\"data\":[{\"id\":1,\"name\":\"One\"}],\"pagination\":{\"page\":1,\"pageSize\":100,\"total\":2,\"totalPages\":2,\"hasNext\":true}}");
            }

            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var api = new TongaApiClient(http, new Uri("https://api.test/"));
        var result = await api.GetServersAsync();
        Check(result.Servers.Count == 1 && result.Partial && !string.IsNullOrWhiteSpace(result.Error),
            "partial page result was not reported");
    }

    private static async Task ApiDetail()
    {
        var handler = new StubHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/7"))
            {
                return JsonResponse("{\"data\":{\"id\":7,\"name\":\"Detail\",\"ipAddress\":\"203.0.113.7\",\"port\":25200,\"isproxied\":false}}");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var api = new TongaApiClient(http, new Uri("https://api.test/"));
        var server = await api.GetServerAsync(7);
        Check(server is not null && server.Id == 7 && server.EndpointPort == 25200, "detail endpoint was not parsed");
        Check(await api.GetServerAsync(8) is null, "404 detail should return null");
    }

    private static async Task PublicRoomDetailProjection()
    {
        var handler = new StubHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/7"))
            {
                return JsonResponse(
                    "{\"data\":{\"id\":7,\"name\":\"Detail\"," +
                    "\"rotation\":[{\"map\":\"Levels/MP/MP_Arras/MP_Arras\",\"mode\":\"Conquest0\"}]," +
                    "\"modList\":[{\"name\":\"Test Mod\",\"version\":\"1\"}]," +
                    "\"settings\":{" +
                    "\"misc\":{\"hud\":true,\"friendly fire\":false,\"disable pre-round\":true," +
                    "\"aim assist slowdown\":true,\"kill cam\":true,\"regenerate health\":true," +
                    "\"nametags\":true,\"only squad leader spawn\":false,\"vehicle 3p camera\":true," +
                    "\"reload full mags\":false}," +
                    "\"scales\":{\"ticket count\":1,\"round time limit\":0,\"bullet damage\":1.5," +
                    "\"respawn time\":1,\"vehicle respawn time\":1}," +
                    "\"weapons\":{\"class gadgets\":true,\"explosives\":true,\"smg\":false," +
                    "\"self-loading rifles\":true,\"lmg\":true,\"shotgun\":true," +
                    "\"single-action rifles\":true,\"handgun\":true,\"melee\":true}," +
                    "\"vehicles\":{\"land vehicles\":true,\"air vehicles\":true}," +
                    "\"kits\":{\"scouts\":true,\"support\":true,\"assault\":true,\"medic\":true}}," +
                    "\"playerList\":[{\"name\":\"Alpha\",\"team\":1},{\"name\":\"Bravo\",\"team\":2}]}}");
            }

            if (request.RequestUri!.AbsolutePath.EndsWith("/9"))
            {
                return JsonResponse(
                    "{\"data\":{\"id\":9,\"name\":\"Nested\",\"details\":{" +
                    "\"settings\":{\"misc\":{\"hud\":true}}," +
                    "\"playerList\":[{\"name\":\"NestedPlayer\",\"team\":2}]}}}");
            }
            if (request.RequestUri!.AbsolutePath.EndsWith("/10"))
            {
                return JsonResponse(
                    "{\"data\":{\"id\":10,\"name\":\"Legacy\",\"rotation\":\"legacy rotation\",\"modList\":\"legacy mods\"}}");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var api = new TongaApiClient(http, new Uri("https://api.test/"));
        var server = await api.GetServerAsync(7);
        Check(server is not null && server.EffectiveSettings is not null, "public detail settings were not parsed");
        Check(server!.Rotation.ValueKind == JsonValueKind.Array && server.ModList.ValueKind == JsonValueKind.Array,
            "detail rotation/modList arrays must stay compatible with room parsing");
        var legacyShape = await api.GetServerAsync(10);
        Check(legacyShape?.Rotation.GetString() == "legacy rotation" && legacyShape.ModList.GetString() == "legacy mods",
            "legacy string rotation/modList values must also remain accepted");
        Check(server!.EffectivePlayerList.Count == 2, "public player list was not parsed");
        Check(server.EffectivePlayerList[0].Name == "Alpha" && server.EffectivePlayerList[0].Team == 1,
            "player name/team was not retained");

        var settings = server.EffectiveSettings!;
        var hud = ServerSettingsCatalog.ByKey["GameSettings.EnableHUD"];
        Check(PublicRoomSettingsCatalog.TryGetBoolean(settings, hud, out var hudEnabled) && hudEnabled,
            "public HUD boolean must be read without runtime inversion");
        var friendlyFire = ServerSettingsCatalog.ByKey["GameSettings.EnableFriendlyFire"];
        Check(PublicRoomSettingsCatalog.TryGetBoolean(settings, friendlyFire, out var friendlyEnabled) && !friendlyEnabled,
            "public boolean false value was lost");
        var tickets = ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey];
        Check(PublicRoomSettingsCatalog.TryGetPercent(settings, tickets, out var ticketPercent) && ticketPercent == 100,
            "public factor scale was not converted to percent");
        var damage = ServerSettingsCatalog.ByKey["GameSettings.Generic_SetBulletDamageScale"];
        Check(PublicRoomSettingsCatalog.TryGetPercent(settings, damage, out var damagePercent) && damagePercent == 150,
            "fractional public scale was not rounded to percent");
        Check(settings.TryGetBoolean("misc", "disable pre-round", out var preRound) && preRound,
            "public disable pre-round field was not read");
        Check(PublicRoomSettingsCatalog.All.Count == 31, "confirmed public rule alias count changed");
        Check(PublicRoomSettingsCatalog.All.All(binding =>
                  binding.Definition.LegacyRuntimeKey == binding.GroupKey + "/" + binding.FieldKey &&
                  ServerSettingsCatalog.ByKey.ContainsKey(binding.Definition.Key)),
            "public bindings must reuse confirmed launcher aliases");
        var gadgets = ServerSettingsCatalog.ByKey["GameSettings.Gadgets_EnableGadgets"];
        var explosives = ServerSettingsCatalog.ByKey["GameSettings.Gadgets_EnableExplosives"];
        Check(PublicRoomSettingsCatalog.TryGetBoolean(settings, gadgets, out var gadgetsEnabled) && gadgetsEnabled &&
              PublicRoomSettingsCatalog.TryGetBoolean(settings, explosives, out var explosivesEnabled) && explosivesEnabled,
            "Tonga fields must map into the launcher's Gadgets group by setting semantics, not source group name");

        var columns = RoomRulePresentation.ForPublicSettings(settings);
        var rows = columns.Left.Concat(columns.Right).SelectMany(group => group.Rules).ToList();
        Check(columns.Left.Count == 3 && columns.Right.Count == 3 &&
              columns.Left.Concat(columns.Right).Select(group => group.Title)
                  .SequenceEqual(new[] { "兵种", "配备", "其他", "规则", "载具", "武器" }),
            "public projection must use the launcher BFV groups in display order");
        Check(rows.Count == 49 && rows.Select(row => row.Key).SequenceEqual(ServerSettingsCatalog.All.Select(d => d.Key)),
            "public projection must retain all 49 launcher keys");
        Check(rows.Count(row => row.IsKnown) == 29,
            "the sample directory response should populate the 29 available confirmed aliases");
        Check(rows.Single(row => row.Key == hud.Key) is { Value: "启用", IsKnown: true } &&
              rows.Single(row => row.Key == friendlyFire.Key) is { Value: "禁用", IsKnown: true },
            "launcher keyed boolean values must be projected in launcher units");
        Check(rows.Single(row => row.Key == tickets.Key) is { Value: "100%", IsKnown: true } &&
              rows.Single(row => row.Key == damage.Key) is { Value: "150%", IsKnown: true },
            "launcher keyed percentage values must be projected");
        var missingRow = rows.Single(row => row.Key == "GameSettings.Generic_EnableAimAssistRotation");
        Check(missingRow is { Value: "——", IsKnown: false },
            "a launcher rule absent from Tonga must be shown as an em dash");
        Check(rows.Single(row => row.Key == gadgets.Key).IsKnown &&
              rows.Single(row => row.Key == explosives.Key).IsKnown &&
              rows.Single(row => row.Key == "GameSettings.Generic_EnableAssaultRifles").Value == "——",
            "mapped gadget values and unavailable BFV weapon rows must be distinguished");
        var noDetail = RoomRulePresentation.ForPublicSettings(null);
        Check(noDetail.Left.Concat(noDetail.Right).SelectMany(group => group.Rules)
                  .All(row => row.Value == "——" && !row.IsKnown),
            "without public detail every launcher rule must stay unknown");

        var roundTime = ServerSettingsCatalog.ByKey[ServerSettingsCatalog.RoundTimeLimitKey];
        foreach (var percent in new[] { 0, 100, 300, 500 })
        {
            settings.Scales!["round time limit"] = percent;
            Check(PublicRoomSettingsCatalog.TryGetPercent(settings, roundTime, out var actual) && actual == percent,
                "public round time uses direct percentages through 500 percent");
        }
        foreach (var invalid in new[] { -1d, 501d, double.NaN, double.PositiveInfinity })
        {
            settings.Scales!["round time limit"] = invalid;
            Check(!PublicRoomSettingsCatalog.TryGetPercent(settings, roundTime, out _),
                "invalid public round-time values must stay unavailable");
        }
        settings.Scales!["ticket count"] = 3;
        Check(PublicRoomSettingsCatalog.TryGetPercent(settings, tickets, out var maximumTickets) && maximumTickets == 300,
            "ticket counts remain scale factors");
        settings.Weapons!["single-action rifles"] = false;
        var boltAction = ServerSettingsCatalog.ByKey["GameSettings.Generic_EnableSingleActionRifles"];
        Check(PublicRoomSettingsCatalog.TryGetBoolean(settings, boltAction, out var boltEnabled) && !boltEnabled,
            "published bolt-action rifle restrictions must be displayed");

        var profile = ServerSettingsProfile.CreateDefault();
        profile.SetBoolean(hud, false);
        profile.SetPercent(tickets, 137);
        var lanColumns = RoomRulePresentation.ForProfile(profile);
        var lanRows = lanColumns.Left.Concat(lanColumns.Right).SelectMany(group => group.Rules).ToList();
        Check(lanRows.Count == 49 && lanRows.All(row => row.IsKnown),
            "a LAN rule snapshot must fill all 49 launcher rows directly by key");
        Check(lanRows.Single(row => row.Key == hud.Key).Value == "禁用" &&
              lanRows.Single(row => row.Key == tickets.Key).Value == "137%",
            "LAN rules must use launcher values without Tonga key/unit translation");
        var missingLan = RoomRulePresentation.ForProfile(null);
        Check(missingLan.Left.Concat(missingLan.Right).SelectMany(group => group.Rules)
                  .All(row => row.Value == "——" && !row.IsKnown),
            "a missing LAN rule snapshot must display em dashes");

        var nested = await api.GetServerAsync(9);
        Check(nested is not null && nested.EffectiveSettings is not null && nested.EffectivePlayerList.Count == 1,
            "nested details fallback was not parsed");
        Check(PublicRoomSettingsCatalog.TryGetBoolean(nested!.EffectiveSettings, hud, out var nestedHud) && nestedHud,
            "nested settings fallback value was wrong");
    }

    private static async Task PublicRoomDetailPlayerListCompatibility()
    {
        var handler = new StubHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/62680"))
            {
                return JsonResponse(
                    "{\"data\":{\"id\":62680,\"name\":\"Password Room\",\"password\":true," +
                    "\"playerList\":\"\",\"details\":{\"playerList\":\"\"}}}");
            }
            if (request.RequestUri!.AbsolutePath.EndsWith("/12"))
            {
                return JsonResponse(
                    "{\"data\":{\"id\":12,\"name\":\"Nested\",\"playerList\":\"\",\"details\":{" +
                    "\"playerList\":[{\"name\":\"NestedPlayer\",\"team\":2}]}}}");
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var api = new TongaApiClient(http, new Uri("https://api.test/"));

        var empty = await api.GetServerAsync(62680);
        Check(empty is not null && empty.Password && empty.EffectivePlayerList.Count == 0,
            "an empty-string player list must not fail the detail; the password flag must stay readable");

        var nested = await api.GetServerAsync(12);
        Check(nested is not null && nested.EffectivePlayerList.Count == 1 &&
              nested.EffectivePlayerList[0].Name == "NestedPlayer" && nested.EffectivePlayerList[0].Team == 2,
            "an empty top-level player list must still fall back to a nested array");
    }

    private static async Task ApiDetailIdentity()
    {
        var handler = new StubHandler(request => request.RequestUri!.AbsolutePath.EndsWith("/9")
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : JsonResponse(request.RequestUri.AbsolutePath.EndsWith("/8") ? "{\"data\":null}" : "{\"data\":{\"id\":999}}"));
        using var http = new HttpClient(handler);
        var api = new TongaApiClient(http, new Uri("https://api.test/"));
        foreach (var id in new[] { 7, 8 })
        {
            var rejected = false;
            try { await api.GetServerAsync(id); }
            catch (TongaApiException) { rejected = true; }
            Check(rejected, "invalid detail identity/shape must be rejected without reporting a room offline");
        }
        Check(await api.GetServerAsync(9) is null, "HTTP 404 remains an unavailable room");
    }

    private static async Task ApiFailure()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var api = new TongaApiClient(http, new Uri("https://api.test/"));
        var thrown = false;
        try
        {
            await api.GetServersAsync();
        }
        catch (TongaApiException)
        {
            thrown = true;
        }

        Check(thrown, "first-page HTTP failure did not throw TongaApiException");
    }

    private static Task TcpListenerLookup()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var ports = TcpListenerTable.GetListeningPorts(Environment.ProcessId);
            Check(ports.Contains(port), $"listener port {port} was not found for this process");
        }
        finally
        {
            listener.Stop();
        }

        return Task.CompletedTask;
    }

    private static async Task RconHappyPath()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var keepaliveSeen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var consoleSeen = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        var serverTask = Task.Run(async () =>
        {
            using var socket = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
            using var stream = socket.GetStream();
            var auth = await ReadFrameAsync(stream);
            if (auth is null || (string?)auth["command"] != "authenticate")
                throw new InvalidOperationException("server did not receive authenticate");
            if ((string?)auth["m_Password"] != RconCommands.HashRconPassword("secret"))
                throw new InvalidOperationException("server received wrong password hash");

            await WriteFrameAsync(stream, new JsonObject { ["server"] = new JsonObject { ["m_ServerName"] = "Test" } });
            await WriteFrameAsync(stream, new JsonObject { ["rotation"] = new JsonArray() });
            await WriteFrameAsync(stream, new JsonObject { ["settings"] = new JsonObject() });

            while (true)
            {
                var command = await ReadFrameAsync(stream);
                if (command is null)
                    break;
                var name = (string?)command["command"];
                if (name == "keepalive")
                    keepaliveSeen.TrySetResult(true);
                else if (name == "consolecmd")
                {
                    consoleSeen.TrySetResult((string?)command["m_Value"] ?? string.Empty);
                    await WriteFrameAsync(stream, new JsonObject { ["command"] = "console-result", ["ok"] = true });
                }
            }
        });

        await using var rcon = await RconClient.ConnectAsync(
            "127.0.0.1", port, "secret", CancellationToken.None, TimeSpan.FromMilliseconds(100));
        await rcon.SendAsync(RconCommands.ConsoleCommand("echo test"), CancellationToken.None);
        await consoleSeen.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await keepaliveSeen.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Check(consoleSeen.Task.Result == "echo test", "console command value did not round-trip");
        await Task.WhenAny(serverTask, Task.Delay(1000));
    }

    private static async Task RconAuthMessageHandler()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var greetingKeys = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
        var firstGreetingSeen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var greetingSeen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var afterConnectSeen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var afterHandlerFailureSeen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handlerFailureNoticed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var eventAfterConnectSeen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var connectReturned = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var serverTask = Task.Run(async () =>
        {
            using var socket = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
            using var stream = socket.GetStream();
            var auth = await ReadFrameAsync(stream);
            if (auth is null || (string?)auth["command"] != "authenticate")
                throw new InvalidOperationException("server did not receive authenticate");
            if ((string?)auth["m_Password"] != RconCommands.HashRconPassword("secret"))
                throw new InvalidOperationException("server received wrong password hash");

            await WriteFrameAsync(stream, new JsonObject { ["server"] = new JsonObject { ["m_ServerName"] = "Test" } });
            await WriteFrameAsync(stream, new JsonObject { ["rotation"] = new JsonArray() });
            await WriteFrameAsync(stream, new JsonObject { ["settings"] = new JsonObject { ["phase"] = "greeting" } });
            await connectReturned.Task.WaitAsync(TimeSpan.FromSeconds(5));

            await WriteFrameAsync(stream, new JsonObject { ["settings"] = new JsonObject { ["phase"] = "after-connect" } });
            await WriteFrameAsync(stream, new JsonObject { ["command"] = "explode" });
            await WriteFrameAsync(stream, new JsonObject { ["command"] = "after-throw" });

            while (true)
            {
                var command = await ReadFrameAsync(stream);
                if (command is null)
                    break;
            }
        });

        await using (var rcon = await RconClient.ConnectAsync(
            "127.0.0.1", port, "secret", CancellationToken.None,
            keepAliveInterval: TimeSpan.FromSeconds(1),
            authTimeout: TimeSpan.FromSeconds(3),
            messageHandler: message =>
            {
                if (message.Payload["server"] is JsonObject server &&
                    (string?)server["m_ServerName"] == "Test")
                {
                    firstGreetingSeen.TrySetResult(true);
                    greetingKeys.TryAdd("server", 0);
                }
                else if (message.Payload["rotation"] is JsonArray)
                {
                    greetingKeys.TryAdd("rotation", 0);
                }
                else if (message.Payload["settings"] is JsonObject settings)
                {
                    var phase = (string?)settings["phase"];
                    if (phase == "greeting")
                        greetingKeys.TryAdd("settings", 0);
                    else if (phase == "after-connect")
                        afterConnectSeen.TrySetResult(true);
                }

                if (greetingKeys.Count == 3)
                    greetingSeen.TrySetResult(true);
                if (message.Command == "after-throw")
                    afterHandlerFailureSeen.TrySetResult(true);
                if (message.Command == "explode")
                    throw new InvalidOperationException("boom");
            }))
        {
            Check(firstGreetingSeen.Task.IsCompleted,
                "the first greeting was not handled while ConnectAsync was still running");
            rcon.Notice += notice =>
            {
                if (notice.Contains("Message handler failed", StringComparison.Ordinal))
                    handlerFailureNoticed.TrySetResult(true);
            };
            rcon.MessageReceived += message =>
            {
                if (message.Command == "after-throw")
                    eventAfterConnectSeen.TrySetResult(true);
            };
            connectReturned.TrySetResult(true);

            await Task.WhenAll(
                    greetingSeen.Task,
                    afterConnectSeen.Task,
                    afterHandlerFailureSeen.Task,
                    handlerFailureNoticed.Task,
                    eventAfterConnectSeen.Task)
                .WaitAsync(TimeSpan.FromSeconds(5));

            Check(greetingKeys.Count == 3,
                "greeting frames sent during authentication were not all handled");
            Check(rcon.IsAuthenticated,
                "the control connection should remain authenticated after a handler failure");
        }

        await Task.WhenAny(serverTask, Task.Delay(1000));
        if (serverTask.IsFaulted)
            await serverTask;
    }

    private static async Task RconAuthFailure()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var serverTask = Task.Run(async () =>
        {
            using var socket = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
            using var stream = socket.GetStream();
            await ReadFrameAsync(stream);
            await WriteFrameAsync(stream, new JsonObject { ["command"] = "autherror" });
        });

        var rejected = false;
        try
        {
            await using var ignored = await RconClient.ConnectAsync(
                "127.0.0.1", port, "wrong-password", CancellationToken.None, TimeSpan.FromSeconds(1));
        }
        catch (RconAuthenticationException)
        {
            rejected = true;
        }

        Check(rejected, "autherror was not surfaced as an authentication failure");
        await Task.WhenAny(serverTask, Task.Delay(1000));

        using var silentListener = new TcpListener(IPAddress.Loopback, 0);
        silentListener.Start();
        var silentPort = ((IPEndPoint)silentListener.LocalEndpoint).Port;
        var silentServerTask = Task.Run(async () =>
        {
            using var socket = await silentListener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
            using var stream = socket.GetStream();
            await ReadFrameAsync(stream);
            await stream.ReadAsync(new byte[1]);
        });

        var timedOut = false;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await using var ignored = await RconClient.ConnectAsync(
                "127.0.0.1", silentPort, "secret", CancellationToken.None,
                TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(150));
        }
        catch (RconConnectionException ex)
        {
            timedOut = ex.Message.Contains("0.15 seconds", StringComparison.Ordinal);
        }

        stopwatch.Stop();
        Check(timedOut, "a configured RCON auth timeout must be reported as a connection timeout");
        Check(stopwatch.Elapsed < TimeSpan.FromSeconds(3), "the configured RCON auth timeout was not honored");
        await Task.WhenAny(silentServerTask, Task.Delay(1000));
    }

    private static Task InjectionValidation()
    {
        var missing = DllInjector.EnsureInjected(0, "");
        Check(missing.Outcome == InjectionOutcome.InvalidArguments, "empty injection input was not rejected");
        var missingFile = DllInjector.EnsureInjected(123456, Path.Combine(Path.GetTempPath(), "definitely-not-present.dll"));
        Check(missingFile.Outcome == InjectionOutcome.InvalidArguments, "missing DLL was not rejected");
        return Task.CompletedTask;
    }

    private static Task CurrentProcessModuleState()
    {
        using var process = Process.GetCurrentProcess();
        Check(BfvLocator.GetTongaModuleState(process) == TongaModuleState.NotLoaded,
            "this test process must not have Tonga.dll loaded");
        Check(BfvLocator.HasLoadedModule(process, "kernel32.dll"),
            "the current process should have kernel32.dll loaded");
        Check(!BfvLocator.HasLoadedModule(process, "Tonga.dll"),
            "the current process should not have Tonga.dll loaded");
        Check(ProcessModuleProbe.TryHasModule(process, "kernel32.dll", out var probeLoaded) && probeLoaded,
            "the module probe should report a module present in the current process");
        Check(ProcessModuleProbe.TryHasModule(process, "Tonga.dll", out var probeNotLoaded) && !probeNotLoaded,
            "the module probe should report Tonga.dll absent in the current process");
        Check(ProcessModuleProbe.TryHasModules(process, new[] { "kernel32.dll", "Tonga.dll" }, out var probeStates) &&
              probeStates.Length == 2 && probeStates[0] && !probeStates[1],
            "the combined module probe should read several module states in one pass");
        return Task.CompletedTask;
    }

    private static Task LaunchMethodOptions()
    {
        Check(BfvLaunchOptions.DefaultSettingValue == "steam",
            "Steam must be the default launch method");
        Check(BfvLaunchOptions.SteamUri == "steam://run/1238810" &&
              BfvLaunchOptions.SteamUri == "steam://run/" + BfvLaunchOptions.SteamAppId,
            "the Steam launch URI must use the tested run URL");
        Check(BfvLaunchOptions.EaUri == "origin://launchgame/196216",
            "the EA launch URI must use the configured Origin content id");
        Check(BfvLaunchOptions.Normalize(null) == BfvLaunchMethod.Steam &&
              BfvLaunchOptions.Normalize("") == BfvLaunchMethod.Steam &&
              BfvLaunchOptions.Normalize("steam") == BfvLaunchMethod.Steam &&
              BfvLaunchOptions.Normalize("EA") == BfvLaunchMethod.Ea &&
              BfvLaunchOptions.Normalize(" manual ") == BfvLaunchMethod.Steam,
            "launch method normalization must default unknown values to Steam");
        Check(BfvLaunchOptions.ToSettingValue(BfvLaunchMethod.Steam) == "steam" &&
              BfvLaunchOptions.ToSettingValue(BfvLaunchMethod.Ea) == "ea" &&
              BfvLaunchOptions.NormalizeSettingValue("EA") == "ea",
            "launch method setting values must round-trip in a stable form");
        Check(BfvLaunchOptions.GetUri(BfvLaunchMethod.Steam) == BfvLaunchOptions.SteamUri &&
              BfvLaunchOptions.GetUri(BfvLaunchMethod.Ea) == BfvLaunchOptions.EaUri,
            "the selected launch method must map to the matching official URI");
        Check(BfvLaunchOptions.ResolveForInstall(BfvLaunchMethod.Steam, BfvInstallKind.Steam) == BfvLaunchMethod.Steam &&
              BfvLaunchOptions.ResolveForInstall(BfvLaunchMethod.Steam, BfvInstallKind.Unknown) == BfvLaunchMethod.Steam &&
              BfvLaunchOptions.ResolveForInstall(BfvLaunchMethod.Steam, BfvInstallKind.Ea) == BfvLaunchMethod.Ea &&
              BfvLaunchOptions.ResolveForInstall(BfvLaunchMethod.Ea, BfvInstallKind.Steam) == BfvLaunchMethod.Ea,
            "EA installations must fall back from the Steam default while explicit EA selection is preserved");
        Check(BfvLaunchOptions.ResolveForInstall(BfvLaunchMethod.Steam, BfvInstallKind.Epic) == BfvLaunchMethod.Ea &&
              BfvLaunchOptions.ResolveForSettings(BfvLaunchMethod.Steam, BfvInstallKind.Epic, null) == BfvLaunchMethod.Ea &&
              BfvLaunchOptions.ResolveForInstall(BfvLaunchMethod.Ea, BfvInstallKind.Epic) == BfvLaunchMethod.Ea &&
              BfvLaunchOptions.ResolveForInstall(BfvLaunchMethod.Custom, BfvInstallKind.Epic) == BfvLaunchMethod.Custom,
            "Epic installations must use the EA launch protocol while explicit choices are preserved");
        Check(!BfvLaunchOptions.IsSelectable(BfvLaunchMethod.Steam, BfvInstallKind.Ea) &&
              BfvLaunchOptions.IsSelectable(BfvLaunchMethod.Ea, BfvInstallKind.Ea) &&
              BfvLaunchOptions.IsSelectable(BfvLaunchMethod.Steam, BfvInstallKind.Unknown),
            "Steam launch must be disabled for EA while Steam and unknown installations keep it");
        Check(!BfvLaunchOptions.IsSelectable(BfvLaunchMethod.Steam, BfvInstallKind.Epic) &&
              BfvLaunchOptions.IsSelectable(BfvLaunchMethod.Ea, BfvInstallKind.Epic) &&
              !BfvLaunchOptions.IsSteamLaunchAvailable(BfvInstallKind.Epic) &&
              BfvLaunchOptions.IsSteamLaunchAvailable(BfvInstallKind.Steam) &&
              BfvLaunchOptions.IsSteamLaunchAvailable(BfvInstallKind.Unknown),
            "Epic installations must keep the same Steam availability rules as EA installations");
        return Task.CompletedTask;
    }

    private static Task CustomLaunchMethodOptions()
    {
        Check(BfvLaunchOptions.CustomSettingValue == "custom" &&
              BfvLaunchOptions.Normalize("custom") == BfvLaunchMethod.Custom &&
              BfvLaunchOptions.Normalize("CUSTOM") == BfvLaunchMethod.Custom &&
              BfvLaunchOptions.Normalize(" manual ") == BfvLaunchMethod.Steam,
            "custom launch method normalization must preserve Steam and EA defaults");
        Check(BfvLaunchOptions.ToSettingValue(BfvLaunchMethod.Custom) == "custom" &&
              BfvLaunchOptions.NormalizeSettingValue("custom") == "custom",
            "the custom launch setting value must round-trip");
        Check(BfvLaunchOptions.IsValidCustomUri("steam://run/1238810") &&
              BfvLaunchOptions.IsValidCustomUri("origin://launchgame/196216") &&
              BfvLaunchOptions.IsValidCustomUri("https://example.test/launch?x=1") &&
              BfvLaunchOptions.IsValidCustomUri(" steam://custom "),
            "valid protocol URIs must be accepted as custom launch URIs");
        Check(!BfvLaunchOptions.IsValidCustomUri(null) &&
              !BfvLaunchOptions.IsValidCustomUri("") &&
              !BfvLaunchOptions.IsValidCustomUri("bfv.exe") &&
              !BfvLaunchOptions.IsValidCustomUri(@"C:\Games\bfv.exe") &&
              !BfvLaunchOptions.IsValidCustomUri("file:///C:/Games/bfv.exe") &&
              !BfvLaunchOptions.IsValidCustomUri("steam://run/1238810 extra") &&
              !BfvLaunchOptions.IsValidCustomUri("steam://跑"),
            "custom launch URIs must be ASCII scheme URIs without file paths or whitespace");
        Check(BfvLaunchOptions.NormalizeCustomUri(" steam://custom ") == "steam://custom",
            "custom launch URIs must normalize by trimming outer whitespace");
        Check(BfvLaunchOptions.GetUri(BfvLaunchMethod.Custom, "steam://custom") == "steam://custom" &&
              BfvLaunchOptions.GetDisplayName(BfvLaunchMethod.Custom) == "Custom",
            "a configured custom method must expose its URI and a stable fallback display name");
        Check(BfvLaunchOptions.ResolveForInstall(BfvLaunchMethod.Custom, BfvInstallKind.Ea) == BfvLaunchMethod.Custom &&
              BfvLaunchOptions.ResolveForSettings(BfvLaunchMethod.Custom, BfvInstallKind.Unknown, "steam://custom") == BfvLaunchMethod.Custom &&
              BfvLaunchOptions.ResolveForSettings(BfvLaunchMethod.Custom, BfvInstallKind.Unknown, "not-a-uri") == BfvLaunchMethod.Steam &&
              BfvLaunchOptions.ResolveForSettings(BfvLaunchMethod.Custom, BfvInstallKind.Ea, "not-a-uri") == BfvLaunchMethod.Ea,
            "custom launch configuration must fall back safely when its URI is invalid");
        return Task.CompletedTask;
    }

    private static Task BfvInstallKindClassification()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotInstallKindTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var steamDirectory = Path.Combine(root, "SteamLibrary", "steamapps", "common", "Battlefield V");
            var eaDirectory = Path.Combine(root, "EA Games", "Battlefield V");
            var epicDirectory = Path.Combine(root, "Epic Games", "Battlefield V");
            var otherDirectory = Path.Combine(root, "Other", "Battlefield V");
            Directory.CreateDirectory(steamDirectory);
            Directory.CreateDirectory(eaDirectory);
            Directory.CreateDirectory(epicDirectory);
            Directory.CreateDirectory(otherDirectory);
            var steamBfv = Path.Combine(steamDirectory, "bfv.exe");
            var eaBfv = Path.Combine(eaDirectory, "bfv.exe");
            var epicBfv = Path.Combine(epicDirectory, "bfv.exe");
            var otherBfv = Path.Combine(otherDirectory, "bfv.exe");
            File.WriteAllText(steamBfv, "placeholder");
            File.WriteAllText(eaBfv, "placeholder");
            File.WriteAllText(epicBfv, "placeholder");
            File.WriteAllText(otherBfv, "placeholder");

            Check(BfvLocator.ClassifyInstallKind(steamBfv, new[] { steamDirectory }, Array.Empty<string>()) == BfvInstallKind.Steam,
                "a Steam candidate directory must classify as a Steam installation");
            Check(BfvLocator.ClassifyInstallKind(eaBfv, new[] { steamDirectory }, new[] { eaDirectory }) == BfvInstallKind.Ea,
                "an EA candidate directory must classify as an EA installation");
            Check(BfvLocator.ClassifyInstallKind(epicBfv, new[] { steamDirectory }, new[] { eaDirectory }, new[] { epicDirectory }) == BfvInstallKind.Epic,
                "an Epic candidate directory must classify as an Epic installation");
            Check(BfvLocator.ClassifyInstallKind(steamBfv, new[] { steamDirectory }, new[] { eaDirectory }) == BfvInstallKind.Steam,
                "a Steam match must take precedence when both candidate lists contain the path");
            Check(BfvLocator.ClassifyInstallKind(steamBfv, new[] { steamDirectory }, new[] { eaDirectory }, new[] { epicDirectory }) == BfvInstallKind.Steam &&
                  BfvLocator.ClassifyInstallKind(eaBfv, new[] { steamDirectory }, new[] { eaDirectory }, new[] { epicDirectory }) == BfvInstallKind.Ea,
                "Steam and EA matches must keep precedence over an Epic candidate list");
            Check(BfvLocator.ClassifyInstallKind(otherBfv, new[] { steamDirectory }, new[] { eaDirectory }) == BfvInstallKind.Unknown,
                "an unmatched path must remain an unknown installation kind");
            Check(BfvLocator.ClassifyInstallKind(epicBfv, new[] { steamDirectory }, new[] { eaDirectory }) == BfvInstallKind.Unknown,
                "an Epic path without Epic candidates must remain unknown");
            Check(BfvLocator.ClassifyInstallKind(Path.Combine(steamDirectory, "missing.exe"), new[] { steamDirectory }, new[] { eaDirectory }) == BfvInstallKind.Unknown,
                "a missing bfv.exe must not be classified");
            Check(BfvLocator.ClassifyInstallKind(steamBfv, Array.Empty<string>(), Array.Empty<string>()) == BfvInstallKind.Unknown,
                "an empty candidate list must classify as unknown");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static Task PendingLaunchReuse()
    {
        var tracker = new PendingLaunchRequest();
        var now = new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc);
        Check(!tracker.HasPending, "a new launch tracker should not contain a pending request");
        Check(!tracker.TryBeginReuse(now, TimeSpan.FromMinutes(3), out _),
            "an empty launch tracker should not reuse a request");

        tracker.RecordRequested(now, BfvLaunchMethod.Steam);
        Check(tracker.HasPending && tracker.RequestedAtUtc == now && tracker.Method == BfvLaunchMethod.Steam,
            "the tracker should retain the launch request time in UTC and its launch method");
        Check(tracker.TryBeginReuse(now.AddSeconds(65), TimeSpan.FromMinutes(3), out var age) &&
              age == TimeSpan.FromSeconds(65),
            "a retry inside the reuse window should reuse the original launch request");
        Check(tracker.TryBeginReuse(now.AddSeconds(65), TimeSpan.FromMinutes(3), BfvLaunchMethod.Steam, out _),
            "a retry with the same launch method should reuse the original launch request");
        Check(!tracker.TryBeginReuse(now.AddSeconds(65), TimeSpan.FromMinutes(3), BfvLaunchMethod.Ea, out _),
            "a retry with a different launch method must not reuse the original launch request");
        Check(tracker.TryBeginReuse(now.AddMinutes(3), TimeSpan.FromMinutes(3), out _),
            "the reuse window boundary should still be reusable");
        Check(!tracker.TryBeginReuse(now.AddMinutes(3).AddSeconds(1), TimeSpan.FromMinutes(3), out _),
            "a retry after the reuse window should issue a new launch request");

        tracker.Clear();
        Check(!tracker.HasPending && tracker.Method is null,
            "clearing the tracker should remove the pending request and launch method");
        return Task.CompletedTask;
    }

    private static Task ModLaunchArgumentTransport()
    {
        var modDataPath = Path.Combine(Path.GetTempPath(), "Battlefield V", "ModData", "TongaPilot");
        var arguments = BfvLaunchOptions.GetModDataLaunchArguments(modDataPath);
        Check(arguments == "-dataPath \"" + Path.GetFullPath(modDataPath) + "\"",
            "MOD launch arguments must use a quoted absolute data path");
        var encoded = Uri.EscapeDataString(arguments);
        Check(BfvLaunchOptions.GetUriWithLaunchArguments(BfvLaunchMethod.Steam, null, arguments) ==
              BfvLaunchOptions.SteamUri + "//" + encoded + "/",
            "Steam MOD launch must pass the encoded data path through the official run URI");
        Check(BfvLaunchOptions.GetUriWithLaunchArguments(BfvLaunchMethod.Ea, null, arguments) ==
              "origin2://game/launch/?offerIds=196216&autoDownload=1&cmdParams=" + encoded,
            "EA MOD launch must pass the encoded data path through the EA launch URI");
        Check(BfvLaunchOptions.SupportsLaunchArguments(BfvLaunchMethod.Steam) &&
              BfvLaunchOptions.SupportsLaunchArguments(BfvLaunchMethod.Ea),
            "Steam and EA must support launch arguments");
        Check(BfvLaunchOptions.SupportsLaunchArguments(
                  BfvLaunchMethod.Custom, "steam://run/1238810"),
            "a Steam custom URI may forward MOD arguments");
        Check(BfvLaunchOptions.SupportsLaunchArguments(
                  BfvLaunchMethod.Custom, "origin2://game/launch/?offerIds=196216"),
            "an EA custom URI may forward MOD arguments");
        Check(!BfvLaunchOptions.SupportsLaunchArguments(
                  BfvLaunchMethod.Custom, "https://example.test/launcher"),
            "an unrelated custom URI must not forward MOD arguments");

        var now = new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc);
        var tracker = new PendingLaunchRequest();
        tracker.RecordRequested(now, BfvLaunchMethod.Steam, "-dataPath \"C:\\Mods\\A\"");
        Check(tracker.LaunchArguments == "-dataPath \"C:\\Mods\\A\"" &&
              tracker.TryBeginReuse(now.AddSeconds(5), TimeSpan.FromMinutes(3),
                  BfvLaunchMethod.Steam, "-dataPath \"C:\\Mods\\A\"", out _),
            "the pending launch must retain and match its MOD data path");
        Check(!tracker.TryBeginReuse(now.AddSeconds(5), TimeSpan.FromMinutes(3),
                  BfvLaunchMethod.Steam, "-dataPath \"C:\\Mods\\B\"", out _),
            "a different MOD data path must not reuse the pending launch");
        tracker.Clear();
        Check(tracker.LaunchArguments is null, "clearing the tracker must clear the launch arguments");
        return Task.CompletedTask;
    }

    private static Task ModPackageHeaderMetadata()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotModPackageTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            foreach (var formatVersion in new uint[] { 5, 6 })
            {
                var path = Path.Combine(root, $"metadata-v{formatVersion}.fbmod");
                WriteModPackage(path, formatVersion, "Sample MOD", "Author", "Vehicles",
                    "2026.12", "Description", "https://example.test/mod");
                var metadata = ModPackageReader.ReadMetadata(path);
                Check(metadata.FormatVersion == formatVersion &&
                      metadata.Title == "Sample MOD" &&
                      metadata.Author == "Author" &&
                      metadata.Category == "Vehicles" &&
                      metadata.Version == "2026.12" &&
                      metadata.Description == "Description" &&
                      metadata.ModPageLink == "https://example.test/mod",
                    $"V{formatVersion} MOD metadata did not round-trip");
            }

            var icon = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
            var iconPath = Path.Combine(root, "icon.fbmod");
            WriteModPackage(iconPath, 5, "Icon MOD", "Author", "Vehicles", "3", "Description", "", icon: icon);
            var iconMetadata = ModPackageReader.ReadMetadata(iconPath);
            Check(iconMetadata.IconData is not null && iconMetadata.IconData.SequenceEqual(icon),
                "a V5 MOD icon resource must round-trip without changing the metadata");

            var wrongProfile = Path.Combine(root, "wrong-profile.fbmod");
            WriteRawModHeader(wrongProfile, 5, "bfv-other", "x", "a", "c", "1", "d", "l");
            var rejected = false;
            try { _ = ModPackageReader.ReadMetadata(wrongProfile); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "a MOD for another game profile must be rejected");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static Task LocalModCatalogSearch()
    {
        var vehicles = new InstalledMod
        {
            Id = "vehicle-id",
            Name = "vehicle-pack.fbmod",
            Title = "Vehicle Pack",
            Author = "Alpha Studio",
            Category = "Vehicles"
        };
        var hud = new InstalledMod
        {
            Id = "hud-id",
            Name = "hud-refresh.fbmod",
            Title = "HUD Refresh",
            Author = "Beta Author",
            Category = "Interface"
        };
        var support = new InstalledMod
        {
            Id = "support-id",
            Name = "support-tools.fbmod",
            Title = "Support Tools",
            Author = "Alpha Studio",
            Category = "Gameplay"
        };
        var mods = new[] { vehicles, hud, support };

        Check(LocalModSearch.Matches(vehicles, "  alpha studio  "),
            "local MOD search must trim and match author case-insensitively");
        Check(LocalModSearch.Matches(vehicles, "VEHICLES") &&
              LocalModSearch.Matches(vehicles, "vehicle-pack.fbmod"),
            "local MOD search must match category and file name");
        Check(!LocalModSearch.Matches(hud, "vehicle"),
            "local MOD search must not match unrelated entries");
        Check(LocalModSearch.Filter(mods, "   ").Count() == mods.Length &&
              LocalModSearch.Filter(mods, null).Count() == mods.Length,
            "blank local MOD search must keep every entry");
        Check(LocalModSearch.Filter(mods, "alpha").Select(mod => mod.Id)
                  .SequenceEqual(new[] { "vehicle-id", "support-id" }),
            "local MOD search must preserve the catalog order of matching entries");
        Check(LocalModSearch.Filter(mods, "missing").Count() == 0,
            "local MOD search must return no matches for an unknown term");
        return Task.CompletedTask;
    }

    private static Task ModPendingInstallValidation()
    {
        static InstalledMod Mod(
            string id,
            string title,
            string version,
            string? catalogModId = null,
            string? artifactId = null,
            string? fileName = null) => new()
        {
            Id = id,
            Name = fileName ?? id + ".fbmod",
            Title = title,
            Author = "Tester",
            Version = version,
            Sha256 = new string('b', 64),
            Size = 10,
            CatalogOrigin = catalogModId is null
                ? null
                : new ModCatalogOrigin
                {
                    ModId = catalogModId,
                    ArtifactId = artifactId!,
                    Version = version,
                    SnapshotRevision = new string('a', 64),
                    ArtifactSha256 = new string('b', 64)
                }
        };

        static ModCatalogDetailSnapshot Detail(
            string modId,
            string artifactId,
            string version,
            params ModCatalogDetailRelation[] relations) => new(
            modId,
            artifactId,
            version,
            new string('a', 64),
            new LocalizedCatalogText(modId, modId),
            new LocalizedCatalogText("summary", "summary"),
            new LocalizedCatalogText("description", "description"),
            "gameplay",
            new LocalizedCatalogText("Gameplay", "Gameplay"),
            Array.Empty<string>(),
            new[] { "Tester" },
            "https://example.test/mod",
            DateTimeOffset.UnixEpoch,
            null,
            null,
            null,
            modId + ".fbmod",
            10,
            new string('b', 64),
            Array.Empty<ModCatalogDetailDependency>())
        {
            CompatibilityVersion = ModCatalogDetailSnapshot.CurrentCompatibilityVersion,
            Relations = relations
        };

        static ModInstallValidationResult Validate(
            params (InstalledMod Mod, ModCatalogDetailSnapshot? Metadata)[] entries) =>
            ModInstallValidator.Validate(entries
                .Select(entry => new ModInstallQueueEntry(entry.Mod, entry.Metadata))
                .ToArray());

        static ModCatalogDetailRelation Relation(
            string kind,
            string modId,
            string artifactId,
            string range,
            string name,
            LocalizedCatalogText? reason = null) =>
            new(kind, modId, artifactId, range, new LocalizedCatalogText(name, name), reason);

        var vehicles = Mod("vehicles", "Vehicles", "3.0.0", "uv-vehicles", "vehicles");
        var support = Mod("support", "Support", "3.0.0", "uv-support", "support");
        var vehiclesDetail = Detail("uv-vehicles", "vehicles", "3.0.0");
        var requiresVehicles = Relation(
            "requires", "uv-vehicles", "vehicles", "=3.0.0", "Vehicles");
        var loadsAfterVehicles = Relation(
            "load-after", "uv-vehicles", "vehicles", "=3.0.0", "Vehicles");
        var supportDetail = Detail(
            "uv-support", "support", "3.0.0", requiresVehicles, loadsAfterVehicles);

        var passing = Validate((vehicles, vehiclesDetail), (support, supportDetail));
        Check(!passing.HasErrors && passing.Issues.Count == 0,
            "a dependency-complete queue in the required load order must pass validation");

        var reversed = Validate((support, supportDetail), (vehicles, vehiclesDetail));
        Check(!reversed.HasErrors &&
              reversed.RequiresConfirmation &&
              reversed.Issues.Any(issue =>
                  issue.Kind == ModInstallIssueKind.LoadAfterViolation &&
                  issue.Severity == ModInstallIssueSeverity.Risk),
            "a load-after violation must require confirmation without hard-blocking the opposite install order");

        var missing = Validate((support, supportDetail));
        Check(!missing.HasErrors &&
              missing.RequiresConfirmation &&
              missing.Issues.Any(issue =>
                  issue.Kind == ModInstallIssueKind.MissingDependency &&
                  issue.Severity == ModInstallIssueSeverity.Risk),
            "a missing required dependency must require confirmation without hard-blocking installation");

        var mismatchDetail = Detail(
            "uv-support",
            "support",
            "3.0.0",
            Relation("requires", "uv-vehicles", "vehicles", "=4.0.0", "Vehicles"));
        var mismatch = Validate((vehicles, vehiclesDetail), (support, mismatchDetail));
        Check(!mismatch.HasErrors &&
              mismatch.RequiresConfirmation &&
              mismatch.Issues.Any(issue =>
                  issue.Kind == ModInstallIssueKind.DependencyVersionMismatch &&
                  issue.Severity == ModInstallIssueSeverity.Risk &&
                  issue.ActualVersion == "3.0.0"),
            "a required dependency with a different version must require confirmation and retain the actual version");

        var incompatibleDetail = Detail(
            "uv-support",
            "support",
            "3.0.0",
            Relation(
                "incompatible",
                "uv-vehicles",
                "vehicles",
                "=3.0.0",
                "Vehicles",
                new LocalizedCatalogText("不能同时启用", "Cannot be enabled together")));
        var incompatible = Validate((vehicles, vehiclesDetail), (support, incompatibleDetail));
        Check(!incompatible.HasErrors &&
              incompatible.RequiresConfirmation &&
              incompatible.Issues.Any(issue =>
                  issue.Kind == ModInstallIssueKind.Incompatible &&
                  issue.Severity == ModInstallIssueSeverity.Risk &&
                  issue.Reason?.Chinese == "不能同时启用"),
            "a declared incompatibility must require confirmation and retain its reason");

        var loadBeforeDetail = Detail(
            "uv-support",
            "support",
            "3.0.0",
            Relation("load-before", "uv-vehicles", "vehicles", "=3.0.0", "Vehicles"));
        var loadBefore = Validate((vehicles, vehiclesDetail), (support, loadBeforeDetail));
        Check(!loadBefore.HasErrors &&
              loadBefore.RequiresConfirmation &&
              loadBefore.Issues.Any(issue =>
                  issue.Kind == ModInstallIssueKind.LoadBeforeViolation &&
                  issue.Severity == ModInstallIssueSeverity.Risk),
            "a load-before violation must require confirmation without hard-blocking the opposite install order");

        var manual = Mod("manual", "Manual Local Plugin", "1.0.0");
        var manualResult = Validate((manual, null));
        Check(!manualResult.HasErrors &&
              manualResult.Issues.Count == 1 &&
              manualResult.Issues[0].Kind == ModInstallIssueKind.MetadataUnavailable &&
              manualResult.Issues[0].Severity == ModInstallIssueSeverity.Warning,
            "a manually imported plugin without catalog metadata must remain installable with a notice");

        var duplicateFile = Validate(
            (Mod("first", "First", "1.0.0", fileName: "shared.fbmod"), null),
            (Mod("second", "Second", "1.0.0", fileName: "shared.fbmod"), null));
        Check(duplicateFile.HasErrors &&
              duplicateFile.Issues.Any(issue =>
                  issue.Kind == ModInstallIssueKind.DuplicateFile &&
                  issue.Severity == ModInstallIssueSeverity.Error),
            "two queued plugins with the same file name must remain a hard error");

        var duplicateIdentity = Validate(
            (Mod("version-a", "Same Plugin", "1.0.0"), null),
            (Mod("version-b", "Same Plugin", "2.0.0"), null));
        Check(duplicateIdentity.HasErrors &&
              duplicateIdentity.Issues.Any(issue =>
                  issue.Kind == ModInstallIssueKind.DuplicateIdentity &&
                  issue.Severity == ModInstallIssueSeverity.Error),
            "two versions of the same plugin must remain a hard error");

        var mixedSeverity = Validate(
            (support, supportDetail),
            (vehicles, vehiclesDetail),
            (Mod("support-copy", "Support", "3.0.0"), null));
        Check(mixedSeverity.HasErrors &&
              mixedSeverity.RequiresConfirmation &&
              mixedSeverity.ErrorCount == 1 &&
              mixedSeverity.RiskCount == 1,
            "hard errors and confirmable risks must remain distinguishable in the same installation set");

        Check(ModVersionConstraint.TryMatch("3.0.0", "*", out var wildcard) && wildcard &&
              ModVersionConstraint.TryMatch("3.0.0", "=3.0.0", out var exact) && exact &&
              ModVersionConstraint.TryMatch("3.5.0", ">=3.0.0, <4.0.0", out var range) && range &&
              ModVersionConstraint.TryMatch("4.0.0", ">=3.0.0, <4.0.0", out var outOfRange) && !outOfRange &&
              ModVersionConstraint.TryMatch("2.9.0", "=2.9.0 || =3.0.0", out var either) && either &&
              ModVersionConstraint.TryMatch("v1", "=1.0.0", out var normalizedRange) && normalizedRange &&
              ModVersionConstraint.TryMatch("1.2", ">=1.2.0, <1.3.0", out var paddedRange) && paddedRange &&
              !ModVersionConstraint.TryMatch("3.0.0", ">=", out _) &&
              !ModVersionConstraint.TryMatch("3.0.0", string.Empty, out _),
            "catalog version ranges must support wildcard, exact, comparison and OR clauses with normalized versions");

        Check(ModVersionCompatibility.TryNormalize("v1", out var normalizedShort) &&
              normalizedShort == "1.0.0" &&
              ModVersionCompatibility.TryNormalize("1.2", out var normalizedPadded) &&
              normalizedPadded == "1.2.0" &&
              ModVersionCompatibility.TryNormalize("V1.2.3+build.7", out var normalizedFull) &&
              normalizedFull == "1.2.3+build.7" &&
              ModVersionCompatibility.AreEquivalent("v1", "1.0.0") &&
              ModVersionCompatibility.AreEquivalent("1.2.3+build.7", "1.2.3") &&
              ModVersionCompatibility.Compare("v2", "1.9.9") > 0 &&
              ModVersionCompatibility.Compare("1.0.0-beta.1", "1.0.0") < 0 &&
              !ModVersionCompatibility.TryNormalize("1.2.3.4", out _),
            "MOD version compatibility must normalize v-prefixed and short versions and follow SemVer precedence");

        var rawVersionTarget = Mod(
            "raw-version-target", "Raw Version Target", "v1", "uv-raw-target", "main");
        var rawVersionTargetDetail = Detail("uv-raw-target", "main", "1.0.0");
        var normalizedDependent = Mod(
            "normalized-dependent", "Normalized Dependent", "1.0.0", "uv-normalized", "main");
        var normalizedDependentDetail = Detail(
            "uv-normalized",
            "main",
            "1.0.0",
            Relation("requires", "uv-raw-target", "main", "=1.0.0", "Raw Version Target"));
        var catalogNormalizedVersion = Validate(
            (rawVersionTarget, rawVersionTargetDetail),
            (normalizedDependent, normalizedDependentDetail));
        Check(!catalogNormalizedVersion.HasErrors,
            "dependency validation must use the catalog-normalized target version instead of the raw package version");

        var normalizedMismatchDetail = Detail(
            "uv-normalized",
            "main",
            "1.0.0",
            Relation("requires", "uv-raw-target", "main", "=2.0.0", "Raw Version Target"));
        var normalizedMismatch = Validate(
            (rawVersionTarget, rawVersionTargetDetail),
            (normalizedDependent, normalizedMismatchDetail));
        Check(normalizedMismatch.Issues.Any(issue =>
                  issue.Kind == ModInstallIssueKind.DependencyVersionMismatch &&
                  issue.ActualVersion == "1.0.0"),
            "dependency mismatch messages must report the catalog-normalized version");
        return Task.CompletedTask;
    }

    private static Task ModLibraryImportAndUpdate()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotModLibraryTests-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(
            Path.Combine(root, "roaming"),
            Path.Combine(root, "local"),
            Path.Combine(root, "launcher"),
            Path.Combine(root, "data"));
        try
        {
            Directory.CreateDirectory(root);
            var sources = Path.Combine(root, "downloads");
            Directory.CreateDirectory(sources);
            var alpha = Path.Combine(sources, "alpha.fbmod");
            var beta = Path.Combine(sources, "beta.fbmod");
            var gamma = Path.Combine(sources, "gamma.fbmod");
            var alphaIcon = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
            var alphaUpdatedIcon = alphaIcon.Concat(new byte[] { 0 }).ToArray();
            WriteModPackage(alpha, 5, "Alpha", "Author", "Vehicles", "3", "alpha", string.Empty,
                "alpha-payload", alphaIcon);
            WriteModPackage(beta, 5, "Beta", "Author", "HUD", "3", "beta", string.Empty, "beta-payload");
            WriteModPackage(gamma, 5, "Gamma", "Author", "Gameplay", "3", "gamma", string.Empty, "gamma-payload");

            var manager = new ModManagerService(paths);
            var firstImport = manager.Import(new[] { alpha, beta, gamma });
            Check(firstImport.Added == 3, "three distinct MOD packages must import");
            var importedAlpha = manager.Mods.Single(mod => mod.Title == "Alpha" && mod.Version == "3");
            var cachedAlphaIcon = ModIconCache.ResolvePath(paths.ModIconsDirectory, importedAlpha.IconHash);
            Check(ModIconCache.IsValidHash(importedAlpha.IconHash) &&
                  cachedAlphaIcon is not null &&
                  File.ReadAllBytes(cachedAlphaIcon).SequenceEqual(alphaIcon),
                "import must store the bounded MOD icon in the content-addressed icon cache");
            var summary = manager.GetSummary();
            Check(summary == new ModLibrarySummary(3, 0, 0),
                "new MOD packages must start as uninstalled local files with no local update available");
            Check(manager.Mods.All(mod => !mod.Installed && !mod.Enabled &&
                                          string.Equals(Path.GetDirectoryName(mod.FilePath), paths.ModsDirectory,
                                              StringComparison.OrdinalIgnoreCase)),
                "import must store .fbmod files directly in the MOD directory");
            Check(Directory.GetDirectories(paths.ModsDirectory).Length == 0,
                "import must not create hash-named subdirectories");
            Check(manager.Import(new[] { alpha }).Skipped == 1,
                "importing the same file hash again must be skipped");

            var alphaUpdated = Path.Combine(sources, "alpha-v4.fbmod");
            WriteModPackage(alphaUpdated, 5, "Alpha", "Author", "Vehicles", "4", "alpha v4", string.Empty,
                "alpha-v4-payload", alphaUpdatedIcon);
            var updateImport = manager.Import(new[] { alphaUpdated });
            Check(updateImport.Added == 1, "a newer MOD version must be imported");
            summary = manager.GetSummary();
            Check(summary.Installed == 4 && summary.Enabled == 0 && summary.UpdatesAvailable == 1,
                "a newer same-title MOD must become an available update without silently enabling itself");

            var oldAlpha = manager.Mods.Single(mod => mod.Title == "Alpha" && mod.Version == "3");
            var newAlpha = manager.Mods.Single(mod => mod.Title == "Alpha" && mod.Version == "4");
            Check(manager.FindUpdate(oldAlpha)?.Id == newAlpha.Id,
                "the newer installed version must be reported as the update");
            manager.ApplyUpdate(oldAlpha.Id, newAlpha.Id);
            var applied = manager.Mods.Single(mod => mod.Title == "Alpha");
            Check(applied.Id == oldAlpha.Id && applied.Version == "4" && !applied.Installed && !applied.Enabled,
                "applying an update must preserve the entry id and position without installing it");
            var updatedIconPath = ModIconCache.ResolvePath(paths.ModIconsDirectory, applied.IconHash);
            Check(ModIconCache.IsValidHash(applied.IconHash) &&
                  applied.IconHash != oldAlpha.IconHash &&
                  updatedIconPath is not null &&
                  File.ReadAllBytes(updatedIconPath).SequenceEqual(alphaUpdatedIcon),
                "applying an update must replace the displayed MOD icon and keep its metadata");
            Check(manager.GetSummary() == new ModLibrarySummary(3, 0, 0),
                "after applying the update the older version and update slot must disappear");
            Check(!File.Exists(oldAlpha.FilePath) &&
                  string.Equals(applied.FilePath, newAlpha.FilePath, StringComparison.OrdinalIgnoreCase) &&
                  Directory.GetFiles(paths.ModsDirectory, "*.fbmod").Length == 3,
                "the replaced old file must be removed while the flat library contains three files");

            var alphaId = manager.Mods.Single(mod => mod.Title == "Alpha").Id;
            var betaId = manager.Mods.Single(mod => mod.Title == "Beta").Id;
            var gammaId = manager.Mods.Single(mod => mod.Title == "Gamma").Id;
            manager.MarkInstalled(new[] { alphaId, betaId, gammaId });
            Check(manager.GetSummary() == new ModLibrarySummary(3, 3, 0) &&
                  manager.Mods.Where(mod => mod.Installed).Select(mod => mod.Id)
                      .SequenceEqual(new[] { alphaId, betaId, gammaId }),
                "installing selected local files must add them to plugin management in selection order");
            manager.SetEnabled(alphaId, false);
            manager.SetEnabled(alphaId, true);
            Check(manager.Mods.Where(mod => mod.Installed).All(mod => mod.Enabled) &&
                  manager.Mods.Where(mod => mod.Installed).Select(mod => mod.Id)
                      .SequenceEqual(new[] { alphaId, betaId, gammaId }) &&
                  !manager.DiscardPendingChanges(),
                "disabling and re-enabling an installed MOD without changing order must leave no pending difference");
            manager.SetEnabled(betaId, false);
            Check(manager.GetSummary().Enabled == 2, "disabling a MOD must update the enabled count");
            manager.Move(gammaId, -1);
            Check(manager.Mods.Where(mod => mod.Installed).Select(mod => mod.Id)
                      .SequenceEqual(new[] { alphaId, gammaId, betaId }),
                "moving an installed plugin up must change only the management order");
            manager.Reorder(new[] { betaId, gammaId, alphaId });
            Check(manager.Mods.Where(mod => mod.Installed).Select(mod => mod.Id)
                      .SequenceEqual(new[] { betaId, gammaId, alphaId }),
                "drag reordering must replace the complete installed-plugin order");
            var invalidOrderRejected = false;
            try
            {
                manager.Reorder(new[] { betaId, betaId, alphaId });
            }
            catch (InvalidDataException)
            {
                invalidOrderRejected = true;
            }
            Check(invalidOrderRejected &&
                  manager.Mods.Where(mod => mod.Installed).Select(mod => mod.Id)
                      .SequenceEqual(new[] { betaId, gammaId, alphaId }),
                "an invalid drag order must be rejected without changing the existing order");

            manager.Uninstall(gammaId);
            var uninstalledGamma = manager.Mods.Single(mod => mod.Title == "Gamma");
            Check(!uninstalledGamma.Installed && !uninstalledGamma.Enabled &&
                  File.Exists(uninstalledGamma.FilePath) &&
                  manager.Mods.Where(mod => mod.Installed).Select(mod => mod.Id)
                      .SequenceEqual(new[] { betaId, alphaId }),
                "uninstalling must remove the plugin from management, preserve its original file and keep the remaining order");
            manager.MarkInstalled(new[] { gammaId });

            var betaPath = manager.Mods.Single(mod => mod.Title == "Beta").FilePath;
            using (var locked = new FileStream(betaPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var lockedRefresh = manager.RefreshFromDirectory();
                Check(lockedRefresh.RemovedInstalledIds.Count == 0 &&
                      manager.Mods.Single(mod => mod.Title == "Beta").Installed,
                    "a transient sharing/lock error during refresh must not uninstall an installed plugin");
            }
            var delta = Path.Combine(sources, "delta.fbmod");
            WriteModPackage(delta, 5, "Delta", "Author", "Misc", "2", "delta", string.Empty, "delta-payload");
            File.Copy(delta, Path.Combine(paths.ModsDirectory, "delta-dropped.fbmod"));
            WriteModPackage(betaPath, 5, "Beta", "Author", "HUD", "4", "beta v4", string.Empty, "beta-v4-payload");
            var gammaPath = manager.Mods.Single(mod => mod.Title == "Gamma").FilePath;
            File.Delete(gammaPath);
            var refreshed = manager.RefreshFromDirectory();
            Check(refreshed.Added == 1 && refreshed.Updated == 1 && refreshed.Removed == 1 &&
                  refreshed.RemovedInstalledIds.SequenceEqual(new[] { gammaId }),
                "refreshing the MOD folder must import dropped files, update changed files and report removed installed entries");
            var refreshedBeta = manager.Mods.Single(mod => mod.Title == "Beta");
            var refreshedDelta = manager.Mods.Single(mod => mod.Title == "Delta");
            Check(refreshedBeta is { Version: "4", Installed: true, Enabled: false } &&
                  !refreshedDelta.Installed && !refreshedDelta.Enabled,
                "refresh must preserve installed state for a changed file and add dropped files as uninstalled local files");
            Check(manager.Mods.Where(mod => mod.Installed).Select(mod => mod.Id)
                      .SequenceEqual(new[] { betaId, alphaId }),
                "removing a missing installed file must drop only that plugin from management");
            var secondRefresh = manager.RefreshFromDirectory();
            Check(secondRefresh is { Added: 0, Updated: 0, Removed: 0, Skipped: 0 },
                "refreshing an unchanged MOD folder must be a no-op");

            var profileDocument = JsonNode.Parse(File.ReadAllText(paths.ModProfilePath))!;
            foreach (var entry in profileDocument["Mods"]!.AsArray())
                entry!["IconHash"] = string.Empty;
            File.WriteAllText(paths.ModProfilePath,
                profileDocument.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            var reloaded = new ModManagerService(paths);
            Check(reloaded.Mods.Count == 3 &&
                  reloaded.Mods.Single(mod => mod.Title == "Alpha").Version == "4" &&
                  reloaded.Mods.Single(mod => mod.Title == "Alpha").Installed &&
                  reloaded.Mods.Single(mod => mod.Title == "Alpha").Enabled &&
                  !reloaded.Mods.Single(mod => mod.Title == "Beta").Enabled &&
                  !reloaded.Mods.Single(mod => mod.Title == "Delta").Installed &&
                  reloaded.Mods.Select(mod => mod.Id).SequenceEqual(
                      new[] { betaId, alphaId, refreshedDelta.Id }),
                "MOD order, versions, installed and enabled state must persist across service instances");
            var backfilledAlpha = reloaded.Mods.Single(mod => mod.Title == "Alpha");
            Check(ModIconCache.IsValidHash(backfilledAlpha.IconHash) &&
                  ModIconCache.ResolvePath(paths.ModIconsDirectory, backfilledAlpha.IconHash) is not null,
                "an older MOD profile without icon metadata must backfill its icon from the package");
            reloaded.SetEnabled(betaId, true);
            reloaded.Move(alphaId, -1);
            Check(reloaded.Mods.Where(mod => mod.Installed).Select(mod => mod.Id)
                      .SequenceEqual(new[] { alphaId, betaId }) &&
                  reloaded.Mods.Where(mod => mod.Installed).All(mod => mod.Enabled),
                "pending enabled-state and order changes must differ from the active MOD build");
            Check(reloaded.DiscardPendingChanges() &&
                  !reloaded.DiscardPendingChanges() &&
                  !reloaded.Mods.Single(mod => mod.Id == betaId).Enabled &&
                  reloaded.Mods.Single(mod => mod.Id == alphaId).Enabled &&
                  reloaded.Mods.Where(mod => mod.Installed).Select(mod => mod.Id)
                      .SequenceEqual(new[] { betaId, alphaId }),
                "discarding session-only MOD drafts without an active build must restore the committed enabled state and order");
            reloaded.SetEnabled(betaId, true);
            reloaded.Move(alphaId, -1);
            var restoredFromActive = reloaded.RestoreFromActiveBuild(new[] { betaId });
            Check(restoredFromActive &&
                  reloaded.Mods.Single(mod => mod.Id == betaId).Enabled &&
                  !reloaded.Mods.Single(mod => mod.Id == alphaId).Enabled &&
                  reloaded.Mods.Where(mod => mod.Installed).Select(mod => mod.Id)
                      .SequenceEqual(new[] { betaId, alphaId }) &&
                  !reloaded.Mods.Single(mod => mod.Id == refreshedDelta.Id).Installed,
                "discarding pending MOD changes must restore enabled state and order from the active build");
            Check(!reloaded.RestoreFromActiveBuild(new[] { betaId }),
                "restoring an already synchronized MOD configuration must be a no-op");
            reloaded.SetEnabled(alphaId, true);
            reloaded.Move(betaId, 1);
            Check(reloaded.Mods.Where(mod => mod.Installed).Select(mod => mod.Id)
                      .SequenceEqual(new[] { alphaId, betaId }) &&
                  reloaded.Mods.Where(mod => mod.Installed).All(mod => mod.Enabled),
                "enabled-state and ordering drafts must update the current session");
            var reopenedBeforeCommit = new ModManagerService(paths);
            Check(reopenedBeforeCommit.Mods.Single(mod => mod.Id == betaId).Enabled &&
                  !reopenedBeforeCommit.Mods.Single(mod => mod.Id == alphaId).Enabled &&
                  reopenedBeforeCommit.Mods.Where(mod => mod.Installed).Select(mod => mod.Id)
                      .SequenceEqual(new[] { betaId, alphaId }),
                "unsaved enabled-state and ordering drafts must not persist across launcher sessions");
            Check(reloaded.CommitPendingChanges(), "committing pending MOD drafts must persist the current configuration");
            var reopenedAfterCommit = new ModManagerService(paths);
            Check(reopenedAfterCommit.Mods.Where(mod => mod.Installed).All(mod => mod.Enabled) &&
                  reopenedAfterCommit.Mods.Where(mod => mod.Installed).Select(mod => mod.Id)
                      .SequenceEqual(new[] { alphaId, betaId }),
                "committed enabled state and order must persist across launcher sessions");

            var legacyPaths = new AppPaths(
                Path.Combine(root, "legacy-roaming"),
                Path.Combine(root, "legacy-local"),
                Path.Combine(root, "legacy-launcher"),
                Path.Combine(root, "legacy-data"));
            var legacyDirectory = Path.Combine(legacyPaths.ModsDirectory, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(legacyDirectory);
            var legacyPath = Path.Combine(legacyDirectory, "legacy.fbmod");
            WriteModPackage(legacyPath, 5, "Legacy", "Author", "Misc", "1", "legacy", string.Empty,
                "legacy-payload");
            var legacyId = Guid.NewGuid().ToString("N");
            ModProfileStore.Save(legacyPaths.ModProfilePath, legacyPaths.ModsDirectory,
                new ModProfile
                {
                    Version = 1,
                    Mods =
                    {
                        new InstalledMod
                        {
                            Id = legacyId,
                            Name = "legacy.fbmod",
                            Title = "Legacy",
                            Author = "Author",
                            Category = "Misc",
                            Version = "1",
                            FilePath = legacyPath,
                            Sha256 = ModProfileStore.ComputeSha256(legacyPath),
                            Size = new FileInfo(legacyPath).Length,
                            Installed = false,
                            Enabled = true
                        }
                    }
                });
            var migrated = new ModManagerService(legacyPaths);
            var migratedMod = migrated.Mods.Single();
            Check(migratedMod.Id == legacyId &&
                  !migratedMod.Installed &&
                  migratedMod.Enabled &&
                  string.Equals(Path.GetDirectoryName(migratedMod.FilePath), legacyPaths.ModsDirectory,
                      StringComparison.OrdinalIgnoreCase) &&
                  File.Exists(migratedMod.FilePath) &&
                  !Directory.Exists(legacyDirectory),
                "an old hash-folder MOD must migrate to the flat MOD directory without losing its enabled flag");
            migrated.SyncFromActiveBuild(new[] { legacyId });
            var syncedLegacy = migrated.Mods.Single();
            Check(syncedLegacy.Installed && syncedLegacy.Enabled,
                "syncing an old profile from the active installation must mark active plugins as installed while keeping them enabled");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static string RecalculateCatalogRevision(JsonObject catalog)
    {
        catalog.Remove("revision");
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
               {
                   Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                   Indented = false
               }))
        {
            WriteCatalogCanonical(writer, catalog);
        }

        catalog["revision"] = Convert.ToHexString(SHA256.HashData(stream.ToArray())).ToLowerInvariant();
        return catalog.ToJsonString(new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = true
        });
    }

    private static void WriteCatalogCanonical(Utf8JsonWriter writer, JsonNode? node)
    {
        switch (node)
        {
            case null:
                writer.WriteNullValue();
                break;
            case JsonObject obj:
                writer.WriteStartObject();
                foreach (var property in obj.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Key);
                    WriteCatalogCanonical(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonArray array:
                writer.WriteStartArray();
                foreach (var item in array)
                    WriteCatalogCanonical(writer, item);
                writer.WriteEndArray();
                break;
            default:
                node.WriteTo(writer);
                break;
        }
    }

    private static Task ModCatalogReleaseOrdering()
    {
        static ModCatalogArtifact Artifact(
            string? releaseTag,
            int defaultOrder,
            string[]? loadAfter = null,
            string[]? loadBefore = null) => new(
            "main",
            "fbmod",
            "client",
            "package.fbmod",
            new Uri("https://files.tonga-pilot.test/package.fbmod"),
            10,
            new string('a', 64),
            "frosty-pack",
            Array.Empty<ModCatalogReference>(),
            Array.Empty<ModCatalogReference>(),
            Array.Empty<ModCatalogIncompatibility>(),
            (loadAfter ?? Array.Empty<string>())
                .Select(modId => new ModCatalogReference(modId, "main", "*"))
                .ToArray(),
            (loadBefore ?? Array.Empty<string>())
                .Select(modId => new ModCatalogReference(modId, "main", "*"))
                .ToArray(),
            defaultOrder,
            releaseTag);

        var oldTime = new DateTimeOffset(2026, 12, 31, 20, 54, 48, TimeSpan.FromHours(8));
        var newTime = new DateTimeOffset(2027, 1, 1, 2, 0, 18, TimeSpan.FromHours(8));
        var items = new[]
        {
            new
            {
                ModId = "uv-vehicles",
                Artifact = Artifact("uv-v3", 100, loadBefore: new[] { "uv-appearance-hud" }),
                Tag = "uv-v3",
                Time = oldTime,
                Title = "Z Vehicles"
            },
            new
            {
                ModId = "uv-appearance-hud",
                Artifact = Artifact("uv-v3", 100,
                    loadAfter: new[] { "uv-vehicles" },
                    loadBefore: new[] { "uv-support" }),
                Tag = "uv-v3",
                Time = oldTime,
                Title = "A Appearance"
            },
            new
            {
                ModId = "uv-support",
                Artifact = Artifact("uv-v3", 100, loadAfter: new[] { "uv-appearance-hud" }),
                Tag = "uv-v3",
                Time = oldTime,
                Title = "B Support"
            },
            new
            {
                ModId = "bfv-late",
                Artifact = Artifact("bfv-3635338-20261219", 200),
                Tag = "bfv-3635338-20261219",
                Time = newTime,
                Title = "A Late"
            },
            new
            {
                ModId = "bfv-early",
                Artifact = Artifact("bfv-3635338-20261219", 50),
                Tag = "bfv-3635338-20261219",
                Time = newTime,
                Title = "Z Early"
            },
            new
            {
                ModId = "rzhev",
                Artifact = Artifact("rzhev-v1", 100),
                Tag = "rzhev-v1",
                Time = newTime,
                Title = "Rzhev"
            },
            new
            {
                ModId = "loose-new",
                Artifact = Artifact(null, 100),
                Tag = string.Empty,
                Time = newTime.AddDays(1),
                Title = "Loose New"
            }
        };

        var ordered = ModCatalogOrdering.OrderByRelease(
            items,
            item => item.Tag,
            item => item.Time,
            item => item.ModId,
            _ => "main",
            item => item.Artifact,
            item => item.Title);
        Check(ordered.Select(item => item.ModId).SequenceEqual(new[]
            {
                "loose-new",
                "bfv-early",
                "bfv-late",
                "rzhev",
                "uv-vehicles",
                "uv-appearance-hud",
                "uv-support"
            }),
            "release ordering must group by tag, honor load constraints and defaultOrder, then fall back to title");

        var cyclic = new[]
        {
            new
            {
                ModId = "cycle-b",
                Artifact = Artifact("cycle", 100, loadAfter: new[] { "cycle-a" }),
                Tag = "cycle",
                Time = newTime,
                Title = "B"
            },
            new
            {
                ModId = "cycle-a",
                Artifact = Artifact("cycle", 100, loadAfter: new[] { "cycle-b" }),
                Tag = "cycle",
                Time = newTime,
                Title = "A"
            }
        };
        var cyclicOrdered = ModCatalogOrdering.OrderByRelease(
            cyclic,
            item => item.Tag,
            item => item.Time,
            item => item.ModId,
            _ => "main",
            item => item.Artifact,
            item => item.Title);
        Check(cyclicOrdered.Select(item => item.ModId).SequenceEqual(new[] { "cycle-a", "cycle-b" }),
            "a cyclic custom catalog must still produce a deterministic display order");
        return Task.CompletedTask;
    }

    private static async Task ModCatalogCore()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotCatalogCoreTests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var dataDirectory = Path.Combine(AppContext.BaseDirectory, "TestData");
            var indexJson = await File.ReadAllTextAsync(Path.Combine(dataDirectory, "mod-catalog-index.json"));
            var snapshot = ModCatalogReader.Parse(indexJson);
            Check(snapshot.Revision == "c61fc36766f1aad7eeb7e0d831ab47caac5710783ec72572fa716d9d38921a11",
                "the real catalog fixture did not reproduce the expected canonical revision");
            Check(snapshot.Categories.Count == 8 && snapshot.Mods.Count == 3 && snapshot.CollectionCount == 0,
                "the real catalog fixture did not expose the expected categories, MODs and collections");
            var appearance = snapshot.Mods.Single(mod => mod.Id == "uv-appearance-hud");
            var appearanceAttachment = appearance.Attachments.Single();
            Check(appearance.Artifacts.Single().IsClientFbmod &&
                  appearance.Artifacts.Single().Requires.Count == 1,
                "the current catalog fixture must expose the required artifact relationship");
            Check(snapshot.Mods.All(mod => mod.Artifacts.All(artifact => artifact.ReleaseTag == "uv-v3")),
                "the catalog reader must expose optional artifact release tags");
            Check(appearanceAttachment.Id == "usage-guide" &&
                  appearanceAttachment.Role == "guide" &&
                  appearanceAttachment.Title.Chinese == "UV V3 使用说明" &&
                  appearanceAttachment.Title.English == "UV V3 Usage Guide" &&
                  appearanceAttachment.FileName == "UV3_usage_zh-CN.txt" &&
                  appearanceAttachment.Url.AbsoluteUri.StartsWith(
                      "https://cnb.cool/", StringComparison.Ordinal) &&
                  appearanceAttachment.Size == 321 &&
                  appearanceAttachment.Sha256 == new string('b', 64) &&
                  appearanceAttachment.Description?.English ==
                      "Original author documentation for reading only." &&
                  appearanceAttachment.Language == "zh-CN" &&
                  appearanceAttachment.ContentType == "text/plain; charset=utf-8" &&
                  snapshot.Mods.Where(mod => mod.Id != "uv-appearance-hud")
                      .All(mod => mod.Attachments.Count == 0),
                "the catalog reader must expose optional non-installable attachments and leave other MODs unchanged");

            var badAttachmentNode = JsonNode.Parse(indexJson)!.AsObject();
            badAttachmentNode["mods"]![2]!["attachments"]![0]!["fileName"] =
                appearance.Artifacts.Single().FileName;
            var badAttachmentJson = RecalculateCatalogRevision(badAttachmentNode);
            var attachmentFileNameRejected = false;
            try { _ = ModCatalogReader.Parse(badAttachmentJson); }
            catch (InvalidDataException) { attachmentFileNameRejected = true; }
            Check(attachmentFileNameRejected,
                "an attachment must not reuse an installable artifact file name");

            var unsafeAttachmentNode = JsonNode.Parse(indexJson)!.AsObject();
            unsafeAttachmentNode["mods"]![2]!["attachments"]![0]!["fileName"] = "../usage.txt";
            var unsafeAttachmentJson = RecalculateCatalogRevision(unsafeAttachmentNode);
            var unsafeAttachmentRejected = false;
            try { _ = ModCatalogReader.Parse(unsafeAttachmentJson); }
            catch (InvalidDataException) { unsafeAttachmentRejected = true; }
            Check(unsafeAttachmentRejected,
                "an attachment file name must not escape its selected download directory");
            Check(appearance.Icon is not null &&
                  appearance.Icon.Path == "icons/uv-appearance-hud.png" &&
                  appearance.Icon.Size == 5362 &&
                  snapshot.Mods.All(mod => mod.Icon is not null &&
                      mod.Icon.Path.StartsWith("icons/", StringComparison.Ordinal) &&
                      mod.Icon.Size > 0 && mod.Icon.Size <= ModCatalogReader.MaximumIconBytes),
                "the real catalog fixture must expose small square icon metadata for every MOD");

            var badIconIndex = indexJson.Replace("icons/uv-vehicles.png", "../assets/uv-vehicles.png");
            var badIconRejectedOnParse = false;
            try { _ = ModCatalogReader.Parse(badIconIndex); }
            catch (InvalidDataException) { badIconRejectedOnParse = true; }
            Check(badIconRejectedOnParse, "a catalog icon path must not escape the catalog directory");

            var tampered = indexJson.Replace(snapshot.Revision, new string('0', 64));
            var tamperedRejected = false;
            try { _ = ModCatalogReader.Parse(tampered); }
            catch (InvalidDataException) { tamperedRejected = true; }
            Check(tamperedRejected, "a catalog whose revision does not match its content must be rejected");

            var badReleaseTagNode = JsonNode.Parse(indexJson)!.AsObject();
            badReleaseTagNode["mods"]![0]!["artifacts"]![0]!["releaseTag"] = "uv v3";
            var badReleaseTagJson = RecalculateCatalogRevision(badReleaseTagNode);
            var badReleaseTagRejected = false;
            try { _ = ModCatalogReader.Parse(badReleaseTagJson); }
            catch (InvalidDataException) { badReleaseTagRejected = true; }
            Check(badReleaseTagRejected, "an invalid artifact release tag must be rejected");

            var compatibilityJson = await File.ReadAllTextAsync(
                Path.Combine(dataDirectory, "mod-catalog-compat.json"));
            var compatibility = ModCatalogReader.Parse(compatibilityJson);
            Check(compatibility.Categories.Count == 1 &&
                  compatibility.Mods.Count == 2 &&
                  compatibility.Mods[0].Category == "future-category" &&
                  compatibility.Mods[1].Category == "unannounced-category" &&
                  compatibility.Mods[0].Channel == "preview" &&
                  compatibility.Mods[1].Maturity == "future" &&
                  !compatibility.Mods[1].Artifacts.Single().IsClientFbmod &&
                  compatibility.Mods.All(mod => mod.Artifacts.All(artifact => artifact.ReleaseTag is null)) &&
                  compatibility.Mods.All(mod => mod.Icon is null),
                "new categories, labels and artifact kinds must remain readable without becoming auto-downloadable");
            Check(LauncherLocalization.T("模组库") is not null &&
                  LauncherLocalization.EnglishTranslations.ContainsKey("下载所选 ({0})") &&
                  LauncherLocalization.EnglishTranslations.ContainsKey("目录已是最新。") &&
                  LauncherLocalization.EnglishTranslations.ContainsKey("模组库 GitHub 仓库") &&
                  LauncherLocalization.EnglishTranslations.ContainsKey("模组库 CNB 镜像仓库") &&
                  LauncherLocalization.EnglishTranslations.ContainsKey("模组库分支") &&
                  LauncherLocalization.EnglishTranslations.ContainsKey("按发布包") &&
                  LauncherLocalization.EnglishTranslations.ContainsKey("附件 / 文档") &&
                  LauncherLocalization.EnglishTranslations.ContainsKey("下载附件") &&
                  LauncherLocalization.EnglishTranslations.ContainsKey(
                      "作者提供的参考资料，不是安装包；仅保存到所选位置，不参与安装或启用。") &&
                  LauncherLocalization.EnglishTranslations.ContainsKey(
                      "请输入有效的 CNB 模组库镜像仓库地址，或将镜像留空"),
                "new MOD catalog text must have an English translation");

            var paths = new AppPaths(
                Path.Combine(root, "roaming"),
                Path.Combine(root, "local"),
                Path.Combine(root, "app"),
                Path.Combine(root, "data"));
            Check(ModCatalogCategoryCache.Defaults.Count == 8 &&
                  ModCatalogCategoryCache.TrySave(paths.ModCatalogCategoriesPath, snapshot.Categories),
                "the launcher category field must have built-in defaults and be persistable");
            var cachedCategories = ModCatalogCategoryCache.TryLoad(paths.ModCatalogCategoriesPath);
            Check(cachedCategories is not null &&
                  cachedCategories.Count == snapshot.Categories.Count &&
                  cachedCategories[0].Id == snapshot.Categories[0].Id &&
                  cachedCategories[0].Name.English == snapshot.Categories[0].Name.English,
                "the launcher category field must round-trip localized category names without the catalog snapshot");
            var cacheEntry = new ModCatalogCacheEntry(
                snapshot, "https://source.test/catalog/index.json", "\"etag-1\"", DateTimeOffset.UtcNow);
            Check(ModCatalogCache.TrySave(paths.ModCatalogCachePath, cacheEntry),
                "a validated catalog entry must be cacheable");
            var loaded = ModCatalogCache.TryLoad(paths.ModCatalogCachePath);
            Check(loaded is not null &&
                  loaded.Snapshot.Revision == snapshot.Revision &&
                  loaded.SourceUrl == cacheEntry.SourceUrl &&
                  loaded.ETag == "\"etag-1\"",
                "the catalog cache must round-trip the full snapshot, source and ETag");

            var fallbackHandler = new StubHandler(request =>
            {
                if (request.RequestUri!.Host == "primary.test")
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { RequestMessage = request };
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = request,
                    Content = new StringContent(indexJson, Encoding.UTF8, "application/json")
                };
                response.Headers.ETag = new EntityTagHeaderValue("\"mirror-1\"");
                return response;
            });
            using (var http = new HttpClient(fallbackHandler))
            {
                var client = new ModCatalogClient(
                    http,
                    "https://primary.test/catalog/index.json",
                    "https://mirror.test/catalog/index.json");
                var result = await client.FetchAsync(null);
                Check(!result.IsNotModified &&
                      result.Snapshot.Revision == snapshot.Revision &&
                      result.SourceUrl.Contains("mirror.test", StringComparison.Ordinal) &&
                      result.ETag == "\"mirror-1\"",
                    "a primary network failure must fall back to the complete mirror snapshot");

                var conditionalSeen = false;
                var conditionalHandler = new StubHandler(request =>
                {
                    var ifNoneMatch = request.Headers.IfNoneMatch.ToString();
                    conditionalSeen = ifNoneMatch.Contains("etag-1", StringComparison.Ordinal);
                    if (conditionalSeen)
                        return new HttpResponseMessage(HttpStatusCode.NotModified) { RequestMessage = request };
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        RequestMessage = request,
                        Content = new StringContent(indexJson, Encoding.UTF8, "application/json")
                    };
                });
                using var conditionalHttp = new HttpClient(conditionalHandler);
                var conditionalClient = new ModCatalogClient(
                    conditionalHttp, "https://source.test/catalog/index.json", mirrorUrl: string.Empty);
                var notModified = await conditionalClient.FetchAsync(new ModCatalogCacheEntry(
                    snapshot, "https://source.test/catalog/index.json", "\"etag-1\"", DateTimeOffset.UtcNow));
                Check(conditionalSeen && notModified.IsNotModified &&
                      notModified.Snapshot.Revision == snapshot.Revision,
                    "a matching catalog cache must send If-None-Match and accept HTTP 304");
            }

            Check(ModCatalogRepository.TryParse("OldCat-CN/Tonga-Pilot-Mod", out var shorthandCatalog) &&
                  shorthandCatalog is { Url: ModCatalogRepository.DefaultGitHubUrl } &&
                  ModCatalogRepository.Default.IndexUrl("main") == ModCatalogSources.DefaultUrl &&
                  ModCatalogRepository.DefaultCnbMirror.IndexUrl("main") ==
                  ModCatalogSources.DefaultMirrorUrl,
                "the default MOD catalog repositories must generate the existing GitHub and CNB index URLs");
            var customGithubParsed = ModCatalogRepository.TryParse(
                "https://github.com/TestFork/Tonga-Pilot-Mod.git/", out var customGithub);
            var customCnbParsed = ModCatalogRepository.TryParseMirror(
                "https://cnb.cool/team/sub/Tonga-Pilot-Mod/", out var customCnb);
            Check(customGithubParsed && customCnbParsed &&
                  customGithub is { IsOfficial: false, IsGitHub: true } &&
                  customCnb is { IsOfficialCnbMirror: false, IsCnb: true } &&
                  customGithub.IndexUrl("dev/catalog") ==
                  "https://raw.githubusercontent.com/TestFork/Tonga-Pilot-Mod/dev/catalog/catalog/index.json" &&
                  customCnb!.IndexUrl("dev/catalog") ==
                  "https://cnb.cool/team/sub/Tonga-Pilot-Mod/-/git/raw/dev/catalog/catalog/index.json",
                "custom MOD catalog repositories must support nested CNB groups and branch paths");
            var githubCatalog = customGithub!;
            var cnbCatalog = customCnb!;
            Check(!ModCatalogRepository.TryParse("http://github.com/TestFork/Tonga-Pilot-Mod", out _) &&
                  !ModCatalogRepository.TryParse(
                      "https://raw.githubusercontent.com/OldCat-CN/Tonga-Pilot-Mod/main/catalog/index.json", out _) &&
                  !ModCatalogRepository.TryParse("https://cnb.cool/OldCat-CN/Tonga-Pilot-Mod", out _) &&
                  !ModCatalogRepository.TryParseMirror("https://github.com/OldCat-CN/Tonga-Pilot-Mod", out _) &&
                  !ModCatalogRepository.TryParseMirror("OldCat-CN/Tonga-Pilot-Mod", out _),
                "MOD catalog repository fields must accept only their respective GitHub and CNB HTTPS addresses");
            Check(ModCatalogBranchPolicy.TryParse("refs/heads/dev/catalog", out var catalogBranch) &&
                  catalogBranch == "dev/catalog" &&
                  ModCatalogBranchPolicy.Resolve("bad branch") == ModCatalogBranchPolicy.DefaultBranch,
                "MOD catalog branch names must accept nested branches and reject invalid names");

            const string refsMain = "1111111111111111111111111111111111111111";
            const string refsDev = "2222222222222222222222222222222222222222";
            const string refsTag = "3333333333333333333333333333333333333333";
            var branchRefs = BuildGitRefAdvertisement(
                (refsDev, "refs/heads/dev/catalog"),
                (refsMain, "refs/heads/main"),
                (refsTag, "refs/tags/v1.0"));
            var branchRequests = new List<string>();
            using var branchHttp = new HttpClient(new StubHandler(request =>
            {
                var uri = request.RequestUri!.AbsoluteUri;
                branchRequests.Add(uri);
                if (uri == githubCatalog.RefsUrl)
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(branchRefs, Encoding.ASCII,
                            "application/x-git-upload-pack-advertisement")
                    };
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }));
            var catalogBranchClient = new ModCatalogBranchClient(branchHttp);
            var githubBranches = await catalogBranchClient.ListBranchesAsync(githubCatalog, cnbCatalog);
            Check(githubBranches.Source == "GitHub" && !githubBranches.UsedMirror &&
                  githubBranches.Branches.SequenceEqual(new[] { "dev/catalog", "main" }) &&
                  branchRequests.Count == 1 && branchRequests[0] == githubCatalog.RefsUrl,
                "MOD catalog branch discovery must list sorted real branches without tags from the GitHub primary");

            branchRequests.Clear();
            using var fallbackBranchHttp = new HttpClient(new StubHandler(request =>
            {
                var uri = request.RequestUri!.AbsoluteUri;
                branchRequests.Add(uri);
                if (uri == githubCatalog.RefsUrl)
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                if (uri == cnbCatalog.RefsUrl)
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(branchRefs, Encoding.ASCII,
                            "application/x-git-upload-pack-advertisement")
                    };
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }));
            var fallbackBranches = await new ModCatalogBranchClient(fallbackBranchHttp)
                .ListBranchesAsync(githubCatalog, cnbCatalog);
            Check(fallbackBranches.Source == "CNB" && fallbackBranches.UsedMirror &&
                  fallbackBranches.Branches.SequenceEqual(new[] { "dev/catalog", "main" }) &&
                  branchRequests.SequenceEqual(new[] { githubCatalog.RefsUrl, cnbCatalog.RefsUrl }),
                "MOD catalog branch discovery must fall back to the configured CNB mirror when GitHub is unreachable");

            var bytes = Encoding.UTF8.GetBytes("catalog-download-payload");
            var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            var downloadHandler = new StubHandler(request =>
            {
                var content = new ByteArrayContent(bytes);
                content.Headers.ContentLength = bytes.Length;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = request,
                    Content = content
                };
            });
            using var downloadHttp = new HttpClient(downloadHandler);
            var destination = Path.Combine(root, "download", "package.fbmod");
            var verified = await ModPackageDownloader.DownloadAndVerifyAsync(
                downloadHttp, new Uri("https://download.test/package.fbmod"),
                bytes.Length, hash, destination);
            Check(File.Exists(destination) &&
                  verified.Size == bytes.Length &&
                  verified.Sha256 == hash &&
                  File.ReadAllBytes(destination).SequenceEqual(bytes),
                "the package downloader must publish only an exact-size, matching-SHA package");

            var badDestination = Path.Combine(root, "download", "bad.fbmod");
            var badHashRejected = false;
            try
            {
                _ = await ModPackageDownloader.DownloadAndVerifyAsync(
                    downloadHttp, new Uri("https://download.test/bad.fbmod"),
                    bytes.Length, new string('0', 64), badDestination);
            }
            catch (InvalidDataException)
            {
                badHashRejected = true;
            }
            Check(badHashRejected && !File.Exists(badDestination) &&
                  !File.Exists(badDestination + ".part"),
                "a mismatched package digest must fail and leave no final or partial file");

            var attachmentDestination = Path.Combine(root, "download", "guide.txt");
            var verifiedAttachment = await ModAttachmentDownloader.DownloadAndVerifyAsync(
                downloadHttp, new Uri("https://download.test/guide.txt"),
                bytes.Length, hash, attachmentDestination);
            Check(File.Exists(attachmentDestination) &&
                  verifiedAttachment.Size == bytes.Length &&
                  verifiedAttachment.Sha256 == hash &&
                  File.ReadAllBytes(attachmentDestination).SequenceEqual(bytes),
                "the attachment downloader must publish an exact-size, matching-SHA reference file");

            var badAttachmentDestination = Path.Combine(root, "download", "bad-guide.txt");
            var badAttachmentHashRejected = false;
            try
            {
                _ = await ModAttachmentDownloader.DownloadAndVerifyAsync(
                    downloadHttp, new Uri("https://download.test/bad-guide.txt"),
                    bytes.Length, new string('0', 64), badAttachmentDestination);
            }
            catch (InvalidDataException)
            {
                badAttachmentHashRejected = true;
            }
            Check(badAttachmentHashRejected && !File.Exists(badAttachmentDestination) &&
                  !Directory.GetFiles(Path.GetDirectoryName(badAttachmentDestination)!, "bad-guide.txt*.part").Any(),
                "a mismatched attachment digest must fail and clean up its partial file");

            var iconBytes = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
            var iconHash = Convert.ToHexString(SHA256.HashData(iconBytes)).ToLowerInvariant();
            var iconRequestCount = 0;
            var iconHandler = new StubHandler(request =>
            {
                Interlocked.Increment(ref iconRequestCount);
                var content = new ByteArrayContent(iconBytes);
                content.Headers.ContentLength = iconBytes.Length;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = request,
                    Content = content
                };
            });
            using var iconHttp = new HttpClient(iconHandler);
            var appearanceIcon = appearance.Icon!;
            var githubIndexUrl =
                "https://raw.githubusercontent.com/OldCat-CN/Tonga-Pilot-Mod/main/catalog/index.json";
            var cnbIndexUrl =
                "https://cnb.cool/OldCat-CN/Tonga-Pilot-Mod/-/git/raw/main/catalog/index.json";
            var githubIconUrl = ModCatalogIconCache.ResolveUrl(githubIndexUrl, appearanceIcon.Path);
            var cnbIconUrl = ModCatalogIconCache.ResolveUrl(cnbIndexUrl, appearanceIcon.Path);
            Check(githubIconUrl.AbsoluteUri ==
                      "https://raw.githubusercontent.com/OldCat-CN/Tonga-Pilot-Mod/main/catalog/icons/uv-appearance-hud.png" &&
                  cnbIconUrl.AbsoluteUri ==
                      "https://cnb.cool/OldCat-CN/Tonga-Pilot-Mod/-/git/raw/main/catalog/icons/uv-appearance-hud.png",
                "a catalog thumbnail must resolve beside the catalog index on GitHub and the CNB mirror");
            var iconDirectory = Path.Combine(root, "catalog-icons");
            var firstIcon = await ModCatalogIconCache.GetAsync(
                iconHttp, githubIconUrl, iconHash, iconBytes.Length, iconDirectory);
            var secondIcon = await ModCatalogIconCache.GetAsync(
                iconHttp, githubIconUrl, iconHash, iconBytes.Length, iconDirectory);
            Check(firstIcon.SequenceEqual(iconBytes) && secondIcon.SequenceEqual(iconBytes) &&
                  iconRequestCount == 1,
                "a catalog thumbnail must be downloaded once and reused from the content-addressed cache");
            var badIconHash = new string('0', 64);
            var badThumbnailRejected = false;
            try
            {
                _ = await ModCatalogIconCache.GetAsync(
                    iconHttp, githubIconUrl, badIconHash, iconBytes.Length, iconDirectory);
            }
            catch (InvalidDataException)
            {
                badThumbnailRejected = true;
            }
            Check(badThumbnailRejected &&
                  !File.Exists(Path.Combine(iconDirectory, badIconHash + ".img")),
                "a thumbnail with a mismatched SHA-256 must be rejected without publishing a cache file");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static async Task ModCatalogDownloadQueue()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotCatalogQueueTests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new AppPaths(
                Path.Combine(root, "roaming"),
                Path.Combine(root, "local"),
                Path.Combine(root, "app"),
                Path.Combine(root, "data"));
            Directory.CreateDirectory(paths.BaseDirectory);
            var sourceDirectory = Path.Combine(root, "source");
            Directory.CreateDirectory(sourceDirectory);
            var sourceFiles = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var name in new[] { "one.fbmod", "two.fbmod", "three.fbmod", "four.fbmod" })
            {
                var path = Path.Combine(sourceDirectory, name);
                WriteModPackage(path, 5, "Catalog " + Path.GetFileNameWithoutExtension(name),
                    "Tester", "Vehicles", "1", "descriptor", string.Empty, "payload-" + name);
                sourceFiles[name] = await File.ReadAllBytesAsync(path);
            }
            var attachmentBytes = Encoding.UTF8.GetBytes("attachment usage guide");
            var attachmentHash = Convert.ToHexString(SHA256.HashData(attachmentBytes)).ToLowerInvariant();
            sourceFiles["guide.txt"] = attachmentBytes;

            var handler = new StubHandler(request =>
            {
                var name = request.RequestUri!.AbsolutePath.TrimStart('/');
                if (!sourceFiles.TryGetValue(name, out var bytes))
                    return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request };
                var content = new ByteArrayContent(bytes);
                content.Headers.ContentLength = bytes.Length;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = request,
                    Content = content
                };
            });
            using var http = new HttpClient(handler);
            var log = new LauncherLog(paths.LauncherLogPath);
            var mods = new ModManagerService(paths);
            var builder = new ModBuildService(paths, log);
            using var lifetime = new CancellationTokenSource();
            ModCatalogDownloadRequest RequestFor(string name, string? sha = null)
            {
                var bytes = sourceFiles[name];
                var hash = sha ?? Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                return new ModCatalogDownloadRequest(
                    "initial-" + name, "catalog-" + Path.GetFileNameWithoutExtension(name), "main",
                    "Catalog " + Path.GetFileNameWithoutExtension(name), name,
                    new Uri("https://download.test/" + name), bytes.Length, hash, "revision-1");
            }

            await using (var service = new ModCatalogDownloadService(
                             paths, mods, builder, http, log, lifetime.Token, isGameRunning: () => false))
            {
                var one = RequestFor("one.fbmod");
                var two = RequestFor("two.fbmod");
                await service.EnqueueAsync(new[] { one, two, one });
                await service.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(15));
                var afterFirst = service.Items;
                Check(afterFirst.Count == 2 &&
                      afterFirst.All(item => item.State == ModCatalogDownloadState.Completed) &&
                      afterFirst.Select(item => item.FileName).SequenceEqual(new[] { "one.fbmod", "two.fbmod" }),
                    "a batch must de-duplicate keys and complete downloads in enqueue order (" +
                    string.Join(" | ", afterFirst.Select(item =>
                        $"{item.FileName}:{item.State}:{item.Error}")) + ")");
                Check(mods.Mods.Count == 2 &&
                      mods.Mods.All(mod => !mod.Installed && !mod.Enabled) &&
                      Directory.GetFiles(paths.ModsDirectory, "*.fbmod").Length == 2,
                    "verified catalog packages must enter the local plugin library without being installed or enabled");

                await service.EnqueueAsync(new[] { RequestFor("one.fbmod"), RequestFor("two.fbmod") });
                await service.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(15));
                Check(service.Items.Count == 2 &&
                      service.Items.All(item => item.State == ModCatalogDownloadState.AlreadyPresent) &&
                      mods.Mods.Count == 2,
                    "re-downloading the same catalog packages must reuse existing local files");

                var wrongHash = new string('0', 64);
                await service.EnqueueAsync(new[]
                {
                    RequestFor("three.fbmod", wrongHash),
                    RequestFor("four.fbmod")
                });
                await service.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(15));
                Check(service.Items.Any(item => item.FileName == "three.fbmod" &&
                                                item.State == ModCatalogDownloadState.Failed) &&
                      service.Items.Any(item => item.FileName == "four.fbmod" &&
                                                item.State == ModCatalogDownloadState.Completed) &&
                      mods.Mods.Count == 3,
                    "one invalid queue item must fail without stopping later valid items");
            }

            await using var blocked = new ModCatalogDownloadService(
                paths, mods, builder, http, log, lifetime.Token, isGameRunning: () => true);
            var blockedRejected = false;
            try { await blocked.EnqueueAsync(new[] { RequestFor("one.fbmod") }); }
            catch (InvalidOperationException) { blockedRejected = true; }
            Check(blockedRejected, "the catalog queue must honor the existing BFV-running write gate");

            var dialogs = new FakeDialogs();
            var attachmentFolder = Path.Combine(root, "saved-attachments");
            Directory.CreateDirectory(attachmentFolder);
            var attachmentDestination = Path.Combine(attachmentFolder, "guide.txt");
            dialogs.SaveFileResult = attachmentDestination;
            await using (var attachmentService = new ModCatalogAttachmentDownloadService(
                             paths, dialogs, http, log, lifetime.Token, gameDirectory: () => null))
            {
                var request = new ModCatalogAttachmentDownloadRequest(
                    "catalog-mod:usage-guide:" + attachmentHash,
                    "catalog-mod", "usage-guide", "guide.txt",
                    new Uri("https://download.test/guide.txt"),
                    attachmentBytes.Length, attachmentHash, "revision-1");
                await attachmentService.DownloadAsync(request).WaitAsync(TimeSpan.FromSeconds(15));
                var saved = attachmentService.Get(request.Key);
                Check(saved is { State: ModCatalogAttachmentDownloadState.Completed } &&
                      File.Exists(attachmentDestination) &&
                      File.ReadAllBytes(attachmentDestination).SequenceEqual(attachmentBytes) &&
                      dialogs.SaveFileSuggestions.SequenceEqual(new[] { "guide.txt" }) &&
                      mods.Mods.Count == 3 &&
                      !File.Exists(Path.Combine(paths.ModsDirectory, "guide.txt")),
                    "a verified attachment must be saved only to the user-selected location without entering the MOD library");

                await attachmentService.OpenContainingFolderAsync(request.Key);
                Check(dialogs.OpenedPaths.Count == 1 &&
                      string.Equals(dialogs.OpenedPaths[0], attachmentFolder, StringComparison.OrdinalIgnoreCase),
                    "a saved attachment must reveal its containing folder without opening the file itself");

                dialogs.SaveFileResult = null;
                await attachmentService.DownloadAsync(request).WaitAsync(TimeSpan.FromSeconds(15));
                Check(attachmentService.Get(request.Key) is
                      {
                          State: ModCatalogAttachmentDownloadState.Completed,
                          SavedPath: var savedPath
                      } && string.Equals(savedPath, attachmentDestination, StringComparison.OrdinalIgnoreCase),
                    "closing the save picker after a previous save must preserve the completed attachment state");

                dialogs.SaveFileResult = Path.Combine(paths.ModsDirectory, "guide.txt");
                var protectedRequest = request with { Key = request.Key + ":protected" };
                await attachmentService.DownloadAsync(protectedRequest).WaitAsync(TimeSpan.FromSeconds(15));
                Check(attachmentService.Get(protectedRequest.Key) is
                      { State: ModCatalogAttachmentDownloadState.Failed } &&
                      !File.Exists(Path.Combine(paths.ModsDirectory, "guide.txt")),
                    "an attachment download must refuse the launcher-owned MOD library directory");

                dialogs.SaveFileResult = null;
                var canceledRequest = request with { Key = request.Key + ":picker-canceled" };
                await attachmentService.DownloadAsync(canceledRequest).WaitAsync(TimeSpan.FromSeconds(15));
                Check(attachmentService.Get(canceledRequest.Key) is null,
                    "closing the attachment save picker must leave no download state or file");
            }
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static async Task ModCatalogDownloadQueueAppend()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotCatalogAppendTests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new AppPaths(
                Path.Combine(root, "roaming"),
                Path.Combine(root, "local"),
                Path.Combine(root, "app"),
                Path.Combine(root, "data"));
            Directory.CreateDirectory(paths.BaseDirectory);
            var sourceDirectory = Path.Combine(root, "source");
            Directory.CreateDirectory(sourceDirectory);
            var sourceFiles = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var name in new[] { "first.fbmod", "second.fbmod", "third.fbmod" })
            {
                var path = Path.Combine(sourceDirectory, name);
                WriteModPackage(path, 5, "Catalog " + Path.GetFileNameWithoutExtension(name),
                    "Tester", "Vehicles", "1", "descriptor", string.Empty, "append-" + name);
                sourceFiles[name] = await File.ReadAllBytesAsync(path);
            }

            var firstRequestSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var handler = new AsyncStubHandler(async (request, cancellationToken) =>
            {
                var name = request.RequestUri!.AbsolutePath.TrimStart('/');
                if (name == "first.fbmod")
                {
                    firstRequestSeen.TrySetResult();
                    await releaseFirst.Task.WaitAsync(cancellationToken);
                }

                if (!sourceFiles.TryGetValue(name, out var bytes))
                    return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request };
                var content = new ByteArrayContent(bytes);
                content.Headers.ContentLength = bytes.Length;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = request,
                    Content = content
                };
            });
            using var http = new HttpClient(handler);
            var log = new LauncherLog(paths.LauncherLogPath);
            var mods = new ModManagerService(paths);
            var builder = new ModBuildService(paths, log);
            using var lifetime = new CancellationTokenSource();
            ModCatalogDownloadRequest RequestFor(string name)
            {
                var bytes = sourceFiles[name];
                var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                return new ModCatalogDownloadRequest(
                    "initial-" + name, "catalog-" + Path.GetFileNameWithoutExtension(name), "main",
                    "Catalog " + Path.GetFileNameWithoutExtension(name), name,
                    new Uri("https://download.test/" + name), bytes.Length, hash, "revision-1");
            }

            await using var service = new ModCatalogDownloadService(
                paths, mods, builder, http, log, lifetime.Token, isGameRunning: () => false);
            var firstAdded = await service.EnqueueAsync(new[] { RequestFor("first.fbmod") });
            await firstRequestSeen.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var duplicateAdded = await service.EnqueueAsync(new[] { RequestFor("first.fbmod") });
            var appended = await service.EnqueueAsync(new[]
            {
                RequestFor("second.fbmod"),
                RequestFor("first.fbmod"),
                RequestFor("third.fbmod"),
                RequestFor("second.fbmod")
            });
            var during = service.Items;
            Check(firstAdded == 1 &&
                  duplicateAdded == 0 &&
                  appended == 2 &&
                  service.IsBusy &&
                  service.ActiveCount == 3 &&
                  during.Count == 3 &&
                  during.Select(item => item.FileName).SequenceEqual(new[] { "first.fbmod", "second.fbmod", "third.fbmod" }) &&
                  during[0].State == ModCatalogDownloadState.Downloading &&
                  during[1].State == ModCatalogDownloadState.Queued &&
                  during[2].State == ModCatalogDownloadState.Queued,
                "running catalog downloads must accept newly appended requests, skip active duplicates and keep serial enqueue order");

            releaseFirst.TrySetResult();
            await service.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(15));
            Check(service.ActiveCount == 0 &&
                  !service.IsBusy &&
                  service.Items.Count == 3 &&
                  service.Items.All(item => item.State == ModCatalogDownloadState.Completed) &&
                  mods.Mods.Count == 3 &&
                  Directory.GetFiles(paths.ModsDirectory, "*.fbmod").Length == 3,
                "appended catalog downloads must drain in order and import every verified package");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static async Task ModBuildCacheAndLaunchPath()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotModBuildTests-" + Guid.NewGuid().ToString("N"));
        var gameRoot = Path.Combine(root, "Battlefield V");
        var paths = new AppPaths(
            Path.Combine(root, "roaming"),
            Path.Combine(root, "local"),
            Path.Combine(root, "launcher"),
            Path.Combine(root, "data"));
        string? launchPath = null;
        try
        {
            Directory.CreateDirectory(Path.Combine(gameRoot, "Data"));
            File.WriteAllText(Path.Combine(gameRoot, "bfv.exe"), "placeholder-game");
            File.WriteAllText(Path.Combine(gameRoot, "Data", "layout.toc"), "placeholder-layout");

            Directory.CreateDirectory(paths.ModRuntimeDirectory);
            foreach (var relative in new[]
                     {
                         "TongaPilot.FrostyBuilder.exe",
                         "FrostyCore.dll",
                         "FrostyModSupport.dll",
                         "FrostySdk.dll",
                         Path.Combine("Profiles", "BFVSDK.dll")
                     })
            {
                var path = Path.Combine(paths.ModRuntimeDirectory, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, relative);
            }
            Directory.CreateDirectory(Path.Combine(paths.ModRuntimeDirectory, "ThirdParty"));
            File.Copy(
                Path.Combine(AppContext.BaseDirectory, "TestData", "CryptBase.dll"),
                ModGameLoader.GetLoaderSourcePath(paths.ModRuntimeDirectory));

            var modsDirectory = Path.Combine(root, "mods");
            Directory.CreateDirectory(modsDirectory);
            var modPaths = Enumerable.Range(1, 2)
                .Select(index => Path.Combine(modsDirectory, $"0{index}.fbmod"))
                .ToArray();
            File.WriteAllText(modPaths[0], "mod-one");
            File.WriteAllText(modPaths[1], "mod-two");
            var mods = modPaths.Select(path => new InstalledMod
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = Path.GetFileName(path),
                FilePath = path,
                Sha256 = ModProfileStore.ComputeSha256(path),
                Size = new FileInfo(path).Length,
                Enabled = true
            }).ToArray();

            var builder = new ModBuildService(paths, new LauncherLog(paths.LauncherLogPath));
            var plan = builder.CreateBuildPlan(Path.Combine(gameRoot, "bfv.exe"), mods, CancellationToken.None);
            Check(plan.ModDataName.StartsWith("TongaPilot-", StringComparison.Ordinal) &&
                  plan.BuildId.Length == 12 &&
                  !plan.ModDataName.Any(char.IsWhiteSpace),
                "the generated MOD data name must be content-addressed and space-free");
            Check(builder.CreateBuildPlan(Path.Combine(gameRoot, "bfv.exe"), mods, CancellationToken.None).Fingerprint ==
                  plan.Fingerprint,
                "the same MODs, helper files and game files must produce the same build fingerprint");
            Check(ModBuildSteps.All.Count == 12 &&
                  ModBuildSteps.All.Select(step => step.Id).Distinct(StringComparer.Ordinal).Count() == 12 &&
                  ModBuildSteps.IndexOf(ModBuildSteps.ApplyMods) == 9,
                "the installation dialog and the Frosty helper must share twelve unique ordered steps");
            var structuredProgress = ModBuildService.ParseBuilderProgress(
                "{\"StepId\":\"apply-mods\",\"Label\":\"正在应用 MOD 资源…\",\"Subphase\":\"\",\"Percent\":42.5,\"CanCancel\":true}");
            var legacyProgress = ModBuildService.ParseBuilderProgress("正在加载游戏资源…\n37.5");
            Check(structuredProgress is
                  {
                      StepId: ModBuildSteps.ApplyMods,
                      Percent: 42.5,
                      AllowCancel: true
                  } &&
                  legacyProgress is
                  {
                      StepId: null,
                      Percent: 37.5
                  },
                "builder progress must accept both structured steps and the legacy two-line format");

            var dataDirectory = Path.Combine(plan.ModDataPath, "Data");
            Directory.CreateDirectory(dataDirectory);
            File.WriteAllText(Path.Combine(dataDirectory, "layout.toc"), "layout");
            File.WriteAllText(Path.Combine(dataDirectory, "initfs_win32"), "initfs");
            File.WriteAllText(Path.Combine(dataDirectory, "chunkmanifest"), "manifest");
            File.WriteAllText(Path.Combine(dataDirectory, "mods.json"),
                JsonSerializer.Serialize(plan.ModFileNames.Select(name => new { file_name = name })));
            builder.WriteManifest(plan, plan.ModDataPath);
            Check(builder.TryGetReusablePack(plan, out var cachedPath) &&
                  string.Equals(cachedPath, plan.ModDataPath, StringComparison.OrdinalIgnoreCase),
                "a complete pack with a matching manifest must be reusable");
            var loaderState = ModGameLoader.EnsureInstalledLayout(
                gameRoot, paths.ModRuntimeDirectory, paths.LauncherDataDirectory, null);
            Directory.CreateDirectory(Path.GetDirectoryName(paths.ModGameLoaderStatePath)!);
            File.WriteAllText(paths.ModGameLoaderStatePath, JsonSerializer.Serialize(loaderState));
            var loaderTarget = ModGameLoader.GetLoaderTargetPath(gameRoot);
            Check(loaderState.LoaderCreatedByLauncher && File.Exists(loaderTarget),
                "installing MODs must deploy the bundled game-side loader into the game folder");
            var progressUpdates = new List<OperationProgressUpdate>();
            Check(string.Equals(await builder.BuildAsync(Path.Combine(gameRoot, "bfv.exe"), mods,
                        CancellationToken.None, new ImmediateProgress<OperationProgressUpdate>(progressUpdates.Add)),
                    plan.ModDataPath, StringComparison.OrdinalIgnoreCase),
                "BuildAsync must reuse a matching pack without launching the builder");
            Check(progressUpdates.Count >= 2 &&
                  progressUpdates[^1].Percent == 100 &&
                  !string.IsNullOrWhiteSpace(progressUpdates[^1].Message),
                "BuildAsync must report validation and completion progress");
            Check(builder.HasActiveBuild, "a successful build must create the active build record");
            var active = builder.GetActiveBuildInfo();
            Check(active is not null &&
                  string.Equals(active.BuildId, plan.BuildId, StringComparison.OrdinalIgnoreCase) &&
                  active.Mods.Count == 2 &&
                  active.Mods[0].Name == "01.fbmod" &&
                  active.Mods[1].Name == "02.fbmod" &&
                  string.Equals(active.Mods[1].Sha256, mods[1].Sha256, StringComparison.OrdinalIgnoreCase),
                "the active build must list the built MODs in build order");
            var manifestPath = Path.Combine(paths.ModBuildsDirectory, plan.BuildId + ".json");
            using (var manifestDocument = JsonDocument.Parse(File.ReadAllText(manifestPath)))
            {
                var manifest = manifestDocument.RootElement;
                Check(manifest.GetProperty("Version").GetInt32() == 2 &&
                      manifest.GetProperty("RuntimeDigest").GetString() == plan.RuntimeDigest &&
                      manifest.GetProperty("GameDigest").GetString() == plan.GameDigest &&
                      manifest.GetProperty("BuiltMods").GetArrayLength() == 2 &&
                      manifest.GetProperty("BuiltMods")[0].GetProperty("Sha256").GetString() == mods[0].Sha256,
                    "the v2 build manifest must retain component, game and per-MOD identity");
            }
            File.Delete(loaderTarget);
            var missingLoaderRejected = false;
            try
            {
                _ = await builder.GetActiveModDataPathAsync(
                    Path.Combine(gameRoot, "bfv.exe"), CancellationToken.None);
            }
            catch (InvalidDataException)
            {
                missingLoaderRejected = true;
            }
            Check(missingLoaderRejected,
                "an active MOD build must not launch when the game-side loader is missing");
            loaderState = ModGameLoader.EnsureInstalledLayout(
                gameRoot, paths.ModRuntimeDirectory, paths.LauncherDataDirectory, loaderState);
            File.WriteAllText(paths.ModGameLoaderStatePath, JsonSerializer.Serialize(loaderState));
            ModGameLoader.ValidateInstalledLayout(
                gameRoot, paths.LauncherDataDirectory, loaderState);
            Check(string.Equals(await builder.GetActiveModDataPathAsync(
                        Path.Combine(gameRoot, "bfv.exe"), CancellationToken.None),
                    plan.ModDataPath, StringComparison.OrdinalIgnoreCase),
                "the active build must resolve without rebuilding");

            var gameLoaderStateJson = File.ReadAllText(paths.ModGameLoaderStatePath);
            File.Delete(paths.ModGameLoaderStatePath);
            Check(string.Equals(await builder.GetActiveModDataPathAsync(
                        Path.Combine(gameRoot, "bfv.exe"), CancellationToken.None),
                    plan.ModDataPath, StringComparison.OrdinalIgnoreCase),
                "a missing game-loader ownership record must not block an otherwise valid launch layout");
            File.WriteAllText(paths.ModGameLoaderStatePath, "{broken");
            Check(string.Equals(await builder.GetActiveModDataPathAsync(
                        Path.Combine(gameRoot, "bfv.exe"), CancellationToken.None),
                    plan.ModDataPath, StringComparison.OrdinalIgnoreCase),
                "a damaged game-loader ownership record must not block an otherwise valid launch layout");
            File.WriteAllText(paths.ModGameLoaderStatePath, gameLoaderStateJson);

            var builderFilePath = Path.Combine(paths.ModRuntimeDirectory, "TongaPilot.FrostyBuilder.exe");
            File.WriteAllText(builderFilePath, "changed-builder");
            Check(string.Equals(await builder.GetActiveModDataPathAsync(
                        Path.Combine(gameRoot, "bfv.exe"), CancellationToken.None),
                    plan.ModDataPath, StringComparison.OrdinalIgnoreCase),
                "an install-time launcher component change must not block an already complete active pack");
            File.WriteAllText(builderFilePath, "TongaPilot.FrostyBuilder.exe");

            var gameExecutablePath = Path.Combine(gameRoot, "bfv.exe");
            File.WriteAllText(gameExecutablePath, "changed-game");
            string? gameMismatchMessage = null;
            try
            {
                _ = await builder.GetActiveModDataPathAsync(gameExecutablePath, CancellationToken.None);
            }
            catch (InvalidOperationException ex)
            {
                gameMismatchMessage = ex.Message;
            }
            File.WriteAllText(gameExecutablePath, "placeholder-game");
            Check(gameMismatchMessage == "BFV 游戏文件已更新，已安装的 MOD 数据需要重新安装。",
                "a game file change must invalidate the build with only the concise reinstall reason");

            File.WriteAllText(modPaths[1], "mod-two-changed");
            var changedMods = mods.Select(CloneInstalledMod).ToArray();
            changedMods[1].Sha256 = ModProfileStore.ComputeSha256(modPaths[1]);
            changedMods[1].Size = new FileInfo(modPaths[1]).Length;
            var changedPlan = builder.CreateBuildPlan(
                Path.Combine(gameRoot, "bfv.exe"), changedMods, CancellationToken.None);
            Check(changedPlan.BuildId != plan.BuildId,
                "changing MOD contents under the same file name must invalidate the build identity");
            Check(!builder.TryGetReusablePack(changedPlan, out _),
                "a pack for different MOD contents must not be reused");
            Check(string.Equals(await builder.GetActiveModDataPathAsync(
                        Path.Combine(gameRoot, "bfv.exe"), CancellationToken.None),
                    plan.ModDataPath, StringComparison.OrdinalIgnoreCase),
                "changing an installed source file must not alter the already active build");
            builder.ClearActiveBuild();
            Check(!builder.HasActiveBuild &&
                  await builder.GetActiveModDataPathAsync(
                      Path.Combine(gameRoot, "bfv.exe"), CancellationToken.None) is null,
                "clearing the active build must stop MOD launch without deleting cached data");
            Check(!File.Exists(loaderTarget) && !File.Exists(paths.ModGameLoaderStatePath),
                "clearing the active build must restore a launcher-created game loader layout");
            Check(Directory.Exists(plan.ModDataPath),
                "clearing the active build must leave cached MOD data available for reuse");
            File.WriteAllText(paths.ModActiveBuildPath, "{broken");
            Check(builder.HasActiveBuild && builder.GetActiveBuildInfo() is null,
                "a corrupted active build record must not be shown as a built result");
            var corruptedActiveRejected = false;
            try
            {
                _ = await builder.GetActiveModDataPathAsync(
                    Path.Combine(gameRoot, "bfv.exe"), CancellationToken.None);
            }
            catch (InvalidDataException)
            {
                corruptedActiveRejected = true;
            }
            Check(corruptedActiveRejected,
                "a corrupted active build record must block MOD launch instead of silently dropping MODs");
            builder.ClearActiveBuild();
            Check(!builder.HasActiveBuild,
                "a corrupted active build record must remain clearable from MOD management");

            var duplicateDirectory = Path.Combine(root, "duplicate-mod");
            Directory.CreateDirectory(duplicateDirectory);
            var duplicatePath = Path.Combine(duplicateDirectory, "01.fbmod");
            File.WriteAllText(duplicatePath, "duplicate-name");
            var duplicateMods = new[]
            {
                mods[0],
                new InstalledMod
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Name = "01.fbmod",
                    FilePath = duplicatePath,
                    Sha256 = ModProfileStore.ComputeSha256(duplicatePath),
                    Size = new FileInfo(duplicatePath).Length,
                    Enabled = true
                }
            };
            var duplicateRejected = false;
            try
            {
                _ = builder.CreateBuildPlan(
                    Path.Combine(gameRoot, "bfv.exe"), duplicateMods, CancellationToken.None);
            }
            catch (InvalidDataException)
            {
                duplicateRejected = true;
            }
            Check(duplicateRejected, "two enabled MODs with the same file name must be rejected");

            launchPath = await builder.PrepareLaunchPathAsync(plan.ModDataPath, CancellationToken.None);
            Check(!launchPath.Any(char.IsWhiteSpace),
                "the Steam/EA launch path must not contain whitespace");
            var target = new DirectoryInfo(launchPath).ResolveLinkTarget(returnFinalTarget: true);
            Check(target is not null && string.Equals(
                    Path.GetFullPath(target.FullName), Path.GetFullPath(plan.ModDataPath),
                    StringComparison.OrdinalIgnoreCase),
                "the no-space launch path must resolve to the generated MOD data folder");
            Directory.Delete(launchPath);
            launchPath = null;
            File.WriteAllText(paths.ModActiveBuildPath, JsonSerializer.Serialize(
                new { Version = 1, BuildId = plan.BuildId },
                new JsonSerializerOptions { WriteIndented = true }));
            builder.RemoveInstalledDataForMod(mods[0].Id);
            Check(!builder.HasActiveBuild &&
                  !File.Exists(manifestPath) &&
                  !Directory.Exists(plan.ModDataPath),
                "uninstalling a plugin must remove its active state, cache manifest and installed ModData output");
            Check(File.Exists(modPaths[0]),
                "uninstalling a plugin must never delete the original local .fbmod file");
        }
        finally
        {
            if (launchPath is not null && Directory.Exists(launchPath))
            {
                try { Directory.Delete(launchPath); } catch { }
            }
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static Task ModGameLoaderLayout()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotGameLoaderTests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var game = Path.Combine(root, "Battlefield V");
            var otherGame = Path.Combine(root, "Battlefield V Two");
            var foreignGame = Path.Combine(root, "Battlefield V Three");
            var runtime = Path.Combine(root, "launcher", "Frosty");
            var launcherData = Path.Combine(root, "data");
            foreach (var directory in new[] { game, otherGame, foreignGame, Path.Combine(runtime, "ThirdParty"), launcherData })
                Directory.CreateDirectory(directory);
            foreach (var directory in new[] { game, otherGame, foreignGame })
                File.WriteAllText(Path.Combine(directory, "bfv.exe"), "placeholder-game");

            var loaderBytes = Encoding.UTF8.GetBytes("test-loader-bytes");
            var loaderSha256 = Convert.ToHexString(SHA256.HashData(loaderBytes));
            var sourcePath = ModGameLoader.GetLoaderSourcePath(runtime);
            File.WriteAllBytes(sourcePath, loaderBytes);

            var loaderTarget = ModGameLoader.GetLoaderTargetPath(game);
            var bcryptTarget = ModGameLoader.GetBcryptTargetPath(game);
            File.WriteAllText(bcryptTarget, "original-bcrypt");

            var badSourceRejected = false;
            try
            {
                _ = ModGameLoader.EnsureInstalledLayout(game, runtime, launcherData, null);
            }
            catch (InvalidDataException)
            {
                badSourceRejected = true;
            }
            Check(badSourceRejected && !File.Exists(loaderTarget) && File.Exists(bcryptTarget),
                "loader layout must reject a mismatched bundled loader before changing the game folder");

            var originalBcryptSha256 = ModGameLoader.ComputeSha256(bcryptTarget);
            var state = ModGameLoader.EnsureInstalledLayout(
                game, runtime, launcherData, null, loaderSha256);
            Check(state.LoaderCreatedByLauncher &&
                  state.BcryptWasPresent &&
                  state.BcryptOriginalSha256 == originalBcryptSha256 &&
                  ModGameLoader.IsExpectedLoader(loaderTarget, loaderSha256) &&
                  !File.Exists(bcryptTarget) &&
                  ModGameLoader.IsRegularFile(state.BcryptBackupPath) &&
                  ModGameLoader.ComputeSha256(state.BcryptBackupPath) == originalBcryptSha256,
                "loader layout must deploy CryptBase.dll and back up and quarantine bcrypt.dll");
            ModGameLoader.ValidateInstalledLayout(game, launcherData, state, loaderSha256);

            var backupPath = state.BcryptBackupPath;
            state = ModGameLoader.EnsureInstalledLayout(
                game, runtime, launcherData, state, loaderSha256);
            Check(state.LoaderCreatedByLauncher &&
                  state.BcryptWasPresent &&
                  state.BcryptBackupPath == backupPath &&
                  ModGameLoader.IsRegularFile(backupPath),
                "ensuring the loader layout again must be idempotent");

            File.Delete(loaderTarget);
            var missingLoaderRejected = false;
            try
            {
                ModGameLoader.ValidateInstalledLayout(game, launcherData, state, loaderSha256);
            }
            catch (InvalidDataException)
            {
                missingLoaderRejected = true;
            }
            Check(missingLoaderRejected,
                "launch validation must reject a missing game-side MOD loader");
            state = ModGameLoader.EnsureInstalledLayout(
                game, runtime, launcherData, state, loaderSha256);
            ModGameLoader.ValidateInstalledLayout(game, launcherData, state, loaderSha256);

            File.WriteAllText(bcryptTarget, "unexpected-bcrypt");
            var changedLayoutRejected = false;
            try
            {
                ModGameLoader.ValidateInstalledLayout(game, launcherData, state, loaderSha256);
            }
            catch (InvalidDataException)
            {
                changedLayoutRejected = true;
            }
            Check(changedLayoutRejected,
                "launch validation must reject an unexpected game-directory bcrypt.dll");

            state = ModGameLoader.EnsureInstalledLayout(
                game, runtime, launcherData, state, loaderSha256);
            ModGameLoader.ValidateInstalledLayout(game, launcherData, state, loaderSha256);
            ModGameLoader.RestoreOriginalLayout(game, launcherData, state);
            Check(!File.Exists(loaderTarget) &&
                  File.Exists(bcryptTarget) &&
                  ModGameLoader.ComputeSha256(bcryptTarget) == state.BcryptOriginalSha256 &&
                  !File.Exists(state.BcryptBackupPath),
                "restoring must remove a launcher-created loader and restore bcrypt.dll from backup");

            var otherLoaderTarget = ModGameLoader.GetLoaderTargetPath(otherGame);
            File.Copy(sourcePath, otherLoaderTarget);
            var existingState = ModGameLoader.EnsureInstalledLayout(
                otherGame, runtime, launcherData, null, loaderSha256);
            Check(!existingState.LoaderCreatedByLauncher &&
                  !existingState.BcryptWasPresent &&
                  ModGameLoader.IsExpectedLoader(otherLoaderTarget, loaderSha256),
                "a pre-existing matching Frosty loader must be reused without taking ownership");
            ModGameLoader.ValidateInstalledLayout(otherGame, launcherData, existingState, loaderSha256);
            ModGameLoader.RestoreOriginalLayout(otherGame, launcherData, existingState);
            Check(File.Exists(otherLoaderTarget),
                "restoring must preserve a pre-existing Frosty loader");

            var foreignLoaderTarget = ModGameLoader.GetLoaderTargetPath(foreignGame);
            File.WriteAllText(foreignLoaderTarget, "foreign-loader");
            var foreignRejected = false;
            try
            {
                _ = ModGameLoader.EnsureInstalledLayout(
                    foreignGame, runtime, launcherData, null, loaderSha256);
            }
            catch (InvalidDataException)
            {
                foreignRejected = true;
            }
            Check(foreignRejected &&
                  File.ReadAllText(foreignLoaderTarget) == "foreign-loader",
                "loader layout must refuse to replace an unrecognized CryptBase.dll");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static InstalledMod CloneInstalledMod(InstalledMod mod) => new()
    {
        Id = mod.Id,
        Name = mod.Name,
        Title = mod.Title,
        Author = mod.Author,
        Category = mod.Category,
        Version = mod.Version,
        ModPageLink = mod.ModPageLink,
        IconHash = mod.IconHash,
        FilePath = mod.FilePath,
        Sha256 = mod.Sha256,
        Size = mod.Size,
        Installed = mod.Installed,
        Enabled = mod.Enabled
    };

    private static void WriteModPackage(
        string path,
        uint formatVersion,
        string title,
        string author,
        string category,
        string version,
        string description,
        string link,
        string payload = "payload",
        byte[]? icon = null)
    {
        WriteRawModHeader(path, formatVersion, "bfv", title, author, category, version, description, link, payload, icon);
    }

    private static void WriteRawModHeader(
        string path,
        uint formatVersion,
        string profile,
        string title,
        string author,
        string category,
        string version,
        string description,
        string link,
        string payload = "payload",
        byte[]? icon = null)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var writer = new BinaryWriter(stream, new UTF8Encoding(false), leaveOpen: false);
        var hasIcon = icon is { Length: > 0 };
        writer.Write(0x01005954534F5246UL);
        writer.Write(formatVersion);
        var dataOffsetPosition = stream.Position;
        writer.Write(0L);
        writer.Write(hasIcon ? 1 : 0);
        if (formatVersion >= 6)
            WriteNullTerminated(writer, profile);
        else
        {
            var bytes = Encoding.UTF8.GetBytes(profile);
            writer.Write7BitEncodedInt(bytes.Length);
            writer.Write(bytes);
        }
        writer.Write(0u);
        foreach (var value in new[] { title, author, category, version, description, link })
            WriteNullTerminated(writer, value);
        if (hasIcon)
        {
            writer.Write(1); // resource count
            writer.Write((byte)0); // embedded resource
            writer.Write(0); // resource index
            WriteNullTerminated(writer, "icon");
            writer.Write(new byte[20]); // SHA-1 placeholder
            writer.Write((long)icon!.Length);
            writer.Write((byte)0); // flags
            writer.Write(0); // handler hash
            WriteNullTerminated(writer, string.Empty);
            writer.Write(0); // bundles to add
            writer.Flush();
            var dataOffset = stream.Position;
            writer.Write(0L); // icon data offset within the data section
            writer.Write((long)icon.Length);
            writer.Write(icon);
            writer.Flush();
            stream.Position = dataOffsetPosition;
            writer.Write(dataOffset);
            writer.Flush();
            stream.Position = stream.Length;
        }
        else
        {
            writer.Write(Encoding.UTF8.GetBytes(payload));
        }
    }

    private static void WriteNullTerminated(BinaryWriter writer, string value)
    {
        writer.Write(Encoding.UTF8.GetBytes(value));
        writer.Write((byte)0);
    }

    private static Task EaacRenameFlow()
    {
        var directory = Path.Combine(Path.GetTempPath(), "TongaPilotEaacTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var gamePath = Path.Combine(directory, "bfv.exe");
            File.WriteAllText(gamePath, "placeholder");
            var active = Path.Combine(directory, EaacBypass.ActiveFileName);
            var backup = Path.Combine(directory, EaacBypass.BackupFileName);

            File.WriteAllText(active, "active-original");
            var disabled = EaacBypass.Disable(gamePath);
            Check(disabled.Outcome == EaacBypassOutcome.Disabled, "disable did not succeed");
            Check(!File.Exists(active) && File.Exists(backup), "disable did not rename active to .bak");
            Check(File.ReadAllText(backup) == "active-original", "backup contents changed");

            var restored = EaacBypass.Restore(gamePath);
            Check(restored.Outcome == EaacBypassOutcome.Restored, "restore did not succeed");
            Check(File.Exists(active) && !File.Exists(backup), "restore did not rename .bak back");
            Check(File.ReadAllText(active) == "active-original", "restored contents changed");

            File.WriteAllText(backup, "stale-backup");
            var disabledAgain = EaacBypass.Disable(gamePath);
            Check(disabledAgain.Outcome == EaacBypassOutcome.Disabled, "second disable did not succeed: " + disabledAgain.Message);
            Check(File.ReadAllText(backup) == "active-original", "disable did not overwrite the stale backup");
            Check(!File.Exists(active), "second disable left the active file");

            Check(EaacBypass.Restore(gamePath).Outcome == EaacBypassOutcome.Restored, "second restore failed");

            File.Delete(active);
            File.WriteAllText(backup, "already-disabled");
            Check(EaacBypass.Disable(gamePath).Outcome == EaacBypassOutcome.AlreadyDisabled,
                "already-disabled state was not detected");
            Check(EaacBypass.Restore(gamePath).Outcome == EaacBypassOutcome.Restored,
                "already-disabled state could not be restored");

            File.Delete(active);
            File.Delete(backup);
            Check(EaacBypass.Disable(gamePath).Outcome == EaacBypassOutcome.NotInstalled,
                "missing EAAC files were not detected on disable");
            Check(EaacBypass.Restore(gamePath).Outcome == EaacBypassOutcome.NotInstalled,
                "missing EAAC files were not detected on restore");

            File.WriteAllText(active, "active-current");
            File.WriteAllText(backup, "backup-current");
            Check(EaacBypass.Restore(gamePath).Outcome == EaacBypassOutcome.Conflict,
                "conflicting EAAC files were not detected");
            Check(File.Exists(active) && File.Exists(backup), "conflicting files were modified");
            Check(File.ReadAllText(active) == "active-current", "conflicting active file was modified");
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static Task ServerSettingsStoreRoundTrip()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotServerSettingsTests-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var path = Path.Combine(root, "nested", "ServerSettings.txt");
            Check(ServerSettingsStore.TryLoad(path) is null, "missing ServerSettings.txt should return null");

            const string text = "SyncedBFSettings.RoundTimeLimit 101\n说明 中文\n";
            ServerSettingsStore.Save(path, text);
            var bytes = File.ReadAllBytes(path);
            Check(bytes.Length >= 3 &&
                  !(bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                "ServerSettings.txt must be saved as UTF-8 without BOM");
            Check(ServerSettingsStore.TryLoad(path) == text, "ServerSettings.txt did not round-trip");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static Task BattlefieldMapCatalogTests()
    {
        var maps = BattlefieldMapCatalog.SelectableMaps;
        var expectedPaths = new[]
        {
            "Levels/MP/MP_ArcticFjell/MP_ArcticFjell",
            "Levels/MP/MP_ArcticFjord/MP_ArcticFjord",
            "Levels/MP/MP_Arras/MP_Arras",
            "Levels/MP/MP_Devastation/MP_Devastation",
            "Levels/MP/MP_Rotterdam/MP_Rotterdam",
            "Levels/MP/MP_Escaut/MP_Escaut",
            "Live/FactionSwap/MP_Escaut_US/MP_Escaut_US",
            "Levels/MP/MP_Foxhunt/MP_Foxhunt",
            "Levels/MP/MP_Halfaya/MP_Halfaya",
            "Live/Bunker/Levels/MP/MP_Bunker/MP_Bunker",
            "Live/Cairo/Levels/CMP_Libya/MP_Libya",
            "Live/Cairo/Levels/CMP_Norway/MP_Norway",
            "Live/Cairo/Levels/CMP_Provence/MP_Provence",
            "Live/FactionSwap/MP_Hannut_US/MP_Hannut_US",
            "Season1/Levels/MP/MP_Hannut/MP_Hannut",
            "Live/Greece/Crete/Levels/MP/MP_Crete/MP_Crete",
            "Live/Greece/Kalamas/Levels/MP/MP_Kalamas/MP_Kalamas",
            "Live/Pacific/Levels/MP/MP_IwoJima/MP_IwoJima",
            "Live/Pacific/Levels/MP/MP_Jungle/MP_Jungle",
            "Live/Pacific/Levels/MP/MP_TropicIslands/MP_TropicIslands",
            "Live/Pacific/Levels/MP/MP_WakeIsland/MP_WakeIsland",
            "Live/SandAndSea/Levels/MP_SandAndSea/MP_SandAndSea",
            "Dakar/Levels/DK_Norway/DK_Norway",
            "WeeklyExperiences/Levels/MP/MP_GOps_Chapter2_Arras/MP_GOps_Chapter2_Arras",
            "WeeklyExperiences/Levels/MP/MP_WE_Grind_ArcticFjord/MP_WE_Grind_ArcticFjord",
            "WeeklyExperiences/Levels/MP/MP_WE_Grind_Devastation/MP_WE_Grind_Devastation",
            "WeeklyExperiences/Levels/MP/MP_WE_Grind_Escaut/MP_WE_Grind_Escaut",
            "WeeklyExperiences/Levels/MP/MP_WE_Grind_Rotterdam/MP_WE_Grind_Rotterdam",
            "WeeklyExperiences/Levels/MP/MP_WE_Fortress_Devastation/MP_WE_Fortress_Devastation",
            "WeeklyExperiences/Levels/MP/MP_WE_Fortress_Halfaya/MP_WE_Fortress_Halfaya"
        };

        Check(maps.Count == 30, "the selector should contain the BFV regular maps, faction swaps, Firestorm, and weekly experiences");
        Check(maps.Select(map => map.LevelPath).Order(StringComparer.OrdinalIgnoreCase)
                  .SequenceEqual(expectedPaths.Order(StringComparer.OrdinalIgnoreCase)),
            "selectable map paths do not match the reviewed BFV catalog");
        Check(maps.Skip(maps.Count - 6).Select(map => map.InternalId).SequenceEqual(new[]
            {
                "MP_WE_Grind_ArcticFjord", "MP_WE_Grind_Devastation", "MP_WE_Grind_Escaut",
                "MP_WE_Grind_Rotterdam", "MP_WE_Fortress_Devastation", "MP_WE_Fortress_Halfaya"
            }),
            "weekly experience maps must remain at the end of the selectable map list");
        Check(maps.Select(map => map.LevelPath).Distinct(StringComparer.OrdinalIgnoreCase).Count() == maps.Count &&
              maps.Select(map => map.InternalId).Distinct(StringComparer.OrdinalIgnoreCase).Count() == maps.Count,
            "selectable maps contain duplicated paths or internal ids");
        Check(maps.All(map => map.LevelPath.EndsWith("/" + map.InternalId, StringComparison.OrdinalIgnoreCase)),
            "a selectable backend path does not end in its expected BFV internal id");
        Check(maps.All(map => !string.IsNullOrWhiteSpace(map.ChineseName) &&
                              LauncherLocalization.EnglishTranslations.ContainsKey(map.ChineseName)),
            "a selectable BFV map is missing its Simplified Chinese or English display name");
        Check(BattlefieldMapCatalog.IsSelectablePath(
                  "Live/Greece/Kalamas/Levels/MP/MP_Kalamas/MP_Kalamas") &&
              BattlefieldMapCatalog.IsSelectablePath("Live/FactionSwap/MP_Escaut_US/MP_Escaut_US"),
            "the Marita or Twisted Steel US path is missing from the selector catalog");
        Check(BattlefieldMapCatalog.IsSelectablePath("Dakar/Levels/DK_Norway/DK_Norway") &&
              BattlefieldMapCatalog.FindForDisplay("DK_Norway")?.InternalId == "DK_Norway" &&
              !BattlefieldMapCatalog.IsSelectablePath("Levels/MP/MP_Amiens/MP_Amiens") &&
              BattlefieldMapCatalog.IsSelectablePath(
                  "WeeklyExperiences/Levels/MP/MP_WE_Grind_Rotterdam/MP_WE_Grind_Rotterdam") &&
              BattlefieldMapCatalog.FindForDisplay("MP_WE_Grind_Rotterdam")?.InternalId == "MP_WE_Grind_Rotterdam" &&
              BattlefieldMapCatalog.TryGetChineseName("Dakar/Levels/DK_Norway/DK_Norway", out var firestormName) &&
              firestormName == "半岛",
            "a BF1 level became selectable, a weekly-experience level is missing, or Firestorm metadata is missing");
        // Map titles, matched by string ID in the game's fs_cn_loc and fs_us_loc tables.
        var titles = new Dictionary<string, (string Chinese, string English)>
        {
            ["MP_ArcticFjell"] = ("菲耶尔 652", "Fjell 652"),
            ["MP_ArcticFjord"] = ("纳尔维克", "Narvik"),
            ["MP_Arras"] = ("阿拉斯", "Arras"),
            ["MP_Devastation"] = ("荒废之地", "Devastation"),
            ["MP_Rotterdam"] = ("鹿特丹", "Rotterdam"),
            ["MP_Escaut"] = ("扭曲钢铁", "Twisted Steel"),
            ["MP_Escaut_US"] = ("扭曲钢铁", "Twisted Steel"),
            ["MP_Foxhunt"] = ("小型机场", "Aerodrome"),
            ["MP_Halfaya"] = ("岩漠", "Hamada"),
            ["MP_Bunker"] = ("地下行动", "Operation Underground"),
            ["MP_Libya"] = ("迈尔季营地", "Al Marj Encampment"),
            ["MP_Norway"] = ("罗弗敦群岛", "Lofoten Islands"),
            ["MP_Provence"] = ("普罗旺斯", "Provence"),
            ["MP_Hannut"] = ("战车风暴", "Panzerstorm"),
            ["MP_Hannut_US"] = ("战车风暴", "Panzerstorm"),
            ["MP_Crete"] = ("水星", "Mercury"),
            ["MP_Kalamas"] = ("马瑞塔", "Marita"),
            ["MP_IwoJima"] = ("硫磺岛", "Iwo Jima"),
            ["MP_Jungle"] = ("所罗门群岛", "Solomon Islands"),
            ["MP_TropicIslands"] = ("太平洋风暴", "Pacific Storm"),
            ["MP_WakeIsland"] = ("威克岛", "Wake Island"),
            ["MP_SandAndSea"] = ("艾尔舒丹", "Al Sundan"),
            ["DK_Norway"] = ("半岛", "Halvøy"),
            ["MP_GOps_Chapter2_Arras"] = ("阿拉斯", "Arras"),
            ["MP_WE_Grind_ArcticFjord"] = ("纳尔维克", "Narvik"),
            ["MP_WE_Grind_Devastation"] = ("荒废之地", "Devastation"),
            ["MP_WE_Grind_Escaut"] = ("扭曲钢铁", "Twisted Steel"),
            ["MP_WE_Grind_Rotterdam"] = ("鹿特丹", "Rotterdam"),
            ["MP_WE_Fortress_Devastation"] = ("荒废之地", "Devastation"),
            ["MP_WE_Fortress_Halfaya"] = ("岩漠", "Hamada")
        };
        foreach (var map in maps)
        {
            var title = titles[map.InternalId];
            Check(BattlefieldMapCatalog.TryGetChineseName(map.LevelPath, out var name) &&
                  name == title.Chinese && LauncherLocalization.EnglishTranslations[name] == title.English,
                $"incorrect BFV map title for {map.InternalId}");
        }

        foreach (var (alias, expected) in new[]
        {
            ("MP_Marita", "MP_Kalamas"), ("MP_TwistedSteel", "MP_Escaut"),
            ("MP_Aerodrome", "MP_Foxhunt"), ("MP_AfricanFox", "MP_Foxhunt"),
            ("MP_WE_Grind_Devastation", "MP_WE_Grind_Devastation"),
            ("MP_WE_Fortress_Devastation", "MP_WE_Fortress_Devastation")
        })
        {
            var path = $@"directory\{alias.ToLowerInvariant()}\";
            Check(BattlefieldMapCatalog.FindForDisplay(path)?.InternalId == expected &&
                  BattlefieldMapCatalog.ResolveSelection(path) == maps.Single(m => m.InternalId == expected).LevelPath &&
                  !BattlefieldMapCatalog.IsSelectablePath(path), $"incorrect map alias handling for {alias}");
        }
        Check(BattlefieldMapCatalog.ResolveSelection("Levels/MP/MP_Amiens/MP_Amiens") is null &&
              BattlefieldMapCatalog.FindForDisplay("MP_Unknown") is null, "unknown map mistaken for a BFV level");
        foreach (var id in new[] { "MP_Escaut", "MP_Hannut" })
        {
            Check(BattlefieldMapCatalog.FindForDisplay(id)?.Teams == BattlefieldTeams.UnitedKingdomGermany &&
                  BattlefieldMapCatalog.FindForDisplay(id + "_US")?.Teams == BattlefieldTeams.UnitedStatesGermany,
                $"faction swap mismatch for {id}");
        }
        Check(BattlefieldMapCatalog.FindForDisplay("MP_Jungle")?.Teams == BattlefieldTeams.UnitedStatesJapan,
            "Solomon Islands must use US and Japan");

        var modes = BattlefieldModeCatalog.SelectableModes;
        Check(BattlefieldModeCatalog.Groups.Select(g => g.ChineseName).SequenceEqual(new[]
            {
                "大规模行动", "前哨", "前线", "抢攻", "突破模式", "突袭", "团队死斗", "小队征服", "征服", "火线风暴"
            }) && modes.Count == 17 && modes.Select(m => m.ModeId).Distinct().Count() == modes.Count,
            "mode groups or concrete modes differ from the reviewed catalog");
        Check(modes.All(m => LauncherLocalization.EnglishTranslations.ContainsKey(m.ChineseName)) &&
              BattlefieldModeCatalog.DisplayName("FinalStand0") == "最终之战" &&
              BattlefieldModeCatalog.DisplayName("FinalStandAlone0") == "最终孤战" &&
              BattlefieldModeCatalog.DisplayName("DakarSolo0") == "火线风暴（单人）" &&
              BattlefieldModeCatalog.DisplayName("DakarDuo0") == "火线风暴（双人）" &&
              BattlefieldModeCatalog.DisplayName("DakarSquad0") == "火线风暴（小队）" &&
              BattlefieldModeCatalog.DisplayName("RushLarge0") == "突袭模式（大型）" &&
              BattlefieldModeCatalog.DisplayName("SquadConquestTMNT0") == "小队征服锦标赛",
            "mode titles do not match the BFV localization tables");

        // Read per level, independently of the launcher's mode-first representation.
        var included = new Dictionary<string, string>
        {
            ["MP_ArcticFjell"] = "Breakthrough0 Conquest0 Domination0 FinalStand0 FinalStandAlone0 SquadConquest0 TeamDeathMatch0",
            ["MP_ArcticFjord"] = "Airborne0 Breakthrough0 Conquest0 Domination0 FrontlinesMedium0 Rush0 SquadConquest0 TeamDeathMatch0",
            ["MP_Arras"] = "Breakthrough0 Conquest0 Domination0 FinalStand0 FinalStandAlone0 Frontlines0 FrontlinesMedium0 Outpost0 SquadConquest0 SquadConquestTMNT0 TeamDeathMatch0",
            ["MP_Devastation"] = "Breakthrough0 Conquest0 Domination0 FinalStand0 FinalStandAlone0 Frontlines0 FrontlinesMedium0 Rush0 SquadConquest0 TeamDeathMatch0",
            ["MP_Rotterdam"] = "Airborne0 Breakthrough0 Conquest0 Domination0 FrontlinesMedium0 Rush0 SquadConquest0 SquadConquestTMNT0 TeamDeathMatch0",
            ["MP_Escaut"] = "Airborne0 Breakthrough0 Conquest0 Domination0 FrontlinesMedium0 Outpost0 Rush0 TeamDeathMatch0",
            ["MP_Escaut_US"] = "Airborne0 Breakthrough0 Conquest0 Domination0 FrontlinesMedium0 Outpost0 Rush0 TeamDeathMatch0",
            ["MP_Foxhunt"] = "Breakthrough0 Conquest0 Domination0 FinalStand0 FinalStandAlone0 FrontlinesMedium0 Outpost0 TeamDeathMatch0",
            ["MP_Halfaya"] = "Airborne0 Breakthrough0 Conquest0 Domination0 FrontlinesMedium0 SquadConquest0 SquadConquestTMNT0 TeamDeathMatch0",
            ["MP_Bunker"] = "Breakthrough0 Conquest0 Rush0 SquadConquest0 TeamDeathMatch0",
            ["MP_Libya"] = "Breakthrough0 Conquest0 Domination0 SquadConquest0 TeamDeathMatch0",
            ["MP_Norway"] = "Domination0 SquadConquest0 TeamDeathMatch0",
            ["MP_Provence"] = "Breakthrough0 Conquest0 Domination0 SquadConquest0 TeamDeathMatch0",
            ["MP_Hannut_US"] = "Airborne0 Breakthrough0 Conquest0 Domination0 TeamDeathMatch0",
            ["MP_Hannut"] = "Airborne0 Breakthrough0 Conquest0 Domination0 TeamDeathMatch0",
            ["MP_Crete"] = "Breakthrough0 Conquest0 Domination0 FinalStand0 FrontlinesMedium0 Outpost0 Rush0 SquadConquest0 TeamDeathMatch0",
            ["MP_Kalamas"] = "Breakthrough0 Conquest0 Domination0 Frontlines0 FrontlinesMedium0 SquadConquest0 TeamDeathMatch0",
            ["MP_IwoJima"] = "Breakthrough0 Conquest0 Outpost0 SquadConquest0 TeamDeathMatch0",
            ["MP_Jungle"] = "Breakthrough0 Conquest0 SquadConquest0 TeamDeathMatch0",
            ["MP_TropicIslands"] = "Breakthrough0 Conquest0 Outpost0 SquadConquest0 TeamDeathMatch0",
            ["MP_WakeIsland"] = "Breakthrough0 Conquest0 Rush0 SquadConquest0 TeamDeathMatch0",
            ["MP_SandAndSea"] = "Breakthrough0 Conquest0 FrontlinesMedium0 SquadConquest0 TeamDeathMatch0",
            ["DK_Norway"] = "DakarDuo0 DakarSolo0 DakarSquad0",
            ["MP_GOps_Chapter2_Arras"] = "FinalStand0 Rush0 RushLarge0",
            ["MP_WE_Grind_ArcticFjord"] = "Conquest0",
            ["MP_WE_Grind_Devastation"] = "Conquest0",
            ["MP_WE_Grind_Escaut"] = "Conquest0",
            ["MP_WE_Grind_Rotterdam"] = "Conquest0",
            ["MP_WE_Fortress_Devastation"] = "Breakthrough0",
            ["MP_WE_Fortress_Halfaya"] = "Breakthrough0",
        };

        foreach (var map in maps)
        {
            var expected = included[map.InternalId].Split(' ');
            Check(expected.All(BattlefieldModeCatalog.IsSelectableMode), $"missing mode for {map.InternalId}");
            foreach (var mode in modes)
            {
                var supported = expected.Contains(mode.ModeId);
                var line = $"{map.LevelPath};{mode.ModeId};1";
                var accepted = RotationText.TryNormalize(line, out var queue, out _);
                Check(BattlefieldModeCatalog.IsCompatible(map.LevelPath, mode.ModeId) == supported &&
                      BattlefieldModeCatalog.MapsForMode(mode.ModeId).Contains(map) == supported &&
                      accepted == supported,
                    $"incorrect level inclusion for {map.InternalId} and {mode.ModeId}");
                if (!supported)
                    continue;

                var host = RconCommands.Server(new HostSettings
                {
                    ServerName = "Test", Level = map.LevelPath, Mode = mode.ModeId
                });
                Check((string?)host["m_Level"] == map.LevelPath && (string?)host["m_Mode"] == mode.ModeId &&
                      (string?)RconCommands.MapRotation(queue)["m_Value"] == line + "\n",
                    $"host or rotation changed the selected pair for {map.InternalId} and {mode.ModeId}");
            }
        }

        Check(BattlefieldModeCatalog.ResolveMap("DakarSolo0", "MP_Arras") == "Dakar/Levels/DK_Norway/DK_Norway" &&
              BattlefieldModeCatalog.ResolveMap("Rush0", "MP_Narvik") == "Levels/MP/MP_ArcticFjord/MP_ArcticFjord" &&
              BattlefieldModeCatalog.ResolveMap("RushLarge0", "MP_Arras")?.EndsWith("/MP_GOps_Chapter2_Arras") == true &&
              BattlefieldModeCatalog.ResolveMap("Conquest0", "MP_WE_Grind_Rotterdam")?.EndsWith("/MP_WE_Grind_Rotterdam") == true &&
              BattlefieldModeCatalog.ResolveMap("Breakthrough0", "MP_WE_Fortress_Halfaya")?.EndsWith("/MP_WE_Fortress_Halfaya") == true &&
              BattlefieldModeCatalog.ResolveMap("GrandOperations0", "MP_Arras") is null &&
              !BattlefieldModeCatalog.IsCompatible("custom/MP_Arras", "Conquest0"),
            "mode-first fallback, alias migration or rejection of unsupported paths failed");
        return Task.CompletedTask;
    }

    private static Task RotationTextParsing()
    {
        Check(RotationText.TryNormalize(
                  "Levels/MP/MP_Arras/MP_Arras;Conquest0;3\r\n\r\nLevels/MP/MP_Rotterdam/MP_Rotterdam;Breakthrough0; 2 ",
                  out var normalized,
                  out var error) &&
              error is null &&
              normalized == "Levels/MP/MP_Arras/MP_Arras;Conquest0;3\n" +
                           "Levels/MP/MP_Rotterdam/MP_Rotterdam;Breakthrough0;2\n",
            "valid map rotation text was not normalized");

        Check(!RotationText.TryNormalize("Levels/MP/MP_Arras/MP_Arras;Conquest0;1\nbad", out _, out var invalid) &&
              invalid is { Kind: RotationTextErrorKind.InvalidLine, LineNumber: 2 },
            "invalid map rotation line was not reported with its line number");
        Check(!RotationText.TryNormalize(
                  "Levels/MP/MP_Arras/MP_Arras;Conquest0;1\n\nDakar/Levels/DK_Norway/DK_Norway;Rush0;1",
                  out var rejected, out var mismatch) && rejected.Length == 0 &&
              mismatch is { Kind: RotationTextErrorKind.IncompatiblePair, LineNumber: 3 },
            "an incompatible rotation must be rejected in full with the original line number");
        Check(!RotationText.TryNormalize(" \r\n ", out _, out var empty) &&
              empty is { Kind: RotationTextErrorKind.Empty },
            "empty map rotation text was not rejected");
        Check(!RotationText.TryNormalize("Levels/MP/MP_Arras/MP_Arras;Conquest0;0", out _, out _),
            "non-positive round count was accepted");
        Check(!RotationText.TryNormalize("Levels/MP/MP_Arras/MP_Arras;Conquest0", out _, out _),
            "two-part map rotation line was accepted");
        return Task.CompletedTask;
    }

    private static Task MapRotationStateTests()
    {
        Check(HostSettings.DefaultMaxPlayersForMode("Conquest0") == 64 &&
              HostSettings.DefaultMaxPlayersForMode("DakarSquad0") == 60,
            "room max-player defaults must be 64 except for Firestorm");

        const string arras = "Levels/MP/MP_Arras/MP_Arras";
        const string rotterdam = "Levels/MP/MP_Rotterdam/MP_Rotterdam";
        const string hamada = "Levels/MP/MP_Halfaya/MP_Halfaya";
        var host = new HostSettings
        {
            ServerName = "Queue Test",
            Level = arras,
            Mode = "Conquest0"
        };
        var state = new MapRotationState(new MapRotationEntry(arras, "Conquest0", 2));
        var opening = state.Snapshot;
        Check(opening.Current.Level == arras && opening.Current.NormalizedRounds == 2 &&
              opening.CurrentRound == 1 && opening.Queue.Count == 0,
            "a new rotation state must start with a non-empty primary map and an empty queue");
        state.Enqueue(new MapRotationEntry(rotterdam, "Conquest0", 2));
        Check(state.Queue.Count == 1 && state.Snapshot.Current.Level == arras,
            "queueing a follow-up map must not replace the primary map");
        var initialHost = state.BuildInitialHost(host);
        Check(initialHost.Level == arras && initialHost.Mode == "Conquest0" &&
              state.Queue.Count == 1 && state.Snapshot.Current.Level == arras,
            "building the opening host must use the primary map without popping the queue");

        var rejected = false;
        try { state.Enqueue(new MapRotationEntry(arras, "DakarSquad0", 1)); }
        catch (ArgumentException) { rejected = true; }
        Check(rejected && state.Queue.Count == 1,
            "an incompatible follow-up map must be rejected without changing the queue");
        rejected = false;
        try { state.UpdateCurrent(new MapRotationEntry(string.Empty, "Conquest0", 1)); }
        catch (ArgumentException) { rejected = true; }
        Check(rejected, "an empty primary map edit must be rejected");

        var secondRoundPlan = state.PrepareNextHost(initialHost);
        Check(secondRoundPlan.Host.Level == arras && secondRoundPlan.Next.CurrentRound == 2 &&
              secondRoundPlan.Next.Queue.Count == 1 && state.Snapshot.CurrentRound == 1 &&
              state.Queue.Count == 1,
            "preparing the next host must advance one round without mutating state or popping the queue");
        Check(state.CommitNextHost(secondRoundPlan) && state.Snapshot.CurrentRound == 2,
            "committing the plan must advance the primary round");

        var promotedPlan = state.PrepareNextHost(secondRoundPlan.Host);
        Check(promotedPlan.Host.Level == rotterdam && promotedPlan.Next.Current.Level == rotterdam &&
              promotedPlan.Next.CurrentRound == 1 && promotedPlan.Next.Queue.Count == 1 &&
              promotedPlan.Next.Queue[0].Level == arras &&
              promotedPlan.Next.Queue[0].NormalizedRounds == 2,
            "completing the configured rounds must rotate the finished map to the queue tail and promote the queue head with round 1");
        Check(state.CommitNextHost(promotedPlan), "the promoted map plan was not committed");
        Check(state.Snapshot.Current.Level == rotterdam && state.Snapshot.Queue.Count == 1 &&
              state.Snapshot.Queue[0].Level == arras,
            "the promoted map must become current and retain the finished map in the queue");

        var promotedSecondRound = state.PrepareNextHost(promotedPlan.Host);
        Check(promotedSecondRound.Host.Level == rotterdam && promotedSecondRound.Next.CurrentRound == 2 &&
              promotedSecondRound.Next.Queue.Count == 1 &&
              promotedSecondRound.Next.Queue[0].Level == arras &&
              promotedSecondRound.Next.Queue[0].NormalizedRounds == 2,
            "the promoted map must keep its own configured round count");
        Check(state.CommitNextHost(promotedSecondRound),
            "the promoted map second-round plan was not committed");

        var loopedPlan = state.PrepareNextHost(promotedSecondRound.Host);
        Check(loopedPlan.Host.Level == arras && loopedPlan.Next.Current.Level == arras &&
              loopedPlan.Next.CurrentRound == 1 && loopedPlan.Next.Queue.Count == 1 &&
              loopedPlan.Next.Queue[0].Level == rotterdam &&
              loopedPlan.Next.Queue[0].NormalizedRounds == 2,
            "finishing the follow-up map must wrap to the original map and keep every round count");
        Check(state.CommitNextHost(loopedPlan), "the wrapped map plan was not committed");

        state.Reset(new MapRotationEntry(arras, "Conquest0", 1));
        state.Enqueue(new MapRotationEntry(rotterdam, "Conquest0", 1));
        state.Enqueue(new MapRotationEntry(hamada, "Conquest0", 1));
        var circularHost = state.BuildInitialHost(host);
        var expected = new[] { rotterdam, hamada, arras, rotterdam, hamada };
        foreach (var level in expected)
        {
            var plan = state.PrepareNextHost(circularHost);
            Check(plan.Host.Level == level && plan.Next.Current.Level == level &&
                  plan.Next.CurrentRound == 1,
                "a multi-map rotation must advance through every entry in cyclic order");
            Check(state.CommitNextHost(plan), "the circular rotation plan was not committed");
            circularHost = plan.Host;
        }
        Check(state.Snapshot.Current.Level == hamada &&
              state.Snapshot.Queue.Select(entry => entry.Level).SequenceEqual(new[] { arras, rotterdam }),
            "the circular queue must keep the remaining order after multiple wraps");

        state.Reset(new MapRotationEntry(arras, "Conquest0", 2));
        state.Enqueue(new MapRotationEntry(rotterdam, "Conquest0", 2));
        var actualHost = state.BuildInitialHost(host);
        var actualSecondRound = state.PrepareNextHost(actualHost);
        Check(state.CommitNextHost(actualSecondRound), "the pre-edit second-round plan was not committed");
        Check(state.UpdateCurrent(new MapRotationEntry(hamada, "Conquest0", 2)) &&
              state.Snapshot.Current.Level == hamada &&
              state.Snapshot.CurrentRound == 1 &&
              state.Snapshot.Queue.Count == 1 && state.Snapshot.Queue[0].Level == rotterdam,
            "editing the primary map must start its cycle at round 1 without touching the queue");
        var pendingEditPlan = state.PrepareNextHost(actualSecondRound.Host);
        Check(pendingEditPlan.Host.Level == hamada &&
              pendingEditPlan.Next.Current.Level == hamada &&
              pendingEditPlan.Next.CurrentRound == 1 &&
              pendingEditPlan.Next.Queue.Count == 1 &&
              pendingEditPlan.Next.Queue[0].Level == rotterdam &&
              state.Snapshot.CurrentRound == 1,
            "a pending primary edit must be sent before the cycle advances again");
        Check(state.CommitNextHost(pendingEditPlan), "the pending primary edit plan was not committed");
        var stalePlan = state.PrepareNextHost(pendingEditPlan.Host);
        Check(state.UpdateCurrent(new MapRotationEntry(hamada, "Conquest0", 3)),
            "a round-only primary edit should update the working state");
        Check(!state.CommitNextHost(stalePlan) &&
              state.Snapshot.Current.NormalizedRounds == 3 && state.Snapshot.CurrentRound == 1,
            "a stale plan must not overwrite a later primary edit");

        state.Reset(new MapRotationEntry(arras, "Conquest0", 3));
        var roundsHost = state.BuildInitialHost(host);
        for (var i = 0; i < 2; i++)
        {
            var plan = state.PrepareNextHost(roundsHost);
            Check(state.CommitNextHost(plan), "the round-progress plan was not committed");
            roundsHost = plan.Host;
        }
        Check(state.Snapshot.CurrentRound == 3,
            "the fixture must reach round 3 before testing round-count edits");
        Check(state.UpdateCurrent(new MapRotationEntry(arras, "Conquest0", 2)) &&
              state.Snapshot.CurrentRound == 2,
            "changing only rounds must preserve progress and clamp it to the new total");
        Check(state.UpdateCurrent(new MapRotationEntry(arras, "Conquest0", 1)) &&
              state.Snapshot.CurrentRound == 1,
            "a lower round total must clamp the current round");
        state.Enqueue(new MapRotationEntry(rotterdam, "Conquest0", 1));
        state.ClearQueue();
        Check(state.Queue.Count == 0 && state.Snapshot.Current.Level == arras &&
              state.Snapshot.Current.Mode == "Conquest0",
            "clearing the follow-up queue must keep the primary map");
        state.Reset(new MapRotationEntry(hamada, "Conquest0", 1));
        Check(state.Snapshot.Current.Level == hamada && state.Snapshot.Queue.Count == 0 &&
               state.Snapshot.CurrentRound == 1,
            "resetting to a saved primary must clear the queue and progress");
        return Task.CompletedTask;
    }

    private static Task ObservableCollectionReconcilerTests()
    {
        var a = new object();
        var b = new object();
        var c = new object();
        var d = new object();
        var target = new ObservableCollection<object> { a, b, c };
        var actions = new List<NotifyCollectionChangedAction>();
        target.CollectionChanged += (_, args) => actions.Add(args.Action);

        ObservableCollectionReconciler.Reconcile(target, new[] { a, d, c });
        Check(target.SequenceEqual(new[] { a, d, c }), "insert/remove reconciliation order is wrong");
        Check(!actions.Contains(NotifyCollectionChangedAction.Reset),
            "incremental reconciliation must not reset the collection");
        Check(actions.Contains(NotifyCollectionChangedAction.Remove) &&
              actions.Contains(NotifyCollectionChangedAction.Add),
            "incremental reconciliation must use remove/add notifications");
        Check(ReferenceEquals(target[0], a) && ReferenceEquals(target[2], c),
            "existing bound rows must be reused during reconciliation");

        actions.Clear();
        ObservableCollectionReconciler.Reconcile(target, new[] { c, a, d });
        Check(target.SequenceEqual(new[] { c, a, d }),
            "move reconciliation order is wrong");
        Check(!actions.Contains(NotifyCollectionChangedAction.Reset) &&
              actions.Contains(NotifyCollectionChangedAction.Move),
            "moving rows must use Move instead of resetting the collection");

        actions.Clear();
        ObservableCollectionReconciler.Reconcile(target, new[] { c, a, d });
        Check(actions.Count == 0, "an unchanged roster must not notify collection changes");
        actions.Clear();
        var adjacentTarget = new ObservableCollection<object> { a, b, c, d };
        var adjacentActions = new List<NotifyCollectionChangedAction>();
        adjacentTarget.CollectionChanged += (_, args) => adjacentActions.Add(args.Action);
        ObservableCollectionReconciler.Reconcile(adjacentTarget, new[] { a, c, b, d });
        Check(adjacentActions.Count == 1 && adjacentActions[0] == NotifyCollectionChangedAction.Move,
            "an adjacent reorder must emit exactly one Move notification");
        Check(ReferenceEquals(adjacentTarget[0], a) && ReferenceEquals(adjacentTarget[1], c) &&
              ReferenceEquals(adjacentTarget[2], b) && ReferenceEquals(adjacentTarget[3], d),
            "an adjacent reorder must keep every existing list item object");
        return Task.CompletedTask;
    }

    private static Task LauncherRoomProfileIsolation()
    {
        var defaults = LauncherRoomProfile.CreateDefault();
        Check(defaults.ServerName.Length == 14 &&
              defaults.ServerName.StartsWith("TongaPilot", StringComparison.Ordinal) &&
              defaults.ServerName[10..].All(char.IsAsciiDigit),
            "the default room name must be TongaPilot plus four digits");
        var defaultRotation = defaults.ResolveDefaultRotation();
        Check(defaults.Level.Length > 0 && defaults.Mode == "Conquest0" &&
              BattlefieldModeCatalog.IsCompatible(defaults.Level, defaults.Mode) &&
              defaultRotation.Level == defaults.Level && defaultRotation.Mode == defaults.Mode &&
              defaultRotation.NormalizedRounds == 1,
            "a new room default must carry a compatible primary map, not an empty level");
        var blankPrimary = new LauncherRoomProfile { Level = string.Empty, Mode = "Conquest0" };
        blankPrimary.Normalize();
        var conquestFallback = BattlefieldModeCatalog.ResolveMap("Conquest0", null);
        Check(conquestFallback is not null && blankPrimary.Level == conquestFallback &&
              BattlefieldModeCatalog.IsCompatible(blankPrimary.Level, blankPrimary.Mode),
            "a legacy room default with an empty level must resolve to a compatible fallback map");
        var invalidPrimary = new LauncherRoomProfile
        {
            Level = "Levels/MP/MP_Arras/MP_Arras",
            Mode = "RemovedMode"
        };
        invalidPrimary.Normalize();
        Check(invalidPrimary.Mode == "Conquest0" &&
              BattlefieldModeCatalog.IsCompatible(invalidPrimary.Level, invalidPrimary.Mode),
            "a removed mode in a room default must resolve to a compatible primary map");
        Check(new HostSettings().DisablePreRound,
            "the default host settings must enable DisablePreRound");
        Check(defaults.TickRate == 60 && new HostSettings().TickRate == 60,
            "the default room refresh rate must be 60");

        var rules = ServerSettingsProfile.CreateDefault();
        var ticket = ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey];
        var round = ServerSettingsCatalog.ByKey[ServerSettingsCatalog.RoundTimeLimitKey];
        rules.SetPercent(ticket, 211);
        rules.SetPercent(round, 101);

        var room = new LauncherRoomProfile
        {
            ServerName = "Unit Test Room",
            Level = "Levels/MP/MP_Rotterdam/MP_Rotterdam",
            Mode = "Conquest0",
            MaxPlayers = 48,
            TickRate = 144,
            IsSpectator = true,
            UseProxy = true
        };
        var host = room.ToHostSettings(rules, "join-secret");
        Check(host.TicketCountScale == 211 && host.RoundTimeLimit == 101 && host.DisablePreRound &&
              host.ServerPassword == "join-secret",
            "room/rules composition did not use the shared rule values");

        host.TicketCountScale = 150;
        host.RoundTimeLimit = 80;
        host.DisablePreRound = false;
        HostSettingsRuleSync.ApplyHostToRules(host, rules);
        Check(rules.GetPercent(ticket) == 150 && rules.GetPercent(round) == 80 && rules.Values.Count == 49,
            "host quick fields did not update the canonical rules profile");
        var preparedForHost = HostSettingsRuleSync.PrepareForHost(host, rules);
        var preparedForHostText = preparedForHost.FormatRuntimeText();
        Check(preparedForHost.GetPercent(ticket) == 150 && preparedForHost.GetPercent(round) == 80 &&
              preparedForHostText.Contains("GameSettings.Generic_TicketCountScale 1.500000\n", StringComparison.Ordinal) &&
              preparedForHostText.Contains("GameSettings.Generic_RoundTimeLimit 80\n", StringComparison.Ordinal) &&
              !preparedForHostText.Contains("Game.DisablePreRound", StringComparison.Ordinal),
            "host-prepared rules must contain only native fields");

        var roundTrip = LauncherRoomProfile.FromHostSettings(host);
        Check(roundTrip.ServerName == room.ServerName && roundTrip.Level == room.Level &&
              roundTrip.MaxPlayers == 64 && roundTrip.TickRate == 144 && roundTrip.IsSpectator &&
              roundTrip.UseProxy && !roundTrip.DisablePreRound,
            "room profile did not capture non-secret host fields");

        var root = Path.Combine(Path.GetTempPath(), "TongaPilotRoomTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "profiles", "room.json");
            LauncherRoomProfileStore.Save(path, roundTrip);
            var json = File.ReadAllText(path, Encoding.UTF8);
            Check(!json.Contains("join-secret", StringComparison.Ordinal),
                "room defaults must never persist the join password");
            var reloaded = LauncherRoomProfileStore.Load(path);
            Check(reloaded is not null && reloaded.ServerName == "Unit Test Room" &&
                   reloaded.Level == room.Level && reloaded.MaxPlayers == 64 &&
                  reloaded.TickRate == 144,
                "room profile did not round-trip");

            var legacyProfilePath = Path.Combine(root, "profiles", "legacy-room.json");
            File.WriteAllText(legacyProfilePath,
                "{\"schemaVersion\":1,\"serverName\":\"Legacy\",\"level\":\"\",\"mode\":\"Conquest0\"," +
                "\"maxPlayers\":64,\"tickRate\":1,\"isSpectator\":false,\"useProxy\":false}",
                new UTF8Encoding(false));
            var migrated = LauncherRoomProfileStore.Load(legacyProfilePath);
            Check(migrated is not null && migrated.TickRate == 60 &&
                  migrated.SchemaVersion == LauncherRoomProfile.CurrentSchemaVersion,
                "legacy schema 1 refresh rate default must migrate to 60");

            File.WriteAllText(legacyProfilePath,
                "{\"schemaVersion\":2,\"serverName\":\"Legacy\",\"level\":\"\",\"mode\":\"Conquest0\"," +
                "\"maxPlayers\":64,\"tickRate\":1,\"isSpectator\":false,\"useProxy\":false}",
                new UTF8Encoding(false));
            var preservedTickRate = LauncherRoomProfileStore.Load(legacyProfilePath);
            Check(preservedTickRate is not null && preservedTickRate.TickRate == 1,
                "schema 2 room profile must preserve an explicit refresh rate of 1");

            var configPaths = new AppPaths(Path.Combine(root, "roaming"), Path.Combine(root, "local"), root);
            Directory.CreateDirectory(configPaths.RoamingDirectory);
            File.WriteAllText(configPaths.ConfigPath,
                "{\"server_name\":\"keep\",\"server_password\":\"old\",\"unknown\":{\"keep\":true}}",
                new UTF8Encoding(false));
            var config = TongaConfig.Load(configPaths);
            config.RconPassword = "rcon-only";
            TongaConfigStore.Save(config, configPaths);
            var savedConfig = File.ReadAllText(configPaths.ConfigPath, Encoding.UTF8);
            Check(savedConfig.Contains("\"server_name\": \"keep\"", StringComparison.Ordinal) &&
                  savedConfig.Contains("\"unknown\"", StringComparison.Ordinal),
                "the narrow RCON credential write changed unrelated Tonga.cfg fields");
            var importedHost = LegacyTongaHostImport.ReadNonSecretHostDefaults(TongaConfig.Load(configPaths));
            Check(importedHost.ServerName == "keep" && importedHost.ServerPassword.Length == 0,
                "explicit legacy host import must not copy a join password");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static async Task<JsonObject?> ReadFrameAsync(NetworkStream stream)
    {
        var header = new byte[4];
        var offset = 0;
        while (offset < 4)
        {
            var read = await stream.ReadAsync(header.AsMemory(offset));
            if (read == 0)
                return null;
            offset += read;
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        var payload = new byte[length];
        offset = 0;
        while (offset < length)
        {
            var read = await stream.ReadAsync(payload.AsMemory(offset));
            if (read == 0)
                return null;
            offset += read;
        }

        return RconFraming.TryParse(payload) as JsonObject;
    }

    private static async Task WriteFrameAsync(NetworkStream stream, JsonNode node)
    {
        await stream.WriteAsync(RconFraming.Encode(node));
        await stream.FlushAsync();
    }

    private static HttpResponseMessage JsonResponse(string json)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_handler(request));
        }
    }

    private sealed class AsyncStubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public AsyncStubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            _handler(request, cancellationToken);
    }

    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class DelayedChunkStream : Stream
    {
        private readonly byte[] _data;
        private readonly int _chunkSize;
        private readonly int _delayMs;
        private int _position;
        private bool _delayed;

        public DelayedChunkStream(byte[] data, int chunkSize, int delayMs)
        {
            _data = data;
            _chunkSize = chunkSize;
            _delayMs = delayMs;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _data.Length;
        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            DelayOnce();
            var remaining = _data.Length - _position;
            var read = Math.Min(Math.Min(_chunkSize, count), remaining);
            if (read <= 0)
                return 0;
            Buffer.BlockCopy(_data, _position, buffer, offset, read);
            _position += read;
            return read;
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            if (!_delayed && _position > 0 && _delayMs > 0)
            {
                _delayed = true;
                await Task.Delay(_delayMs, cancellationToken).ConfigureAwait(false);
            }

            var remaining = _data.Length - _position;
            var read = Math.Min(Math.Min(_chunkSize, buffer.Length), remaining);
            if (read <= 0)
                return 0;
            _data.AsSpan(_position, read).CopyTo(buffer.Span);
            _position += read;
            return read;
        }

        public override Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        private void DelayOnce()
        {
            if (!_delayed && _position > 0 && _delayMs > 0)
            {
                _delayed = true;
                Thread.Sleep(_delayMs);
            }
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class QueuedUiDispatcher : IUiDispatcher
    {
        public bool HasThreadAccess => true;
        public Queue<Action> Pending { get; } = new();

        public void Post(Action action) => Pending.Enqueue(action);

        public Task InvokeAsync(Action action)
        {
            action();
            return Task.CompletedTask;
        }

        public void Drain()
        {
            while (Pending.Count > 0)
                Pending.Dequeue()();
        }
    }

    private sealed class ImmediateProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
