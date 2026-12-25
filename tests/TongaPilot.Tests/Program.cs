using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static int _passed;
    private static readonly List<string> Failures = new();

    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--generate-bot-bundle")
        {
            var result = await new BotPluginUpdater().PrepareBundledAsync(args[1]);
            Console.WriteLine($"Generated {result.UpdatedFiles} files from {result.Commit} ({result.Snapshot}).");
            return 0;
        }
        if (args.Length > 0 && string.Equals(args[0], "--live-env", StringComparison.OrdinalIgnoreCase))
            return PrintLiveEnvironment();
        if (args.Length > 0 && string.Equals(args[0], "--rcon-probe", StringComparison.OrdinalIgnoreCase))
            return await ProbeRconAsync();
        if (args.Length > 0 && string.Equals(args[0], "--inject-selftest", StringComparison.OrdinalIgnoreCase))
            return await InjectSelfTestAsync(args.Length > 1 ? args[1] : null);

        await RunAsync("URI form", UriForm);
        await RunAsync("password hash test vector", PasswordHashVector);
        await RunAsync("command payload shapes", CommandPayloads);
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
        await RunAsync("RCON room roster push parsing", RconRoomRosterParsing);
        await RunAsync("log remote-control port", LogRemoteControlPort);
        await RunAsync("Steam metadata parsing", SteamMetadata);
        await RunAsync("API paging and de-duplication", ApiPaging);
        await RunAsync("API second-page partial result", ApiPartial);
        await RunAsync("API detail endpoint", ApiDetail);
        await RunAsync("public room detail projection", PublicRoomDetailProjection);
        await RunAsync("public room detail identity and shape", ApiDetailIdentity);
        await RunAsync("API first-page failure", ApiFailure);
        await RunAsync("TCP listener lookup", TcpListenerLookup);
        await RunAsync("RCON auth, greeting, console and keepalive", RconHappyPath);
        await RunAsync("RCON auth-phase greeting handler", RconAuthMessageHandler);
        await RunAsync("host start saves before server and then confirms rules", HostStartOrdering);
        await RunAsync("host start preserves preparation and post-send failure phases", HostStartFailures);
        await RunAsync("Host native rule snapshot", HostNativeRuleSnapshot);
        await RunAsync("RCON complete server rules readback confirmation", ServerRulesReadbackConfirmation);
        await RunAsync("RCON rejected password", RconAuthFailure);
        await RunAsync("Injection argument validation", InjectionValidation);
        await RunAsync("module state of current process", CurrentProcessModuleState);
        await RunAsync("BFV launch method options", LaunchMethodOptions);
        await RunAsync("custom BFV launch method options", CustomLaunchMethodOptions);
        await RunAsync("BFV installation kind classification", BfvInstallKindClassification);
        await RunAsync("pending launch request reuse window", PendingLaunchReuse);
        await RunAsync("EAAC temporary rename and restore", EaacRenameFlow);
        await RunAsync("background process cleanup allowlist", BackgroundProcessCleanupTests);
        await RunAsync("server settings file store", ServerSettingsStoreRoundTrip);
        await RunAsync("server settings catalog, units and profile", ServerSettingsCatalogAndProfile);
        await RunAsync("BFV kit mapping and existing profile compatibility", ServerSettingsKitMapping);
        await RunAsync("server rules editor has one control per value", ServerRulesEditorSurfaces);
        await RunAsync("runtime structured settings snapshot", RuntimeSettingsSnapshotParsing);
        await RunAsync("launcher room profile isolation", LauncherRoomProfileIsolation);
        await RunAsync("Battlefield V map catalog and backend paths", BattlefieldMapCatalogTests);
        await RunAsync("map rotation text normalization", RotationTextParsing);
        await RunAsync("bot behavior catalog and midpoint mappings", BotBehaviorCatalogTests);
        await RunAsync("Bot behavior launcher restart marker", BotBehaviorLaunchSessionTests);
        await RunAsync("bot behavior confirmed values and team drafts", BotBehaviorEditorTests);
        await RunAsync("bot behavior file bridge acknowledgements", BotBehaviorBridgeTests);
        await RunAsync("Bot room control bridge", BotControlBridgeTests);
        await RunAsync("Legacy bot count removal detection and upgrade", LegacyBotUpgradeTests);
        await RunAsync("Bot explicit integration definition", BotPluginAdapterTests);
        await RunAsync("Bot local baseline status", BotPluginBaselineTests);
        await RunAsync("Bot session check reuse", BotPluginSessionCheckReuseTests);
        foreach (var scenario in new[] { "online", "mirror", "latest", "legacy", "dirty", "missing", "conflict", "conflict-valid", "traversal", "refs", "cancel", "different-repository" })
            await RunAsync("Bot update " + scenario, () => RunBotPluginUpdateScenario(scenario));
        await RunAsync("Bot repository selection", BotPluginRepositoryTests);
        await RunAsync("bot plugin installation preserves user files", BotPluginInstallerTests);
        await RunAsync("bot plugin uninstall backs up and unregisters", BotPluginUninstallTests);
        await RunAsync("launcher semantic version and update repository", LauncherSemanticVersionAndRepository);
        await RunAsync("launcher update manifest validation", LauncherUpdateManifestValidation);
        await RunAsync("launcher release notes localization", LauncherUpdateNotesLocalization);
        await RunAsync("launcher update client download", LauncherUpdateClientDownload);
        await RunAsync("launcher update package extraction", LauncherUpdatePackageExtraction);
        await RunAsync("launcher update applier apply and rollback", LauncherUpdateApplierApplyAndRollback);
        await RunAsync("launcher update settings fields", LauncherUpdateSettingsFields);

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
        Check((string?)update["m_MaxClientCount"] == "32", "update player count is wrong");
        Check((string?)update["m_TicketCountScale"] == "150", "update ticket count is wrong");
        Check((string?)update["m_RoundTimeLimit"] == "80", "update round time is wrong");
        Check((string?)update["m_DisablePreRound"] == "0", "update pre-round flag is wrong");
        Check((string?)update["m_Password"] == "join-secret", "update password is wrong");
        Check((string?)RconCommands.RestartRound()["command"] == "restartround", "restartround command is wrong");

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
            var preRound = ServerSettingsCatalog.ByKey[ServerSettingsCatalog.DisablePreRoundKey];
            rules.SetBoolean(preRound, true);
            var host = LauncherRoomProfile.CreateDefault().ToHostSettings(rules);
            Check(host.DisablePreRound, "the rules profile lost the preround flag");
            host.ServerName = "test";
            host.Level = "Levels/MP/MP_Rotterdam/MP_Rotterdam";
            host.Mode = "Conquest0";
            Check(RconCommands.Server(host)["m_DisablePreRound"]?.GetValue<string>() == "1",
                "server command must forward the preround flag as the string 1");

            rules.SetBoolean(preRound, false);
            host = LauncherRoomProfile.CreateDefault().ToHostSettings(rules);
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
                LaunchMethod = "ea",
                CustomLaunchUri = "steam://run/1238810",
                Language = LauncherLocalization.English
            };
            settings.Save(path);
            var loaded = LauncherSettings.Load(path);
            Check(loaded.BfvPath == settings.BfvPath && loaded.ControlPort == 11790 &&
                  loaded.RconAuthTimeoutSeconds == 25 &&
                  loaded.AutoRefresh &&
                  loaded.RoomListPageSize == 50 &&
                  loaded.LaunchMethod == "ea" &&
                  loaded.CustomLaunchUri == "steam://run/1238810" &&
                  loaded.Language == LauncherLocalization.English &&
                  loaded.TongaDllPath == settings.TongaDllPath && loaded.TongaDllPathExplicit,
                "launcher settings did not round-trip");
            var missing = LauncherSettings.Load(Path.Combine(root, "missing-settings.json"));
            Check(missing.Language == LauncherLocalization.SimplifiedChinese &&
                  missing.RconAuthTimeoutSeconds == RconClient.DefaultAuthenticationTimeoutSeconds &&
                  missing.RoomListPageSize == LauncherSettings.DefaultRoomListPageSize &&
                  missing.LaunchMethod == BfvLaunchOptions.DefaultSettingValue,
                "a missing settings file must default to Simplified Chinese, a 10 second RCON timeout, 20 rooms per page and Steam launch");
            File.WriteAllText(path, "{\"roomListPageSize\":30}");
            Check(LauncherSettings.Load(path).RoomListPageSize == LauncherSettings.DefaultRoomListPageSize,
                "an unsupported room-list page size must fall back to 20");
            File.WriteAllText(path, "{\"roomListPageSize\":10}");
            Check(LauncherSettings.Load(path).RoomListPageSize == 10,
                "a supported room-list page size must be preserved");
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
                  LauncherLocalization.T("更新完成") == "Updated" &&
                  LauncherLocalization.T("安装完成") == "Installed" &&
                  LauncherLocalization.T("本地") == "Local" &&
                  LauncherLocalization.T("正在检测插件…") == "Inspecting plugin…" &&
                  LauncherLocalization.T("正在确认更新…") == "Confirming update…" &&
                  LauncherLocalization.T("插件需要修复") == "Plugin needs repair",
                "one-click Bot update text was not translated");
            Check(LauncherLocalization.T("清理后台进程") == "Clean Up Background Processes" &&
                  LauncherLocalization.T("清理后台进程？") == "Clean Up Background Processes?" &&
                  LauncherLocalization.T("不会结束 Steam，也不会结束 EAAC 服务。") ==
                  "Steam and the EAAC service will not be ended.",
                "background process cleanup text was not translated");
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
            Check(LauncherLocalization.T("征服（大型）") == "Conquest (Large)", "mode variant name was not translated");
            Check(LauncherLocalization.T("最后一战") == "Final Stand", "Final Stand mode name was not translated");
            Check(LauncherLocalization.T("游戏模式示例：Conquest0") == "Game mode example: Conquest0",
                "mode example hint was not translated");
            Check(LauncherLocalization.T("服务器设置页仅房主可以进入；请先创建并主持在线或局域网房间。") ==
                  "The Server Settings page is only available to the room host. Create and host an online or LAN room first.",
                "server settings page host-only text was not translated");
            Check(LauncherLocalization.T("局域网房间设置") == "LAN Match Setup",
                "LAN English overlay was not loaded");
            Check(LauncherLocalization.T("局域网房间控制") == "LAN Room Control",
                "LAN room control English text was not loaded");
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
        var presence = new LanRoomPresence(
            "Levels/MP/MP_Rotterdam/MP_Rotterdam",
            "Conquest0",
            7,
            64,
            144,
            PasswordRequired: true,
            PlayersKnown: true,
            SpectatorAllowed: false);
        var room = new LanRoom(host, LanWire.NewRoomId(), "中文房间", LanWire.GamePort, presence);
        var query = LanWire.NewNonce();
        var challenge = LanWire.NewNonce();
        var offer = LanWire.Offer(query, challenge, room);
        var bytes = Encoding.ASCII.GetBytes(offer);
        Check(LanWire.TryParse(bytes, bytes.Length, out var packet) && packet is not null,
            "a valid LL1 offer was rejected");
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
        Check(!LanWire.TryParseLookup(adapter, "192.168.11.20", out _), "an off-subnet lookup was accepted");
        Check(!LanWire.TryParseLookup(adapter, "LL1/192.168.10.20/not-an-id", out _),
            "a malformed share code was accepted");
        Check(!LanWire.TryParseLookup(adapter, "192.168.10.20:25200", out _),
            "an endpoint with a port was accepted as a lookup");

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

        int port;
        using (var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
        {
            probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            port = ((IPEndPoint)probe.LocalEndPoint!).Port;
        }

        var presence = new LanRoomPresence(
            "Levels/MP/MP_Rotterdam/MP_Rotterdam",
            "Conquest0",
            5,
            64,
            60,
            PasswordRequired: false,
            PlayersKnown: true,
            SpectatorAllowed: true);
        using var host = new LanDirectoryHost(
            hostAdapter,
            "Tonga-Pilot loopback room",
            LanWire.GamePort,
            port,
            () => presence);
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
                Check(found.Room.IsDirectJoinable, "the discovered room is not marked directly joinable");
                Check(found.Room.Presence == presence,
                    "the discovered room did not carry the advertised map/mode/player metadata");
                Check(found.LatencyMs is >= 0,
                    "the discovered room did not carry the measured LL1 query/offer latency");
            }
        }
        finally
        {
            browser.Dispose();
            host.Dispose();
        }
    }

    private static Task RconRoomRosterParsing()
    {
        var roster = new RconRoomRoster();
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
            ["command"] = "clientstate",
            ["m_Level"] = "Levels/MP/MP_IwoJima/MP_IwoJima",
            ["m_LevelName"] = "Iwo Jima",
            ["m_Mode"] = "Breakthrough0"
        })), "clientstate must track the current level");
        Check(roster.CurrentLevel == "Levels/MP/MP_IwoJima/MP_IwoJima",
            "clientstate level was not retained");
        Check(roster.CurrentMode == "Breakthrough0",
            "clientstate mode was not retained");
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
              roster.CurrentLevel is null && roster.CurrentMode is null,
            "clearing the roster left state behind");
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
        var result = await api.GetServersAsync(maxPages: 5);
        Check(result.Servers.Count == 3, "duplicate id was not de-duplicated");
        Check(result.Servers.Select(s => s.Id).SequenceEqual(new[] { 1, 2, 3 }), "server order changed");
        Check(result.PagesLoaded == 2 && result.Total == 3 && !result.Partial, "pagination metadata is wrong");
        Check(requests.Count == 2 && requests[0].Contains("page=1&pageSize=100") && requests[1].Contains("page=2&pageSize=100"),
            "request query strings are wrong");
        Check(result.Servers[0].DisplayMap == "MP_A", "display map extraction failed");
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
        var result = await api.GetServersAsync(maxPages: 5);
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
                    "{\"data\":{\"id\":7,\"name\":\"Detail\",\"settings\":{" +
                    "\"misc\":{\"hud\":true,\"friendly fire\":false,\"disable pre-round\":true}," +
                    "\"scales\":{\"ticket count\":1,\"round time limit\":0,\"bullet damage\":1.5}," +
                    "\"weapons\":{\"class gadgets\":true,\"smg\":false}," +
                    "\"vehicles\":{\"land vehicles\":true}," +
                    "\"kits\":{\"assault\":true}}," +
                    "\"playerList\":[{\"name\":\"Alpha\",\"team\":1},{\"name\":\"Bravo\",\"team\":2}]}}");
            }

            if (request.RequestUri!.AbsolutePath.EndsWith("/9"))
            {
                return JsonResponse(
                    "{\"data\":{\"id\":9,\"name\":\"Nested\",\"details\":{" +
                    "\"settings\":{\"misc\":{\"hud\":true}}," +
                    "\"playerList\":[{\"name\":\"NestedPlayer\",\"team\":2}]}}}");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var api = new TongaApiClient(http, new Uri("https://api.test/"));
        var server = await api.GetServerAsync(7);
        Check(server is not null && server.EffectiveSettings is not null, "public detail settings were not parsed");
        Check(server!.EffectivePlayerList.Count == 2, "public player list was not parsed");
        Check(server.EffectivePlayerList[0].Name == "Alpha" && server.EffectivePlayerList[0].Team == 1,
            "player name/team was not retained");

        var settings = server.EffectiveSettings!;
        var hud = PublicRoomSettingsCatalog.All.Single(rule => rule.FieldKey == "hud");
        Check(PublicRoomSettingsCatalog.TryGetBoolean(settings, hud, out var hudEnabled) && hudEnabled,
            "public HUD boolean must be read without runtime inversion");
        var friendlyFire = PublicRoomSettingsCatalog.All.Single(rule => rule.FieldKey == "friendly fire");
        Check(PublicRoomSettingsCatalog.TryGetBoolean(settings, friendlyFire, out var friendlyEnabled) && !friendlyEnabled,
            "public boolean false value was lost");
        var tickets = PublicRoomSettingsCatalog.All.Single(rule => rule.FieldKey == "ticket count");
        Check(PublicRoomSettingsCatalog.TryGetPercent(settings, tickets, out var ticketPercent) && ticketPercent == 100,
            "public factor scale was not converted to percent");
        var damage = PublicRoomSettingsCatalog.All.Single(rule => rule.FieldKey == "bullet damage");
        Check(PublicRoomSettingsCatalog.TryGetPercent(settings, damage, out var damagePercent) && damagePercent == 150,
            "fractional public scale was not rounded to percent");
        Check(settings.TryGetBoolean("misc", "disable pre-round", out var preRound) && preRound,
            "public disable pre-round field was not read");
        Check(PublicRoomSettingsCatalog.All.Count == 31, "public room rule catalog count changed");
        var roundTime = PublicRoomSettingsCatalog.All.Single(rule => rule.FieldKey == "round time limit");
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
        var boltAction = PublicRoomSettingsCatalog.All.Single(rule => rule.FieldKey == "single-action rifles");
        Check(PublicRoomSettingsCatalog.TryGetBoolean(settings, boltAction, out var boltEnabled) && !boltEnabled,
            "published bolt-action rifle restrictions must be displayed");

        var nested = await api.GetServerAsync(9);
        Check(nested is not null && nested.EffectiveSettings is not null && nested.EffectivePlayerList.Count == 1,
            "nested details fallback was not parsed");
        Check(PublicRoomSettingsCatalog.TryGetBoolean(nested!.EffectiveSettings, hud, out var nestedHud) && nestedHud,
            "nested settings fallback value was wrong");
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
        Check(!BfvLaunchOptions.IsSelectable(BfvLaunchMethod.Steam, BfvInstallKind.Ea) &&
              BfvLaunchOptions.IsSelectable(BfvLaunchMethod.Ea, BfvInstallKind.Ea) &&
              BfvLaunchOptions.IsSelectable(BfvLaunchMethod.Steam, BfvInstallKind.Unknown),
            "Steam launch must be disabled only for a detected EA installation");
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
            var otherDirectory = Path.Combine(root, "Other", "Battlefield V");
            Directory.CreateDirectory(steamDirectory);
            Directory.CreateDirectory(eaDirectory);
            Directory.CreateDirectory(otherDirectory);
            var steamBfv = Path.Combine(steamDirectory, "bfv.exe");
            var eaBfv = Path.Combine(eaDirectory, "bfv.exe");
            var otherBfv = Path.Combine(otherDirectory, "bfv.exe");
            File.WriteAllText(steamBfv, "placeholder");
            File.WriteAllText(eaBfv, "placeholder");
            File.WriteAllText(otherBfv, "placeholder");

            Check(BfvLocator.ClassifyInstallKind(steamBfv, new[] { steamDirectory }, Array.Empty<string>()) == BfvInstallKind.Steam,
                "a Steam candidate directory must classify as a Steam installation");
            Check(BfvLocator.ClassifyInstallKind(eaBfv, new[] { steamDirectory }, new[] { eaDirectory }) == BfvInstallKind.Ea,
                "an EA candidate directory must classify as an EA installation");
            Check(BfvLocator.ClassifyInstallKind(steamBfv, new[] { steamDirectory }, new[] { eaDirectory }) == BfvInstallKind.Steam,
                "a Steam match must take precedence when both candidate lists contain the path");
            Check(BfvLocator.ClassifyInstallKind(otherBfv, new[] { steamDirectory }, new[] { eaDirectory }) == BfvInstallKind.Unknown,
                "an unmatched path must remain an unknown installation kind");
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
            "Live/SandAndSea/Levels/MP_SandAndSea/MP_SandAndSea"
        };

        Check(maps.Count == 22, "the selector should contain 20 BFV maps and two US faction-swap variants");
        Check(maps.Select(map => map.LevelPath).Order(StringComparer.OrdinalIgnoreCase)
                  .SequenceEqual(expectedPaths.Order(StringComparer.OrdinalIgnoreCase)),
            "selectable map paths do not match the reviewed BFV catalog");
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
        Check(!BattlefieldMapCatalog.IsSelectablePath("Levels/MP/MP_Amiens/MP_Amiens") &&
              !BattlefieldMapCatalog.IsSelectablePath(
                  "WeeklyExperiences/Levels/MP/MP_WE_Grind_Rotterdam/MP_WE_Grind_Rotterdam") &&
              !BattlefieldMapCatalog.IsSelectablePath("Dakar/Levels/DK_Norway/DK_Norway"),
            "a BF1, weekly-experience, or unverified directory level became selectable");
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
            ["MP_SandAndSea"] = ("艾尔舒丹", "Al Sundan")
        };
        foreach (var map in maps)
        {
            var host = RconCommands.Server(new HostSettings { ServerName = "Test", Level = map.LevelPath });
            var line = $"{map.LevelPath};Conquest0;1";
            Check((string?)host["m_Level"] == map.LevelPath &&
                  RotationText.TryNormalize(line, out var queue, out _) &&
                  (string?)RconCommands.MapRotation(queue)["m_Value"] == line + "\n",
                $"map path changed in a host or rotation command for {map.InternalId}");

            var title = titles[map.InternalId];
            Check(BattlefieldMapCatalog.TryGetChineseName(map.LevelPath, out var name) &&
                  name == title.Chinese && LauncherLocalization.EnglishTranslations[name] == title.English,
                $"incorrect BFV map title for {map.InternalId}");
        }

        foreach (var (alias, expected) in new[]
        {
            ("MP_Marita", "MP_Kalamas"), ("MP_TwistedSteel", "MP_Escaut"),
            ("MP_Aerodrome", "MP_Foxhunt"), ("MP_AfricanFox", "MP_Foxhunt"),
            ("MP_WE_Grind_Devastation", "MP_Devastation")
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

        Check(!RotationText.TryNormalize("valid;Conquest0;1\nbad", out _, out var invalid) &&
              invalid is { Kind: RotationTextErrorKind.InvalidLine, LineNumber: 2 },
            "invalid map rotation line was not reported with its line number");
        Check(!RotationText.TryNormalize(" \r\n ", out _, out var empty) &&
              empty is { Kind: RotationTextErrorKind.Empty },
            "empty map rotation text was not rejected");
        Check(!RotationText.TryNormalize("Levels/MP/MP_Arras/MP_Arras;Conquest0;0", out _, out _),
            "non-positive round count was accepted");
        Check(!RotationText.TryNormalize("Levels/MP/MP_Arras/MP_Arras;Conquest0", out _, out _),
            "two-part map rotation line was accepted");
        return Task.CompletedTask;
    }

    private static Task ServerRulesEditorSurfaces()
    {
        var full = ServerSettingsCatalog.Groups.SelectMany(group => ServerSettingsCatalog.PanelInGroup(group.Group)).ToArray();
        var setup = ServerSettingsCatalog.Groups.SelectMany(group => ServerSettingsCatalog.PanelInGroup(group.Group, roomSetup: true)).ToArray();
        Check(full.Length == 47 && full.Select(definition => definition.RawKey).Distinct().Count() == full.Length,
            "full rules editor must have one control per raw setting");
        Check(setup.Length == 45 && !setup.Any(definition => definition.Key is
                ServerSettingsCatalog.TicketCountScaleKey or ServerSettingsCatalog.RoundTimeLimitKey),
            "room setup must delegate ticket and time inputs to the host editor");
        Check(setup.Count(definition => definition.Group == ServerSettingGroup.Rules) == 3,
            "embedded rules keep damage and both respawn scales");
        var gadget = ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableHandGrenades"];
        var weapon = ServerSettingsCatalog.ByKey["Official.Weapons.Grenades"];
        Check(full.Contains(gadget) && !full.Contains(weapon) && ServerSettingsCatalog.Supported.Contains(weapon),
            "grenade compatibility alias stays persisted without a duplicate control");
        var profile = ServerSettingsProfile.CreateDefault();
        profile.SetBoolean(gadget, false);
        Check(!profile.GetBoolean(weapon), "hidden grenade alias follows the single editor control");
        Check(profile.FormatRuntimeText().Split('\n').Count(line => line.StartsWith("GameSettings.Generic_EnableHandGranades ", StringComparison.Ordinal)) == 1,
            "shared grenade node is emitted once");
        return Task.CompletedTask;
    }

    private static Task ServerSettingsCatalogAndProfile()
    {
        var definitions = ServerSettingsCatalog.All;
        Check(definitions.Count == 52, "the catalog must show 47 official and 5 extension definitions");
        Check(definitions.Select(definition => definition.Key).Distinct(StringComparer.Ordinal).Count() == 52,
            "all catalog ids must be unique");
        Check(ServerSettingsCatalog.Supported.Count == 52 &&
              ServerSettingsCatalog.Official.Count == 47 &&
              ServerSettingsCatalog.Extensions.Count == 5,
            "supported/official/extension catalog counts are wrong");
        Check(ServerSettingsCatalog.Supported.Select(definition => definition.Key).Distinct(StringComparer.Ordinal).Count() == 52 &&
              ServerSettingsCatalog.Supported.Select(definition => definition.RuntimeKey).Where(key => key is not null).Distinct(StringComparer.Ordinal).Count() == 52 &&
              ServerSettingsCatalog.Supported.All(definition => definition.RawKey is not null),
            "supported server settings keys and runtime fields must be unique");
        Check(definitions.Where(definition => !definition.IsSupported).All(definition => definition.RuntimeKey is null),
            "unimplemented catalog entries must not have runtime fields");
        Check(ServerSettingsCatalog.InGroup(ServerSettingGroup.Classes).Count() == 4 &&
              ServerSettingsCatalog.InGroup(ServerSettingGroup.Gadgets).Count() == 9 &&
              ServerSettingsCatalog.InGroup(ServerSettingGroup.Other).Count() == 15 &&
              ServerSettingsCatalog.InGroup(ServerSettingGroup.Rules).Count() == 5 &&
              ServerSettingsCatalog.InGroup(ServerSettingGroup.Vehicles).Count() == 4 &&
              ServerSettingsCatalog.InGroup(ServerSettingGroup.Weapons).Count() == 15,
            "catalog group counts do not match the official/extension catalog");
        Check(ServerSettingsCatalog.OfficialInGroup(ServerSettingGroup.Classes).Count() == 4 &&
              ServerSettingsCatalog.OfficialInGroup(ServerSettingGroup.Gadgets).Count() == 8 &&
              ServerSettingsCatalog.OfficialInGroup(ServerSettingGroup.Other).Count() == 12 &&
              ServerSettingsCatalog.OfficialInGroup(ServerSettingGroup.Rules).Count() == 5 &&
              ServerSettingsCatalog.OfficialInGroup(ServerSettingGroup.Vehicles).Count() == 4 &&
              ServerSettingsCatalog.OfficialInGroup(ServerSettingGroup.Weapons).Count() == 14,
            "official group counts do not match the BFV Community Games catalog");
        Check(ServerSettingsCatalog.PanelInGroup(ServerSettingGroup.Classes).Count() == 4 &&
              ServerSettingsCatalog.PanelInGroup(ServerSettingGroup.Gadgets).Count() == 9 &&
              ServerSettingsCatalog.PanelInGroup(ServerSettingGroup.Other).Count() == 12 &&
              ServerSettingsCatalog.PanelInGroup(ServerSettingGroup.Rules).Count() == 5 &&
              ServerSettingsCatalog.PanelInGroup(ServerSettingGroup.Vehicles).Count() == 4 &&
              ServerSettingsCatalog.PanelInGroup(ServerSettingGroup.Weapons).Count() == 13,
            "panel group counts must show 46 independent official entries and the gadget master");
        Check(ServerSettingsCatalog.SupportedInGroup(ServerSettingGroup.Classes).Count() == 4 &&
              ServerSettingsCatalog.SupportedInGroup(ServerSettingGroup.Gadgets).Count() == 9 &&
              ServerSettingsCatalog.SupportedInGroup(ServerSettingGroup.Other).Count() == 15 &&
              ServerSettingsCatalog.SupportedInGroup(ServerSettingGroup.Rules).Count() == 5 &&
              ServerSettingsCatalog.SupportedInGroup(ServerSettingGroup.Vehicles).Count() == 4 &&
              ServerSettingsCatalog.SupportedInGroup(ServerSettingGroup.Weapons).Count() == 15,
            "supported group counts are wrong");
        var compass = ServerSettingsCatalog.ById["Official.Other.Compass"];
        Check(compass.IsSupported &&
              compass.IsOfficial &&
              compass.RuntimeKey == "official/other/EnableCompass" &&
              compass.RawKey == "GameSettings.EnableCompass" &&
              compass.HasRuntimeReadback,
            "Compass must use the official-category readback field");
        var transport = ServerSettingsCatalog.ById["Official.Vehicles.Transport"];
        var water = ServerSettingsCatalog.ById["Official.Vehicles.Water"];
        Check(transport.IsSupported && transport.RawKey == "GameSettings.Vehicle_AllowTransportLand" &&
              transport.RuntimeKey == "official/vehicles/Vehicle_AllowTransport" &&
              ServerSettingsCatalog.GameSettingKeysFor(transport).SequenceEqual(new[]
              {
                  "GameSettings.Vehicle_AllowTransportLand",
                  "GameSettings.Vehicle_AllowTransportSea"
              }) &&
              water.IsSupported && water.RawKey == "GameSettings.Vehicle_AllowCombatSea" &&
              water.RuntimeKey == "official/vehicles/Vehicle_AllowCombatSea" &&
              ServerSettingsCatalog.GameSettingKeysFor(water).SequenceEqual(new[] { "GameSettings.Vehicle_AllowCombatSea" }),
            "Transport and Water must use their verified GameSetting nodes and official-category readback fields");
        Check(ServerSettingsCatalog.Official.All(definition =>
                  definition.RuntimeKey is not null &&
                  definition.RuntimeGroup == "official/" + definition.Group.ToString().ToLowerInvariant() &&
                  ServerSettingsCatalog.GameSettingKeysFor(definition).Count > 0),
            "every official setting must use an official-category runtime field");
        Check(ServerSettingsCatalog.ByLegacyRuntimeKey.TryGetValue("misc/hud", out var legacyHud) &&
              legacyHud.Key == "SyncedBFSettings.NoHud" &&
              ServerSettingsCatalog.ByLegacyRuntimeKey.TryGetValue("weapons/self-loading rifles", out var legacySemiAuto) &&
              legacySemiAuto.Key == "SyncedBFSettings.EnableSemiAutoRifle",
            "legacy TONGA runtime fields must remain available as compatibility aliases");
        Check(ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableSelfLoadingRifles"].IsMappingUnverified &&
              ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableAssaultRifles"].IsMappingUnverified,
            "known mapping-uncertain fields must be marked");
        Check(ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableGadgets"].Source == ServerSettingSource.TongaExtension &&
              ServerSettingsCatalog.ByKey["Game.DisablePreRound"].Source == ServerSettingSource.BfvHost &&
              ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableGadgets"].IsExtension &&
              ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableGadgets"].ShowInPanel &&
              !ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableMinimapSpotting"].ShowInPanel,
            "extensions must keep their source and panel visibility policy");

        var noHud = ServerSettingsCatalog.ByKey["SyncedBFSettings.NoHud"];
        Check(noHud.IsInverted, "known inverse UI semantics were not marked");
        Check(ServerSettingsCatalog.ByKey.ContainsKey("SyncedSoldierSettings.AimAssistSlowdownEnabled"),
            "the aim-assist setting uses the wrong raw key");
        Check(!ServerSettingsCatalog.ByKey.ContainsKey("BFServer.BehemothsEnabled") &&
              !ServerSettingsCatalog.ByKey.ContainsKey("BFServer.EliteKitEnabled") &&
              !ServerSettingsCatalog.ByKey.ContainsKey("SyncedBFSettings.EnableWeaponsForAll") &&
              !ServerSettingsCatalog.ByKey.ContainsKey("SyncedBFSettings.EnableMapVoting") &&
              !ServerSettingsCatalog.ByKey.ContainsKey("SyncedGame.LockLatency"),
            "BF1-only server settings were not removed from the BFV catalog");

        var assaultRifles = ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableAssaultRifles"];
        Check(assaultRifles.IsSupported &&
              assaultRifles.RuntimeKey == "official/weapons/Generic_EnableAssaultRifles" &&
              assaultRifles.RawKey == assaultRifles.Key && assaultRifles.IsMappingUnverified,
            "official weapon categories must use official readback fields");
        Check(ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableSemiAutoRifle"].RuntimeKey == "official/weapons/Generic_EnableSemiAutoRifles" &&
              ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableSelfLoadingRifles"].RuntimeKey == "official/weapons/Generic_EnableSelfLoadingRifles" &&
              ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableSingleActionRifle"].RuntimeKey == "official/weapons/Generic_EnableSingleActionRifles",
            "the BFV rifle categories were mapped to the wrong official fields");
        var gadgetGrenades = ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableHandGrenades"];
        var weaponGrenades = ServerSettingsCatalog.ByKey["Official.Weapons.Grenades"];
        Check(weaponGrenades.IsSupported &&
              weaponGrenades.RawKey == gadgetGrenades.RawKey &&
              gadgetGrenades.RuntimeKey == "official/gadgets/Generic_EnableHandGranades" &&
              weaponGrenades.RuntimeKey == "official/weapons/Generic_EnableHandGranades" &&
              ServerSettingsCatalog.RawKeyGroups[gadgetGrenades.Key].Count == 2,
            "the gadget and weapon grenade entries must share one raw key but use category-specific official fields");

        var ticket = ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey];
        var round = ServerSettingsCatalog.ByKey[ServerSettingsCatalog.RoundTimeLimitKey];
        Check(ServerSettingsCatalog.FormatPercentValue(ticket, 211) == "2.110000" &&
              ServerSettingsCatalog.TryParsePercent(ticket, "2.110000", out var parsedTicket) &&
              parsedTicket == 211,
            "ticket percentage/factor conversion is wrong");
        Check(ServerSettingsCatalog.FormatPercentValue(round, 101) == "101" &&
              ServerSettingsCatalog.TryParsePercent(round, "101", out var parsedRound) &&
              parsedRound == 101,
            "round-time percentage conversion is wrong");
        Check(ServerSettingsCatalog.FormatPercentValue(round, 500) == "500" &&
              ServerSettingsCatalog.TryParsePercent(round, "500", out var parsedRoundMax) &&
              parsedRoundMax == 500 &&
              !ServerSettingsCatalog.TryParsePercent(round, "501", out _),
            "round time must allow the official 500% maximum");
        Check(!ServerSettingsCatalog.TryParsePercent(ticket, "not-a-number", out _) &&
              !ServerSettingsCatalog.TryParsePercent(ticket, "301", out _),
            "invalid percentages must be rejected");

        Check(ServerSettingsCatalog.SerializeBoolean(noHud, true) == "0" &&
              ServerSettingsCatalog.SerializeBoolean(noHud, false) == "1" &&
              ServerSettingsCatalog.TryParseBoolean(noHud, "0", out var noHudValue) && noHudValue,
            "inverted NoHud semantics did not round-trip");
        Check(ServerSettingsCatalog.SerializeBoolean(
                  ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableMinimapSpotting"], true) == "1",
            "direct boolean serialization is wrong");

        var profile = ServerSettingsProfile.CreateDefault();
        Check(profile.Values.Count == 52 && profile.GetPercent(ticket) == 199,
            "default profile must contain all 52 settings and preserve the launcher ticket default");
        var runtimeText = profile.FormatRuntimeText();
        Check(runtimeText.Contains("GameSettings.EnableCompass 1\n", StringComparison.Ordinal) &&
              runtimeText.Contains("GameSettings.Vehicle_AllowTransportLand 1\n", StringComparison.Ordinal) &&
              runtimeText.Contains("GameSettings.Vehicle_AllowTransportSea 1\n", StringComparison.Ordinal) &&
              runtimeText.Contains("GameSettings.Vehicle_AllowCombatSea 1\n", StringComparison.Ordinal) &&
              runtimeText.Contains("GameSettings.Generic_EnableHandGranades 1\n", StringComparison.Ordinal),
            "runtime transport text must mirror the official GameSetting nodes");
        Check(runtimeText.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                  .Count(line => line.StartsWith("GameSettings.Generic_EnableHandGranades ", StringComparison.Ordinal)) == 1,
            "shared GameSetting keys must be emitted only once");
        Check(runtimeText.Contains("GameSettings.EnableHUD 1\n", StringComparison.Ordinal),
            "HUD GameSetting must use the UI logical value, not the inverted NoHud value");
        var gameSettingKeys = ServerSettingsCatalog.Supported
            .SelectMany(ServerSettingsCatalog.GameSettingKeysFor)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Check(gameSettingKeys.Length == 49, "the catalog must map 49 official GameSetting nodes");
        var runtimeLines = runtimeText.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        foreach (var gameSettingKey in gameSettingKeys)
        {
            Check(runtimeLines.Count(line => line.StartsWith(gameSettingKey + " ", StringComparison.Ordinal)) == 1,
                "runtime transport text must contain each GameSetting node once: " + gameSettingKey);
        }
        Check(runtimeLines.Length == 97, "runtime transport text must contain 51 legacy lines and 46 GameSetting mirrors");
        var preRound = ServerSettingsCatalog.ByKey[ServerSettingsCatalog.DisablePreRoundKey];
        Check(profile.GetBoolean(preRound) && ServerSettingsCatalog.SerializeBoolean(preRound, true) == "1",
            "the default profile must enable DisablePreRound");
        profile.SetPercent(ticket, 211);
        profile.SetBoolean(noHud, false);
        Check(profile.GetRaw(ticket) == "2.110000" && profile.GetRaw(noHud) == "1",
            "typed profile setters did not preserve raw policy");
        profile.Values["SyncedGame.LockLatency"] = "1";
        profile.Normalize();
        Check(!profile.Values.ContainsKey("SyncedGame.LockLatency"),
            "removed BF1 settings must be pruned from loaded profiles");
        profile.SetBoolean(gadgetGrenades, false);
        Check(!profile.GetBoolean(weaponGrenades),
            "the shared hand-grenade key must keep both UI entries in sync");
        var oneGrenadeLine = profile.FormatText()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Count(line => line.StartsWith("SyncedBFSettings.EnableHandGrenades ", StringComparison.Ordinal));
        Check(oneGrenadeLine == 1,
            "a shared raw key must be emitted only once");

        var document = ServerSettingsDocument.Parse(
            "\r\n# keep this comment\r\n" +
            "SyncedBFSettings.RoundTimeLimit 500\r\n" +
            "SyncedBFSettings.TicketCountScale 2.110000\r\n" +
            "SyncedBFSettings.TicketCountScale 1.500000\r\n" +
            "SyncedBFSettings.EnableAssaultRifles 0\r\n" +
            "ServerSettings.CustomThing 7\r\n" +
            "// keep this too\r\n");
        Check(document.Values[ServerSettingsCatalog.RoundTimeLimitKey] == "500" &&
              document.Values[ServerSettingsCatalog.TicketCountScaleKey] == "1.500000" &&
              document.Values["SyncedBFSettings.EnableAssaultRifles"] == "0",
            "known keys must keep the last duplicate value");
        Check(document.ExtraLines.Any(line => line.Contains("ServerSettings.CustomThing 7", StringComparison.Ordinal)) &&
              document.ExtraLines.Any(line => line.Contains("# keep this comment", StringComparison.Ordinal)),
            "unknown lines and comments were not preserved");

        var imported = ServerSettingsProfile.FromDocument(document);
        Check(imported.GetPercent(ticket) == 150 && imported.GetPercent(round) == 500 &&
              !imported.GetBoolean(assaultRifles),
            "document import did not convert known percentages or raw-only values");
        var formatted = imported.FormatText();
        Check(formatted.Contains("SyncedBFSettings.RoundTimeLimit 500\n", StringComparison.Ordinal) &&
              formatted.Contains("SyncedBFSettings.TicketCountScale 1.500000\n", StringComparison.Ordinal) &&
              formatted.Contains("SyncedBFSettings.EnableAssaultRifles 0\n", StringComparison.Ordinal) &&
              formatted.Contains("SyncedBFSettings.EnableSelfLoadingRifles 1\n", StringComparison.Ordinal) &&
              formatted.Contains("ServerSettings.CustomThing 7\n", StringComparison.Ordinal) &&
              !formatted.Contains("Official.", StringComparison.Ordinal),
            "formatted rules text lost known or preserved lines or included a placeholder");

        var root = Path.Combine(Path.GetTempPath(), "TongaPilotRulesTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "profiles", "server-settings.json");
            ServerSettingsProfileStore.Save(path, imported);
            var bytes = File.ReadAllBytes(path);
            Check(bytes.Length > 0 && bytes[0] != 0xEF, "rules profiles must be UTF-8 without BOM");
            var reloaded = ServerSettingsProfileStore.Load(path);
            Check(reloaded is not null &&
                  reloaded.GetPercent(ticket) == 150 &&
                  reloaded.ExtraLines.Any(line => line.Contains("ServerSettings.CustomThing 7", StringComparison.Ordinal)),
                "rules profile did not round-trip");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static Task ServerSettingsKitMapping()
    {
        var profileKeys = new[] { "Kit3Enabled", "Kit4Enabled", "Kit2Enabled", "Kit1Enabled" };
        var nativeKeys = new[] { "Kit1Enabled", "Kit2Enabled", "Kit3Enabled", "Kit4Enabled" };
        var gameSettings = new[] { "Assault", "Medic", "Support", "Scout" };
        var legacyFields = new[] { "scouts", "support", "assault", "medic" };
        for (var disabled = 0; disabled < 4; disabled++)
        {
            var profile = ServerSettingsProfile.CreateDefault();
            // Existing JSON profiles retain their earlier UI meaning.
            profile.Values["SyncedBFSettings." + profileKeys[disabled]] = "0";
            profile.Normalize();
            var text = profile.FormatRuntimeText();
            var imported = ServerSettingsProfile.FromDocument(ServerSettingsDocument.Parse(profile.FormatText()));
            var legacy = new JsonObject();
            var official = new JsonObject();
            for (var i = 0; i < 4; i++)
            {
                var definition = ServerSettingsCatalog.ByKey["SyncedBFSettings." + profileKeys[i]];
                var value = i != disabled;
                var rawKey = "SyncedBFSettings." + nativeKeys[i];
                Check(definition.RawKey == rawKey && ServerSettingsCatalog.ByRawKey[rawKey] == definition,
                    "kit native raw key must match BFV's index");
                Check(!definition.IsMappingUnverified && definition.LegacyRuntimeKey == "kits/" + legacyFields[i],
                    "kit legacy aliases must follow V9 offsets");
                var publicDefinition = PublicRoomSettingsCatalog.All.Single(item =>
                    item.Group == ServerSettingGroup.Classes && item.Label == definition.Label);
                Check(publicDefinition.GroupKey == "kits" && publicDefinition.FieldKey == legacyFields[i],
                    "public V9 kit fields must use the same native class mapping");
                Check(text.Split('\n').Contains(rawKey + (value ? " 1" : " 0")) &&
                      text.Split('\n').Contains("GameSettings.Generic_Enable" + gameSettings[i] + "Kit" + (value ? " 1" : " 0")),
                    "kit raw and GameSettings lines must select the same class");
                Check(profile.GetBoolean(definition) == value && imported.GetBoolean(definition) == value,
                    "existing profile meaning and raw document round-trip must agree");
                legacy[legacyFields[i]] = value;
                official["Generic_Enable" + gameSettings[i] + "Kit"] = value;
            }
            Check(RuntimeSettingsSnapshot.TryCreate(new RconMessage(new JsonObject
                { ["settings"] = new JsonObject { ["kits"] = legacy } }), out var legacySnapshot),
                "legacy kit snapshot must parse");
            Check(RuntimeSettingsSnapshot.TryCreate(new RconMessage(new JsonObject
                { ["settings"] = new JsonObject { ["official"] = new JsonObject { ["classes"] = official } } }), out var snapshot),
                "official kit snapshot must parse");
            for (var i = 0; i < 4; i++)
            {
                var definition = ServerSettingsCatalog.ByKey["SyncedBFSettings." + profileKeys[i]];
                Check(legacySnapshot.TryGetBoolean(definition, out var oldValue) && oldValue == (i != disabled) &&
                      snapshot.TryGetBoolean(definition, out var newValue) && oldValue == newValue,
                    "legacy and official kit snapshots must agree with BFV");
            }
        }
        return Task.CompletedTask;
    }

    private static Task RuntimeSettingsSnapshotParsing()
    {
        var payload = new JsonObject
        {
            ["settings"] = new JsonObject
            {
                ["misc"] = new JsonObject
                {
                    ["minimap spotting"] = true,
                    ["nametags"] = true,
                    ["hud"] = false,
                    ["3d spotting"] = true,
                    ["disable pre-round"] = true,
                    ["compass"] = true,
                    ["behemoths"] = true,
                    ["unknown setting"] = 3
                },
                ["scales"] = new JsonObject
                {
                    ["vehicle respawn time"] = 1.25,
                    ["round time limit"] = 500,
                    ["bullet damage"] = 0.5,
                    ["ticket count"] = 2.11,
                    ["respawn time"] = 0.9
                },
                ["weapons"] = new JsonObject
                {
                    ["melee"] = true,
                    ["handgun"] = false,
                    ["self-loading rifles"] = true,
                    ["single-action rifles"] = false
                },
                ["vehicles"] = new JsonObject
                {
                    ["land vehicles"] = false,
                    ["air vehicles"] = true,
                    ["transport"] = true,
                    ["water"] = false
                },
                ["kits"] = new JsonObject
                {
                    ["scouts"] = true
                },
                ["extra"] = new JsonObject { ["x"] = 1 }
            }
        };

        Check(RuntimeSettingsSnapshot.TryCreate(new RconMessage(payload), out var snapshot) &&
              snapshot.HasValues && snapshot.SourceCommand == "greeting",
            "a settings greeting was not captured");
        Check(snapshot.TryGetBoolean(ServerSettingsCatalog.ByKey["SyncedBFSettings.NoHud"], out var hud) && !hud &&
              snapshot.TryGetBoolean(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.DisablePreRoundKey], out var preRound) &&
              preRound,
            "runtime boolean and inverted polarity mapping is wrong");
        Check(snapshot.TryGetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey], out var ticket) &&
              ticket == 211 &&
              snapshot.TryGetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.RoundTimeLimitKey], out var round) &&
              round == 500,
            "runtime percentage mapping is wrong");
        Check(snapshot.TryGetBoolean(ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableSemiAutoRifle"], out var semiAuto) &&
              semiAuto &&
              snapshot.TryGetBoolean(ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableSingleActionRifle"], out var singleAction) &&
              !singleAction &&
              !snapshot.Has(ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableSelfLoadingRifles"]),
            "BFV rifle runtime fields were mapped to the wrong raw keys");
        Check(snapshot.TryGetBoolean(ServerSettingsCatalog.ByKey["Official.Other.Compass"], out var compassReadback) &&
              compassReadback &&
              snapshot.TryGetBoolean(ServerSettingsCatalog.ByKey["Official.Vehicles.Transport"], out var transportReadback) &&
              transportReadback &&
              snapshot.TryGetBoolean(ServerSettingsCatalog.ByKey["Official.Vehicles.Water"], out var waterReadback) &&
              !waterReadback,
            "Compass/Transport/Water runtime readback fields were not parsed");
        Check(snapshot.UnknownFields.Any(field => field.Contains("misc/unknown setting", StringComparison.Ordinal)) &&
              snapshot.UnknownFields.Any(field => field.Contains("extra/x", StringComparison.Ordinal)),
            "unknown runtime settings were not retained");
        Check(snapshot.UnknownFields.Any(field => field.Contains("misc/behemoths", StringComparison.Ordinal)),
            "removed BF1 runtime fields must stay unknown instead of being mapped");

        var mainsettings = new JsonObject
        {
            ["command"] = "mainsettings",
            ["mainsettings"] = new JsonObject
            {
                ["settings"] = new JsonObject
                {
                    ["misc"] = new JsonObject { ["hud"] = true }
                }
            }
        };
        Check(RuntimeSettingsSnapshot.TryCreate(new RconMessage(mainsettings), out var mainSnapshot) &&
              mainSnapshot.SourceCommand == "mainsettings" &&
              mainSnapshot.TryGetBoolean(ServerSettingsCatalog.ByKey["SyncedBFSettings.NoHud"], out var mainHud) &&
              mainHud,
            "the mainsettings shape was not parsed");

        var officialPayload = new JsonObject
        {
            ["settings"] = new JsonObject
            {
                ["misc"] = new JsonObject { ["hud"] = true },
                ["official"] = new JsonObject
                {
                    ["classes"] = new JsonObject { ["Generic_EnableAssaultKit"] = true },
                    ["gadgets"] = new JsonObject { ["Generic_EnableAmmoSupplyGadgets"] = true },
                    ["other"] = new JsonObject
                    {
                        ["EnableCompass"] = true,
                        ["EnableHUD"] = false,
                        ["EnableMinimap"] = true
                    },
                    ["rules"] = new JsonObject
                    {
                        ["Generic_SetBulletDamageScale"] = 0.5,
                        ["Generic_RoundTimeLimit"] = 500,
                        ["Generic_TicketCountScale"] = 1.5
                    },
                    ["vehicles"] = new JsonObject
                    {
                        ["Vehicle_AllowTransport"] = false,
                        ["Vehicle_AllowCombatSea"] = true
                    },
                    ["weapons"] = new JsonObject
                    {
                        ["Generic_EnableSelfLoadingRifles"] = true,
                        ["Generic_EnableHandGranades"] = false
                    }
                }
            }
        };
        Check(RuntimeSettingsSnapshot.TryCreate(new RconMessage(officialPayload), out var officialSnapshot) &&
              officialSnapshot.UnknownFields.Count == 0 &&
              officialSnapshot.TryGetBoolean(ServerSettingsCatalog.ByKey["SyncedBFSettings.Kit3Enabled"], out var officialAssault) &&
              officialAssault &&
              officialSnapshot.TryGetBoolean(ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableAmmoSupplyGadgets"], out var officialAmmo) &&
              officialAmmo &&
              officialSnapshot.TryGetBoolean(ServerSettingsCatalog.ByKey["Official.Other.Compass"], out var officialCompass) &&
              officialCompass &&
              officialSnapshot.TryGetBoolean(ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableMinimap"], out var officialMinimap) &&
              officialMinimap &&
              officialSnapshot.TryGetBoolean(ServerSettingsCatalog.ByKey["SyncedBFSettings.NoHud"], out var officialHud) &&
              !officialHud &&
              officialSnapshot.TryGetBoolean(ServerSettingsCatalog.ByKey["Official.Vehicles.Transport"], out var officialTransport) &&
              !officialTransport &&
              officialSnapshot.TryGetBoolean(ServerSettingsCatalog.ByKey["Official.Vehicles.Water"], out var officialWater) &&
              officialWater &&
              officialSnapshot.TryGetBoolean(ServerSettingsCatalog.ByKey["SyncedBFSettings.EnableSelfLoadingRifles"], out var officialSelfLoading) &&
              officialSelfLoading &&
              officialSnapshot.TryGetBoolean(ServerSettingsCatalog.ByKey["Official.Weapons.Grenades"], out var officialGrenades) &&
              !officialGrenades,
            "official-category runtime values were not parsed or did not override legacy aliases");
        Check(officialSnapshot.TryGetPercent(ServerSettingsCatalog.ByKey["SyncedGame.BulletDamageModifier"], out var officialBullet) &&
              officialBullet == 50 &&
              officialSnapshot.TryGetPercent(ServerSettingsCatalog.ByKey["SyncedBFSettings.RoundTimeLimit"], out var officialRoundTime) &&
              officialRoundTime == 500 &&
              officialSnapshot.TryGetPercent(ServerSettingsCatalog.ByKey["SyncedBFSettings.TicketCountScale"], out var officialTickets) &&
              officialTickets == 150,
            "official-category numeric readback was not parsed");

        Check(!RuntimeSettingsSnapshot.TryCreate(new RconMessage(new JsonObject()), out _),
            "an empty payload must not produce a runtime settings snapshot");

        var errorMessage = new RconMessage(new JsonObject
        {
            ["command"] = "error",
            ["m_Value"] = "Invalid setting format: SyncedBFSettings.Broken"
        });
        Check(RuntimeConsoleFeedback.TryCreate(errorMessage, out var consoleError) &&
              consoleError.IsError &&
              consoleError.Value == "Invalid setting format: SyncedBFSettings.Broken",
            "runtime console error responses were not captured");
        var consoleValueMessage = new RconMessage(new JsonObject
        {
            ["command"] = "consoleval",
            ["m_Value"] = "1"
        });
        Check(RuntimeConsoleFeedback.TryCreate(consoleValueMessage, out var consoleValue) &&
              !consoleValue.IsError &&
              consoleValue.Value == "1",
            "runtime console value responses were not captured");
        Check(!RuntimeConsoleFeedback.TryCreate(new RconMessage(new JsonObject { ["command"] = "settings" }), out _),
            "unrelated runtime messages must not become console feedback");
        return Task.CompletedTask;
    }

    private static Task LauncherRoomProfileIsolation()
    {
        var defaults = LauncherRoomProfile.CreateDefault();
        Check(defaults.ServerName.Length == 14 &&
              defaults.ServerName.StartsWith("TongaPilot", StringComparison.Ordinal) &&
              defaults.ServerName[10..].All(char.IsAsciiDigit),
            "the default room name must be TongaPilot plus four digits");
        Check(new HostSettings().DisablePreRound,
            "the default host settings must enable DisablePreRound");
        Check(defaults.TickRate == 60 && new HostSettings().TickRate == 60,
            "the default room refresh rate must be 60");

        var rules = ServerSettingsProfile.CreateDefault();
        var ticket = ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey];
        var round = ServerSettingsCatalog.ByKey[ServerSettingsCatalog.RoundTimeLimitKey];
        var preRound = ServerSettingsCatalog.ByKey[ServerSettingsCatalog.DisablePreRoundKey];
        rules.SetPercent(ticket, 211);
        rules.SetPercent(round, 101);
        rules.SetBoolean(preRound, true);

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
        Check(rules.GetPercent(ticket) == 150 && rules.GetPercent(round) == 80 &&
              !rules.GetBoolean(preRound),
            "host quick fields did not update the canonical rules profile");
        var preparedForHost = HostSettingsRuleSync.PrepareForHost(host, rules);
        var preparedForHostText = preparedForHost.FormatRuntimeText();
        Check(preparedForHost.GetPercent(ticket) == 150 && preparedForHost.GetPercent(round) == 80 &&
              !preparedForHost.GetBoolean(preRound) &&
              preparedForHostText.Contains("SyncedBFSettings.TicketCountScale 1.500000\n", StringComparison.Ordinal) &&
              preparedForHostText.Contains("SyncedBFSettings.RoundTimeLimit 80\n", StringComparison.Ordinal) &&
              preparedForHostText.Contains("GameSettings.Generic_TicketCountScale 1.500000\n", StringComparison.Ordinal) &&
              preparedForHostText.Contains("GameSettings.Generic_RoundTimeLimit 80\n", StringComparison.Ordinal) &&
              preparedForHostText.Contains("Game.DisablePreRound 0\n", StringComparison.Ordinal) &&
              preparedForHostText.Contains("GameSettings.Generic_EnableAssaultRifles 1\n", StringComparison.Ordinal),
            "host-prepared rules must carry host values into raw and GameSetting mirrors");

        var roundTrip = LauncherRoomProfile.FromHostSettings(host);
        Check(roundTrip.ServerName == room.ServerName && roundTrip.Level == room.Level &&
              roundTrip.MaxPlayers == 48 && roundTrip.TickRate == 144 && roundTrip.IsSpectator &&
              roundTrip.UseProxy,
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
                  reloaded.Level == room.Level && reloaded.MaxPlayers == 48 &&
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
}
