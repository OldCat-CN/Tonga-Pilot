using System.Buffers.Binary;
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

internal static class Program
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
        await RunAsync("frame encoding", FrameEncoding);
        await RunAsync("Tonga.cfg round-trip and unknown retention", ConfigRoundTrip);
        await RunAsync("preround flag mapping", PreRoundMapping);
        await RunAsync("launcher settings round-trip", LauncherSettingsRoundTrip);
        await RunAsync("launcher portable data migration", LauncherDataMigrationImport);
        await RunAsync("runtime DLL resolution order", RuntimeDllResolution);
        await RunAsync("launcher language and English catalog", LanguageSupport);
        await RunAsync("LAN room protocol and lookups", LanProtocolAndLookups);
        await RunAsync("LAN loopback directory handshake", LanLoopbackDirectory);
        await RunAsync("LAN runtime session file", LanRuntimeSessionFile);
        await RunAsync("RCON room roster push parsing", RconRoomRosterParsing);
        await RunAsync("log remote-control port", LogRemoteControlPort);
        await RunAsync("Steam metadata parsing", SteamMetadata);
        await RunAsync("API paging and de-duplication", ApiPaging);
        await RunAsync("API second-page partial result", ApiPartial);
        await RunAsync("API detail endpoint", ApiDetail);
        await RunAsync("API first-page failure", ApiFailure);
        await RunAsync("TCP listener lookup", TcpListenerLookup);
        await RunAsync("RCON auth, greeting, console and keepalive", RconHappyPath);
        await RunAsync("RCON rejected password", RconAuthFailure);
        await RunAsync("Injection argument validation", InjectionValidation);
        await RunAsync("module state of current process", CurrentProcessModuleState);
        await RunAsync("pending launch request reuse window", PendingLaunchReuse);
        await RunAsync("EAAC temporary rename and restore", EaacRenameFlow);
        await RunAsync("server settings file store", ServerSettingsStoreRoundTrip);
        await RunAsync("map rotation text normalization", RotationTextParsing);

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

            var host = HostSettings.FromConfig(config);
            Check(host.DisablePreRound, "HostSettings lost the preround flag");
            host.ServerName = "test";
            host.Level = "Levels/MP/MP_Rotterdam/MP_Rotterdam";
            host.Mode = "Conquest0";
            Check(RconCommands.Server(host)["m_DisablePreRound"]?.GetValue<string>() == "1",
                "server command must forward the preround flag as the string 1");

            host.DisablePreRound = false;
            host.ApplyToConfig(config);
            TongaConfigStore.Save(config, paths);
            var reloaded = TongaConfig.Load(paths);
            Check(!reloaded.DisablePreRound, "preround=0 must mean the preparation period is enabled");
            Check(reloaded.Root["preround"]?.GetValue<string>() == "0", "preround was not written as 0");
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
                HostLevel = "Levels/MP/MP_Rotterdam/MP_Rotterdam",
                Language = LauncherLocalization.English
            };
            settings.Save(path);
            var loaded = LauncherSettings.Load(path);
            Check(loaded.BfvPath == settings.BfvPath && loaded.ControlPort == 11790 &&
                  loaded.RconAuthTimeoutSeconds == 25 &&
                  loaded.AutoRefresh && loaded.HostLevel == settings.HostLevel &&
                  loaded.Language == LauncherLocalization.English &&
                  loaded.TongaDllPath == settings.TongaDllPath && loaded.TongaDllPathExplicit,
                "launcher settings did not round-trip");
            var missing = LauncherSettings.Load(Path.Combine(root, "missing-settings.json"));
            Check(missing.Language == LauncherLocalization.SimplifiedChinese &&
                  missing.RconAuthTimeoutSeconds == RconClient.DefaultAuthenticationTimeoutSeconds,
                "a missing settings file must default to Simplified Chinese and a 10 second RCON timeout");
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

            var defaultPaths = new AppPaths(roaming, local, launcher);
            Check(defaultPaths.IsPortableLauncherData, "a writable launcher directory must be used as portable data dir");
            Check(string.Equals(defaultPaths.LauncherDataDirectory, launcher, StringComparison.OrdinalIgnoreCase),
                "portable data directory is not the launcher directory");
            Check(string.Equals(defaultPaths.FallbackLauncherDataDirectory, Path.Combine(local, "TongaPilot"),
                  StringComparison.OrdinalIgnoreCase),
                "the fallback data directory must use the TongaPilot name");
            Check(string.Equals(defaultPaths.LegacyLauncherDataDirectory, legacy, StringComparison.OrdinalIgnoreCase),
                "the legacy import source must remain the old TongaLan directory");

            var legacySettings = new LauncherSettings
            {
                ControlPort = 12345,
                Language = LauncherLocalization.English
            };
            legacySettings.Save(Path.Combine(legacy, "settings.json"));
            File.WriteAllText(Path.Combine(legacy, "launcher.log"), "legacy log line\n",
                new UTF8Encoding(false));

            var paths = new AppPaths(roaming, local, launcher, launcher);
            Check(File.Exists(Path.Combine(legacy, "settings.json")) && File.Exists(Path.Combine(legacy, "launcher.log")),
                "legacy launcher files were not prepared");

            var imported = LauncherDataMigration.ImportLegacyIfNeeded(paths);
            Check(imported.Contains("settings.json") && imported.Contains("launcher.log"),
                "expected legacy launcher files were not imported");
            Check(File.Exists(paths.LauncherSettingsPath) && File.Exists(paths.LauncherLogPath),
                "imported files are missing from the launcher directory");
            var loaded = LauncherSettings.Load(paths.LauncherSettingsPath);
            Check(loaded.ControlPort == 12345 && loaded.Language == LauncherLocalization.English,
                "migrated launcher settings were not loaded from the new path");
            Check(File.ReadAllText(paths.LauncherLogPath) == "legacy log line\n",
                "migrated launcher log content changed");
            Check(File.Exists(Path.Combine(legacy, "settings.json")) && File.Exists(Path.Combine(legacy, "launcher.log")),
                "legacy launcher files must be kept as a backup");
            Check(File.Exists(Path.Combine(roaming, "TONGA", "Tonga.cfg")) &&
                  !File.Exists(Path.Combine(launcher, "Tonga.cfg")),
                "Tonga.cfg must stay in %APPDATA%\\TONGA");

            File.WriteAllText(paths.LauncherSettingsPath,
                "{\"Language\":\"zh-CN\"}", new UTF8Encoding(false));
            var second = LauncherDataMigration.ImportLegacyIfNeeded(paths);
            Check(second.Count == 0, "existing portable files must not be overwritten");
            Check(LauncherSettings.Load(paths.LauncherSettingsPath).Language ==
                  LauncherLocalization.SimplifiedChinese,
                "the existing portable settings file was replaced by legacy data");

            var blockedBase = Path.Combine(root, "blocked-base");
            File.WriteAllText(blockedBase, "not a directory", new UTF8Encoding(false));
            var fallbackPaths = new AppPaths(roaming, local, blockedBase);
            Check(!fallbackPaths.IsPortableLauncherData,
                "an unwritable launcher directory must use the fallback data directory");
            Check(string.Equals(fallbackPaths.LauncherDataDirectory, Path.Combine(local, "TongaPilot"),
                  StringComparison.OrdinalIgnoreCase),
                "fallback data directory must be %LOCALAPPDATA%\\TongaPilot");
            Check(fallbackPaths.CanImportLegacyLauncherData, "the new fallback should import old legacy data");
            var fallbackImported = LauncherDataMigration.ImportLegacyIfNeeded(fallbackPaths);
            Check(fallbackImported.Contains("settings.json") && fallbackImported.Contains("launcher.log"),
                "legacy files were not imported into the new fallback directory");
            Check(File.Exists(fallbackPaths.LauncherSettingsPath) && File.Exists(fallbackPaths.LauncherLogPath),
                "imported fallback files are missing");

            var selfLegacyPaths = new AppPaths(roaming, local, launcher, legacy);
            Check(!selfLegacyPaths.IsPortableLauncherData,
                "a legacy fallback path must not be treated as the portable data directory");
            Check(!selfLegacyPaths.CanImportLegacyLauncherData,
                "a legacy data directory must not import onto itself");
            Check(LauncherDataMigration.ImportLegacyIfNeeded(selfLegacyPaths).Count == 0,
                "legacy fallback must not import onto itself");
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
            Check(LauncherLocalization.T("征服（大型）") == "Conquest (Large)", "mode variant name was not translated");
            Check(LauncherLocalization.T("最后一战") == "Final Stand", "Final Stand mode name was not translated");
            Check(LauncherLocalization.T("游戏模式示例：Conquest0") == "Game mode example: Conquest0",
                "mode example hint was not translated");
            Check(LauncherLocalization.T("局域网房间设置") == "LAN Match Setup",
                "LAN English overlay was not loaded");
            Check(LauncherLocalization.T("局域网房间控制") == "LAN Room Control",
                "LAN room control English text was not loaded");
            Check(LauncherLocalization.T("玩家") == "Player",
                "LAN roster column translation was not loaded");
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
            120,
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

    private static Task PendingLaunchReuse()
    {
        var tracker = new PendingLaunchRequest();
        var now = new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc);
        Check(!tracker.HasPending, "a new launch tracker should not contain a pending request");
        Check(!tracker.TryBeginReuse(now, TimeSpan.FromMinutes(3), out _),
            "an empty launch tracker should not reuse a request");

        tracker.RecordRequested(now);
        Check(tracker.HasPending && tracker.RequestedAtUtc == now,
            "the tracker should retain the launch request time in UTC");
        Check(tracker.TryBeginReuse(now.AddSeconds(65), TimeSpan.FromMinutes(3), out var age) &&
              age == TimeSpan.FromSeconds(65),
            "a retry inside the reuse window should reuse the original launch request");
        Check(tracker.TryBeginReuse(now.AddMinutes(3), TimeSpan.FromMinutes(3), out _),
            "the reuse window boundary should still be reusable");
        Check(!tracker.TryBeginReuse(now.AddMinutes(3).AddSeconds(1), TimeSpan.FromMinutes(3), out _),
            "a retry after the reuse window should issue a new launch request");

        tracker.Clear();
        Check(!tracker.HasPending, "clearing the tracker should remove the pending request");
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
            Check(disabledAgain.Outcome == EaacBypassOutcome.Disabled, "second disable did not succeed");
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
