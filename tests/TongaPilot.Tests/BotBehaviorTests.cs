using System.Text;
using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static Task BotBehaviorEditorTests()
    {
        var editor = new BotBehaviorEditor();
        var team1 = editor.Get("team1");
        team1.Values["AttackPressure"] = "91";
        team1.Changed.Add("AttackPressure");
        team1.Values["GiveUpSeconds"] = "invalid draft";
        team1.Changed.Add("GiveUpSeconds");
        var lines = BotSnapshotLines().Select(x => x switch
        {
            "team1.EngagementDistance=50" => "team1.EngagementDistance=80",
            "team2.EngagementDistance=50" => "team2.EngagementDistance=80",
            "global.DefaultOrder=objective" => "global.DefaultOrder=stop",
            "team2.DefaultOrder=objective" => "team2.DefaultOrder=stop",
            _ => x
        });
        var snapshot = BotBehaviorBridge.ParseSnapshot(lines);
        editor.Reconcile(snapshot);
        Check(team1.Values["AttackPressure"] == "91" && team1.Values["GiveUpSeconds"] == "invalid draft", "automatic read preserves unsent inputs");
        Check(team1.Values["EngagementDistance"] == "80" && editor.Get("all").Values["DefaultOrder"] == "stop", "all clean values are read back");
        Check(snapshot.HasDifferentTeams("EngagementDistance"), "equal team overrides differing from global are visible");
        editor.Get("team2").Values["Marksmanship"] = "20";
        editor.Get("team2").Changed.Add("Marksmanship");
        editor.Reconcile(snapshot, "team1");
        Check(team1.Changed.Count == 0 && team1.Values["GiveUpSeconds"] == "15", "manual read replaces selected scope only");
        Check(editor.Get("team2").Values["Marksmanship"] == "20", "other team draft retained");
        editor.Invalidate();
        Check(editor.Snapshot is null && editor.Get("team2").Changed.Count == 1, "disconnect retains pending drafts and drops confirmation");
        foreach (var scope in new[] { "all", "team1", "team2" })
        {
            editor.Reconcile(snapshot, scope);
            foreach (var definition in BotBehaviorCatalog.All)
                Check(editor.Get(scope).Values[definition.Key] == snapshot.Value(scope, definition.Key), "complete reconciliation " + scope + definition.Key);
        }
        return Task.CompletedTask;
    }

    private static Task BotBehaviorCatalogTests()
    {
        Check(BotBehaviorCatalog.All.Count == 20, "20 bot behavior controls");
        foreach (var d in BotBehaviorCatalog.All)
        {
            Check(d.FromPosition(50) == d.DefaultValue && d.ToPosition(d.DefaultValue) == 50,
                "default midpoint " + d.Key);
            foreach (var p in new[] { 0, 50, 100 })
                Check(d.ToPosition(d.FromPosition(p)) == p, "position roundtrip " + d.Key);
            Check(!d.IsValid("-1") && !d.IsValid("NaN") && !d.IsValid("1e999") && !d.IsValid("0\nall.AttackPressure=0"),
                "invalid values rejected " + d.Key);
        }
        Check(BotBehaviorCatalog.Get("GiveUpSeconds").IsValid("250.25"), "seconds support precise values beyond slider");
        Check(BotBehaviorCatalog.Get("RespawnDelay").FromPosition(100) == "30", "respawn endpoint");
        Check(BotBehaviorCatalog.Get("GiveUpSeconds").FromPosition(100) == "120", "giveup endpoint");
        Check(!BotBehaviorCatalog.Get("Marksmanship").IsValid("50.5"), "integer axes");
        Check(!BotBehaviorCatalog.Get("SquadSpawnChance").IsValid("1.01"), "probability range");
        var snapshot = BotBehaviorBridge.ParseSnapshot(BotSnapshotLines());
        Check(snapshot.Value("all", "AttackPressure") == "50", "global display");
        Check(!snapshot.HasDifferentTeams("AttackPressure"), "equal teams");
        var lines = BotSnapshotLines().ToArray();
        lines[0] = "global.Unknown=50";
        var rejected = false;
        try { BotBehaviorBridge.ParseSnapshot(lines); } catch (InvalidDataException) { rejected = true; }
        Check(rejected, "snapshot rejects unknown keys");
        rejected = false;
        try { BotBehaviorBridge.ParseSnapshot(BotSnapshotLines().Take(59)); } catch (InvalidDataException) { rejected = true; }
        Check(rejected, "snapshot rejects incomplete reply");
        foreach (var d in BotBehaviorCatalog.All)
            Check(LauncherLocalization.HasSource(d.Title) && LauncherLocalization.HasSource(d.Description),
                "bot behavior translations " + d.Key);
        return Task.CompletedTask;
    }

    private static IEnumerable<string> BotSnapshotLines() =>
        from scope in new[] { "global", "team1", "team2" }
        from definition in BotBehaviorCatalog.All
        select scope + "." + definition.Key + "=" + definition.DefaultValue;

    private static async Task BotBehaviorBridgeTests()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotBotBridge-" + Guid.NewGuid().ToString("N"));
        var data = Path.Combine(root, "plugins", "Tonga-Bots", "data");
        Directory.CreateDirectory(data);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            var seen = new List<string>();
            var server = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested && seen.Count < 2)
                {
                    var request = Path.Combine(data, BotBehaviorBridge.RequestFile);
                    if (File.Exists(request))
                    {
                        var raw = await File.ReadAllTextAsync(request);
                        File.Delete(request);
                        seen.Add(raw);
                        var head = raw.Split('\n')[0].Split(' ');
                        var id = head[1];
                        var response = Path.Combine(data, BotBehaviorBridge.ResponseFile);
                        // A stale response and a partially-written matching response must be ignored.
                        BotBehaviorBridge.AtomicWrite(response, "TPV1 " + new string('0', 32) + " ok\n");
                        await Task.Delay(90, stop.Token);
                        BotBehaviorBridge.AtomicWrite(response, "TPV1 " + id + " ok\n");
                        await Task.Delay(90, stop.Token);
                        var values = BotSnapshotLines().Select(x => seen.Count == 2 && x == "team1.AttackPressure=50"
                            ? "team1.AttackPressure=80" : x);
                        BotBehaviorBridge.AtomicWrite(response, "TPV1 " + id + " ok\n" + string.Join("\n", values) + "\n");
                    }
                    await Task.Delay(10, stop.Token);
                }
            }, stop.Token);
            var snapshot = await new BotBehaviorBridge(root).ApplyAsync("team1",
                new Dictionary<string, string> { ["AttackPressure"] = "80" }, stop.Token);
            await server;
            Check(snapshot.Value("team1", "AttackPressure") == "80" && snapshot.HasDifferentTeams("AttackPressure"),
                "acknowledged snapshot");
            Check(seen.Count == 2 && seen[0].Split('\n')[0].EndsWith(" probe") &&
                seen[1].Contains("apply " + seen[0].Split(' ')[1]) && seen[1].Contains("team1.AttackPressure=80"),
                "probe lease then scoped apply");
            Check(!File.Exists(Path.Combine(data, BotBehaviorBridge.RequestFile)), "request consumed");

            var timedOut = false;
            try { await new BotBehaviorBridge(root, TimeSpan.FromMilliseconds(100)).ReadAsync(); }
            catch (TimeoutException) { timedOut = true; }
            Check(timedOut && !File.Exists(Path.Combine(data, BotBehaviorBridge.RequestFile)), "timeout removes pending request");
            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            var wasCanceled = false;
            try { await new BotBehaviorBridge(root).ReadAsync(canceled.Token); }
            catch (OperationCanceledException) { wasCanceled = true; }
            Check(wasCanceled && !File.Exists(Path.Combine(data, BotBehaviorBridge.RequestFile)), "cancel cleans request");

            var invalid = false;
            try { await new BotBehaviorBridge(root).ApplyAsync("all",
                new Dictionary<string, string> { ["Marksmanship"] = "101" }); }
            catch (ArgumentException) { invalid = true; }
            Check(invalid && !File.Exists(Path.Combine(data, BotBehaviorBridge.RequestFile)), "validate before writes");
        }
        finally
        {
            stop.Cancel();
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static Task BotPluginInstallerTests()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotBotInstall-" + Guid.NewGuid().ToString("N"));
        var source = Path.Combine(root, "bundle");
        var instance = Path.Combine(root, "instance");
        var plugins = Path.Combine(instance, "plugins");
        var target = Path.Combine(plugins, "Tonga-Bots");
        try
        {
            Directory.CreateDirectory(instance);
            Directory.CreateDirectory(Path.Combine(source, "Server"));
            Directory.CreateDirectory(Path.Combine(source, "Shared"));
            Directory.CreateDirectory(Path.Combine(source, "Client"));
            WritePluginFixture(source, "require('LauncherBridge').Install(BotManager)",
                "function Commands.SaveBehavior() end", includeIntegration: true);
            var binaryAsset = new byte[] { 0x00, 0x80, 0xff, 0x42 };
            File.WriteAllBytes(Path.Combine(source, "Client", "asset.bin"), binaryAsset);
            var initial = BotPluginInstaller.InspectTarget(instance);
            Check(!initial.PluginsDirectoryExists && !initial.ModListExists && !initial.PluginDirectoryExists,
                "target inspection identifies a fresh game installation");
            var freshInstance = Path.Combine(root, "fresh-instance");
            Directory.CreateDirectory(freshInstance);
            var installedCommit = new string('c', 40);
            var installedSnapshot = new string('d', 64);
            var identity = new BotPluginInstallIdentity(
                installedCommit, installedSnapshot, "GitHub", "0.22.0", DateTimeOffset.UtcNow);
            var freshResult = BotPluginInstaller.Install(source, freshInstance, identity);
            var freshInspection = BotPluginInstaller.InspectTarget(freshInstance);
            Check(freshResult.BackupDirectory is null && freshInspection.PluginsDirectoryExists &&
                freshInspection.ModListExists && freshInspection.BotEnabled &&
                freshInspection.PluginStructureValid && freshInspection.LauncherBridgePresent &&
                Directory.Exists(Path.Combine(freshInstance, "plugins", "Tonga-Bots", "data")),
                "first install creates and enables the plugin directory structure");
            Check(freshInspection.IsInstalled &&
                  freshInspection.InstallIdentity is { UpstreamCommit: var commit, UpstreamSnapshotSha256: var snapshot } &&
                  commit == installedCommit && snapshot == installedSnapshot &&
                  File.Exists(Path.Combine(freshInstance, "plugins", "Tonga-Bots",
                      BotPluginInstaller.InstallationMetadataFileName)),
                "installation records the upstream commit with the plugin");
            File.Delete(Path.Combine(freshInstance, "plugins", "Tonga-Bots",
                BotPluginInstaller.InstallationMetadataFileName));
            Check(BotPluginInstaller.InspectTarget(freshInstance).InstallIdentity is null &&
                  BotPluginInstaller.InspectTarget(freshInstance).IsInstalled,
                "older installations remain valid when no launcher identity exists");
            Check(BotPluginInstaller.InstalledSourceMatchesBundle(freshInstance, source),
                "an older installation matching the bundled source can recover its version");
            var freshTarget = Path.Combine(freshInstance, "plugins", "Tonga-Bots");
            File.AppendAllText(Path.Combine(freshTarget, "Shared", "Config.lua"), "-- custom config\n");
            Check(BotPluginInstaller.InstalledSourceMatchesBundle(freshInstance, source),
                "version matching ignores the preserved Config.lua");
            var freshInit = Path.Combine(freshTarget, "Server", "init.lua");
            var freshInitText = File.ReadAllText(freshInit);
            File.WriteAllText(freshInit, freshInitText.Replace("\n", "\r\n"));
            Check(BotPluginInstaller.InstalledSourceMatchesBundle(freshInstance, source),
                "version matching ignores text line-ending differences");
            File.WriteAllText(Path.Combine(freshTarget, "Server", "Extra.lua"), "-- extra\n");
            Check(!BotPluginInstaller.InstalledSourceMatchesBundle(freshInstance, source),
                "version matching rejects extra source files");
            File.Delete(Path.Combine(freshTarget, "Server", "Extra.lua"));
            File.WriteAllText(freshInit, freshInitText + "\n-- changed\n");
            Check(!BotPluginInstaller.InstalledSourceMatchesBundle(freshInstance, source),
                "version matching rejects changed source");
            Directory.CreateDirectory(Path.Combine(target, "Server"));
            Directory.CreateDirectory(Path.Combine(target, "Shared"));
            Directory.CreateDirectory(Path.Combine(target, "data"));
            File.WriteAllText(Path.Combine(target, "Server", "LauncherBridge.lua"), "--old");
            File.WriteAllText(Path.Combine(target, "Server", "RemovedUpstreamFile.lua"), "--stale");
            File.WriteAllText(Path.Combine(target, "Shared", "Config.lua"), "--custom admins");
            File.WriteAllText(Path.Combine(target, "data", "settings.txt"), "AttackPressure 70\n");
            File.WriteAllText(Path.Combine(plugins, "modlist.txt"), "Other-Mod\r\n# keep comment\r\n");
            var beforeInstall = BotPluginInstaller.InspectTarget(instance);
            Check(beforeInstall.PluginsDirectoryExists && beforeInstall.ModListExists &&
                !beforeInstall.BotEnabled && beforeInstall.PluginDirectoryExists &&
                !beforeInstall.PluginStructureValid && beforeInstall.LauncherBridgePresent,
                "target inspection identifies an old plugin and missing registration");
            var result = BotPluginInstaller.Install(source, instance);
            Check(result.BackupDirectory is not null &&
                File.ReadAllText(Path.Combine(result.BackupDirectory, "Plugin", "Server", "LauncherBridge.lua")) == "--old" &&
                File.ReadAllText(Path.Combine(result.BackupDirectory, "Plugin", "Server", "RemovedUpstreamFile.lua")) == "--stale",
                "backup old plugin source before removing stale files");
            Check(File.ReadAllText(Path.Combine(target, "Shared", "Config.lua")) == "--custom admins" &&
                File.ReadAllText(Path.Combine(target, "data", "settings.txt")) == "AttackPressure 70\n",
                "preserve config and saved settings");
            Check(File.ReadAllText(Path.Combine(target, "Server", "LauncherBridge.lua"))
                .Contains("BotManager.RemoveCount(", StringComparison.Ordinal),
                "replace bridge source");
            Check(!File.Exists(Path.Combine(target, "Server", "RemovedUpstreamFile.lua")),
                "remove stale plugin source files from the active installation");
            Check(File.ReadAllBytes(Path.Combine(target, "Client", "asset.bin")).SequenceEqual(binaryAsset),
                "preserve binary plugin payload files without text conversion");
            var modlist = File.ReadAllText(Path.Combine(plugins, "modlist.txt"));
            Check(modlist.StartsWith("Other-Mod\r\n# keep comment\r\n") &&
                modlist.Contains("Tonga-Bots\n"), "preserve modlist entries");
            var afterInstall = BotPluginInstaller.InspectTarget(instance);
            Check(afterInstall.BotEnabled && afterInstall.PluginStructureValid && afterInstall.LauncherBridgePresent &&
                afterInstall.SupportsCountRemoval,
                "target inspection verifies registered integrated plugin");
            BotPluginInstaller.Install(source, instance);
            Check(File.ReadAllLines(Path.Combine(plugins, "modlist.txt")).Count(x => x == "Tonga-Bots") == 1,
                "idempotent modlist registration");
            Check(!File.ReadAllBytes(Path.Combine(target, "Server", "LauncherBridge.lua")).Take(3)
                .SequenceEqual(new byte[] { 0xef, 0xbb, 0xbf }), "UTF8 without BOM");
        }
        finally { try { Directory.Delete(root, true); } catch { } }

        var invalidRoot = Path.Combine(Path.GetTempPath(), "TongaPilotBadModlist-" + Guid.NewGuid().ToString("N"));
        try
        {
            var invalidPlugins = Path.Combine(invalidRoot, "plugins");
            Directory.CreateDirectory(invalidPlugins);
            File.WriteAllBytes(Path.Combine(invalidPlugins, "modlist.txt"), new byte[] { 0xff, 0xfe, 0x00 });
            var rejected = false;
            try { _ = BotPluginInstaller.InspectTarget(invalidRoot); }
            catch (DecoderFallbackException) { rejected = true; }
            Check(rejected, "target inspection rejects an invalid modlist encoding");
        }
        finally { try { Directory.Delete(invalidRoot, true); } catch { } }
        return Task.CompletedTask;
    }
}
