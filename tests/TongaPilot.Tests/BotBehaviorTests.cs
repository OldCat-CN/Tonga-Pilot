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
        Check(team1.Values["AttackPressure"] == "91" && team1.Values["GiveUpSeconds"] == "invalid draft", "plugin confirmation preserves unsent inputs");
        Check(team1.Values["EngagementDistance"] == "80" && editor.Get("all").Values["DefaultOrder"] == "stop", "confirmed values reconcile clean drafts");
        Check(snapshot.HasDifferentTeams("EngagementDistance"), "equal team overrides differing from global are visible");
        Check(!snapshot.TeamsDiffer("EngagementDistance"), "equal team overrides are not an inconsistent pair");
        editor.Get("team2").Values["Marksmanship"] = "20";
        editor.Get("team2").Changed.Add("Marksmanship");
        editor.Reconcile(snapshot, "team1");
        Check(team1.Changed.Count == 0 && team1.Values["GiveUpSeconds"] == "15", "scoped confirmation replaces selected scope only");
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
        Check(BotBehaviorCatalog.ScopeTitle("team1") == "队伍 1" &&
              BotBehaviorCatalog.ScopeTitle("team2") == "队伍 2",
            "bot behavior team scopes must use stable team numbers");
        foreach (var d in BotBehaviorCatalog.All)
        {
            Check(d.FromPosition(50) == d.DefaultValue && d.ToPosition(d.DefaultValue) == 50,
                "default midpoint " + d.Key);
            foreach (var p in new[] { 0, 50, 100 })
                Check(d.ToPosition(d.FromPosition(p)) == p, "position roundtrip " + d.Key);
            Check(!d.IsValid("-1") && !d.IsValid("NaN") && !d.IsValid("1e999") && !d.IsValid("0\nall.AttackPressure=0"),
                "invalid values rejected " + d.Key);
            Check(d.GetParameterDetails(d.DefaultValue).Count >= 3,
                "bottom-level parameter details " + d.Key);
            foreach (var detail in d.GetParameterDetails(d.DefaultValue))
            {
                Check(LauncherLocalization.HasSource(detail.Label),
                    "bottom-level parameter translation " + d.Key + "/" + detail.Label);
                Check(!ContainsCjk(detail.ValueText) || LauncherLocalization.HasSource(detail.ValueText),
                    "bottom-level value translation " + d.Key + "/" + detail.ValueText);
                Check(!ContainsCjk(detail.RangeText) || LauncherLocalization.HasSource(detail.RangeText),
                    "bottom-level range translation " + d.Key + "/" + detail.RangeText);
            }
        }
        Check(BotBehaviorCatalog.Get("GiveUpSeconds").IsValid("250.25"), "seconds support precise values beyond slider");
        Check(BotBehaviorCatalog.Get("RespawnDelay").FromPosition(100) == "30", "respawn endpoint");
        Check(BotBehaviorCatalog.Get("GiveUpSeconds").FromPosition(100) == "120", "giveup endpoint");
        Check(!BotBehaviorCatalog.Get("Marksmanship").IsValid("50.5"), "integer axes");
        Check(!BotBehaviorCatalog.Get("SquadSpawnChance").IsValid("1.01"), "probability range");
        var snapshot = BotBehaviorBridge.ParseSnapshot(BotSnapshotLines());
        Check(snapshot.Value("all", "AttackPressure") == "50", "global display");
        Check(!snapshot.HasDifferentTeams("AttackPressure"), "equal teams");
        Check(!snapshot.TeamsDiffer("AttackPressure"), "equal effective teams");
        var equivalentLines = BotSnapshotLines().ToArray();
        equivalentLines = equivalentLines.Select(x => x switch
        {
            "team1.RespawnDelay=1" => "team1.RespawnDelay=1.0",
            "team2.SquadSpawnChance=0.5" => "team2.SquadSpawnChance=0.50",
            _ => x
        }).ToArray();
        var equivalentSnapshot = BotBehaviorBridge.ParseSnapshot(equivalentLines);
        Check(!equivalentSnapshot.TeamsDiffer("RespawnDelay") && !equivalentSnapshot.TeamsDiffer("SquadSpawnChance"),
            "team comparison uses numeric equivalence");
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
        foreach (var d in BotBehaviorCatalog.All)
        {
            Check(!string.IsNullOrWhiteSpace(d.EffectUp) && LauncherLocalization.HasSource(d.EffectUp),
                "bot behavior upward effect translation " + d.Key);
            if (d.Key != "DefaultOrder")
                Check(!string.IsNullOrWhiteSpace(d.EffectDown) && LauncherLocalization.HasSource(d.EffectDown),
                    "bot behavior downward effect translation " + d.Key);
            Check(LauncherLocalization.HasSource(d.GetEffectSource(d.DefaultValue, d.DefaultValue)),
                "bot behavior default effect translation " + d.Key);
            if (d.Key != "DefaultOrder")
            {
                Check(d.GetEffectSource(d.DefaultValue, d.FromPosition(60)) == d.EffectUp,
                    "bot behavior upward effect selection " + d.Key);
                Check(d.GetEffectSource(d.DefaultValue, d.FromPosition(40)) == d.EffectDown,
                    "bot behavior downward effect selection " + d.Key);
            }
        }
        Check(LauncherLocalization.HasSource(BotBehaviorCatalog.Get("DefaultOrder").GetEffectSource("objective", "roam")),
            "default order roam effect translation");
        Check(LauncherLocalization.HasSource(BotBehaviorCatalog.Get("DefaultOrder").GetEffectSource("objective", "stop")),
            "default order stop effect translation");
        foreach (var value in new[] { "objective", "stop", "roam" })
            Check(LauncherLocalization.HasSource(BotBehaviorCatalog.Get("DefaultOrder").DisplayCompact(value)),
                "compact order value translation " + value);
        Check(BotBehaviorCatalog.Get("RespawnDelay").ValuesEquivalent("1", "1.0"),
            "seconds equivalence uses numeric value");
        Check(BotBehaviorCatalog.Get("SquadSpawnChance").ValuesEquivalent("0.5", "0.50"),
            "probability equivalence uses numeric value");
        Check(!BotBehaviorCatalog.Get("Marksmanship").ValuesEquivalent("50", "51"),
            "different control values remain pending");
        return Task.CompletedTask;
    }

    private static bool ContainsCjk(string value) => value.Any(ch => ch is >= '\u4e00' and <= '\u9fff');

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
            Check(snapshot.TeamsDiffer("AttackPressure"), "a one-team override creates an inconsistent pair");
            Check(seen.Count == 2 && seen[0].Split('\n')[0].EndsWith(" probe") &&
                seen[1].Contains("apply " + seen[0].Split(' ')[1]) && seen[1].Contains("team1.AttackPressure=80"),
                "probe lease then scoped apply");
            Check(!File.Exists(Path.Combine(data, BotBehaviorBridge.RequestFile)), "request consumed");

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
            WriteFile(source, "data/settings.txt", "AttackPressure 50\n");
            WriteFile(source, "data/routes.txt", "route-alpha\n");
            WriteFile(source, "docs/installation.md", "full archive\n");
            WriteFile(source, "Tests/fixture.txt", "test payload\n");
            WriteFile(source, "LICENSE", "license payload\n");
            var behaviorOnly = Path.Combine(root, "behavior-only");
            WriteFile(behaviorOnly, "Server/Behavior.lua", "return {}\n");
            WriteFile(behaviorOnly, "Server/LauncherBridge.lua", "return {}\n");
            Check(!BotPluginInstaller.SupportsBehaviorControl(behaviorOnly) &&
                  !BotPluginInstaller.SupportsCountRemoval(behaviorOnly),
                "an unpaired behavior placeholder is not treated as a launcher interface");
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
                installedCommit, installedSnapshot, "GitHub", "0.22.0", DateTimeOffset.UtcNow, "dev/bot-branch");
            var freshResult = BotPluginInstaller.Install(source, freshInstance, identity);
            var freshInspection = BotPluginInstaller.InspectTarget(freshInstance);
            Check(freshResult.BackupDirectory is null && freshInspection.PluginsDirectoryExists &&
                freshInspection.ModListExists && freshInspection.BotEnabled &&
                freshInspection.PluginStructureValid && freshInspection.LauncherBridgePresent &&
                Directory.Exists(Path.Combine(freshInstance, "plugins", "Tonga-Bots", "data")),
                "first install creates and enables the plugin directory structure");
            Check(File.ReadAllText(Path.Combine(freshInstance, "plugins", "Tonga-Bots", "data", "settings.txt")) ==
                      "AttackPressure 50\n" &&
                  File.Exists(Path.Combine(freshInstance, "plugins", "Tonga-Bots", "data", "routes.txt")) &&
                  File.Exists(Path.Combine(freshInstance, "plugins", "Tonga-Bots", "docs", "installation.md")) &&
                  File.Exists(Path.Combine(freshInstance, "plugins", "Tonga-Bots", "Tests", "fixture.txt")) &&
                  File.Exists(Path.Combine(freshInstance, "plugins", "Tonga-Bots", "LICENSE")),
                "first install deploys every file from the plugin source tree");
            Check(freshInspection.IsInstalled &&
                  freshInspection.InstallIdentity is
                  {
                      UpstreamCommit: var commit,
                      UpstreamSnapshotSha256: var snapshot,
                      UpstreamBranch: var branch
                  } &&
                  commit == installedCommit && snapshot == installedSnapshot && branch == "dev/bot-branch" &&
                  File.Exists(Path.Combine(freshInstance, "plugins", "Tonga-Bots",
                      BotPluginInstaller.InstallationMetadataFileName)),
                "installation records the upstream commit and branch with the plugin");
            File.Delete(Path.Combine(freshInstance, "plugins", "Tonga-Bots",
                BotPluginInstaller.InstallationMetadataFileName));
            Check(BotPluginInstaller.InspectTarget(freshInstance).InstallIdentity is null &&
                  BotPluginInstaller.InspectTarget(freshInstance).IsInstalled,
                "older installations remain valid when no launcher identity exists");
            Directory.CreateDirectory(Path.Combine(target, "Server"));
            Directory.CreateDirectory(Path.Combine(target, "Shared"));
            Directory.CreateDirectory(Path.Combine(target, "data"));
            File.WriteAllText(Path.Combine(target, "Server", "LauncherBridge.lua"), "--old");
            File.WriteAllText(Path.Combine(target, "Server", "RemovedUpstreamFile.lua"), "--stale");
            File.WriteAllText(Path.Combine(target, "Shared", "Config.lua"), "--custom admins");
            File.WriteAllText(Path.Combine(target, "data", "settings.txt"), "AttackPressure 70\n");
            File.WriteAllText(Path.Combine(target, "data", "RemovedRemoteFile.txt"), "--stale data");
            File.WriteAllText(Path.Combine(plugins, "modlist.txt"), "Other-Mod\r\n# keep comment\r\n");
            var beforeInstall = BotPluginInstaller.InspectTarget(instance);
            Check(beforeInstall.PluginsDirectoryExists && beforeInstall.ModListExists &&
                !beforeInstall.BotEnabled && beforeInstall.PluginDirectoryExists &&
                !beforeInstall.PluginStructureValid && beforeInstall.LauncherBridgePresent,
                "target inspection identifies an old plugin and missing registration");
            var result = BotPluginInstaller.Install(source, instance);
            Check(result.BackupDirectory is not null &&
                File.ReadAllText(Path.Combine(result.BackupDirectory, "Plugin", "Server", "LauncherBridge.lua")) == "--old" &&
                 File.ReadAllText(Path.Combine(result.BackupDirectory, "Plugin", "Server", "RemovedUpstreamFile.lua")) == "--stale" &&
                 File.ReadAllText(Path.Combine(result.BackupDirectory, "Plugin", "Shared", "Config.lua")) == "--custom admins" &&
                 File.ReadAllText(Path.Combine(result.BackupDirectory, "Plugin", "data", "settings.txt")) == "AttackPressure 70\n",
                "backup old plugin source before removing stale files");
            Check(File.ReadAllText(Path.Combine(target, "Shared", "Config.lua")) == "return { MaxBots = 64 }\n" &&
                 File.ReadAllText(Path.Combine(target, "data", "settings.txt")) == "AttackPressure 50\n" &&
                 File.Exists(Path.Combine(target, "data", "routes.txt")) &&
                 File.Exists(Path.Combine(target, "docs", "installation.md")) &&
                 File.Exists(Path.Combine(target, "Tests", "fixture.txt")) &&
                 File.Exists(Path.Combine(target, "LICENSE")),
                 "replace the active plugin with every source file");
            Check(File.ReadAllText(Path.Combine(target, "Server", "LauncherBridge.lua"))
                .Contains("BotManager.RemoveCount(", StringComparison.Ordinal),
                "replace bridge source");
            Check(!File.Exists(Path.Combine(target, "Server", "RemovedUpstreamFile.lua")),
                "remove stale plugin source files from the active installation");
            Check(!File.Exists(Path.Combine(target, "data", "RemovedRemoteFile.txt")),
                 "remove stale files from the active plugin data tree");
            Check(File.ReadAllBytes(Path.Combine(target, "Client", "asset.bin")).SequenceEqual(binaryAsset),
                "preserve binary plugin payload files without text conversion");
            var modlist = File.ReadAllText(Path.Combine(plugins, "modlist.txt"));
            Check(modlist.StartsWith("Other-Mod\r\n# keep comment\r\n") &&
                modlist.Contains("Tonga-Bots\n"), "preserve modlist entries");
            var afterInstall = BotPluginInstaller.InspectTarget(instance);
            Check(afterInstall.BotEnabled && afterInstall.PluginStructureValid && afterInstall.LauncherBridgePresent &&
                afterInstall.SupportsCountRemoval,
                "target inspection verifies registered integrated plugin");
            Check(afterInstall.Compatibility.Missing.Contains(BotPluginCapability.BotManagement) &&
                  afterInstall.Compatibility.Missing.Contains(BotPluginCapability.ServerRules) &&
                  afterInstall.Compatibility.Supported.Contains(BotPluginCapability.BehaviorControl),
                "legacy source markers report unavailable protocol capabilities");
            BotPluginInstaller.Install(source, instance);
            Check(File.ReadAllLines(Path.Combine(plugins, "modlist.txt")).Count(x => x == "Tonga-Bots") == 1,
                "idempotent modlist registration");
            Check(!File.ReadAllBytes(Path.Combine(target, "Server", "LauncherBridge.lua")).Take(3)
                .SequenceEqual(new byte[] { 0xef, 0xbb, 0xbf }), "UTF8 without BOM");
        }
        finally { try { Directory.Delete(root, true); } catch { } }

        var partialRoot = Path.Combine(Path.GetTempPath(), "TongaPilotPartialBot-" + Guid.NewGuid().ToString("N"));
        try
        {
            var partialSource = Path.Combine(partialRoot, "bundle");
            var partialInstance = Path.Combine(partialRoot, "instance");
            WriteFile(partialSource, "plugin.json", "{\"Name\":\"Tonga-Bots\"}\n");
            WriteFile(partialSource, "Server/init.lua", "-- legacy plugin without TPBP capabilities\n");
            Directory.CreateDirectory(partialInstance);
            var partialInstall = BotPluginInstaller.Install(partialSource, partialInstance);
            var partialInspection = BotPluginInstaller.InspectTarget(partialInstance);
            Check(partialInstall.BackupDirectory is null && partialInspection.IsInstalled &&
                  partialInspection.Compatibility.Missing.Contains(BotPluginCapability.ServerRules) &&
                  partialInspection.Compatibility.Missing.Contains(BotPluginCapability.BotManagement) &&
                  partialInspection.Compatibility.Missing.Contains(BotPluginCapability.BehaviorControl) &&
                  !partialInspection.Compatibility.HasProtocolDescriptor,
                "a plugin missing TPBP capabilities is still installed with a compatibility report");

            WriteFile(partialSource, "Server/ServerRules.lua",
                "function ServerRules.Reset() end\nfunction ServerRules.Get() end\n" +
                "function ServerRules.KitAllowed() end\nfunction ServerRules.WeaponAllowed() end\n" +
                "Settings.Get SyncedBFSettings ResourceManager:SearchForDataContainer " +
                "CustomGamesWeaponSettingsAsset\n");
            WriteFile(partialSource, "Server/Loadout.lua", "require('ServerRules')\nServerRules.WeaponAllowed()\n");
            WriteFile(partialSource, "Server/BotSpawner.lua",
                "require('ServerRules')\nfunction BotSpawner.OnLevelLoaded() end\n" +
                "ServerRules.Reset()\nServerRules.Get()\nServerRules.KitAllowed()\n");
            WriteFile(partialSource, "Server/init.lua",
                "Events:Subscribe(\"Level:Loaded\")\n" +
                "BotSpawner.OnLevelLoaded()\n" +
                "Events:Subscribe(\"Server:RoundReset\")\n" +
                "require('ServerRules').Reset()\n");
            WriteFile(partialSource, BotPluginInstaller.ProtocolDescriptorFileName,
                "{\"protocol\":\"TPBP\",\"version\":\"1.0\",\"capabilities\":[\"server-rules\"]}\n");
            var declared = BotPluginInstaller.InspectCompatibility(partialSource);
            Check(declared.HasProtocolDescriptor && declared.ProtocolDescriptorValid &&
                  declared.Supported.Contains(BotPluginCapability.ServerRules) &&
                  declared.Missing.Contains(BotPluginCapability.BotManagement),
                "a TPBP descriptor identifies declared capabilities without blocking installation");

            var managementOnly = Path.Combine(partialRoot, "management-only");
            WriteFile(managementOnly, "plugin.json", "{\"Name\":\"Tonga-Bots\"}\n");
            WriteFile(managementOnly, "Server/init.lua", "require('LauncherBridge').Install(BotManager)\n");
            WriteFile(managementOnly, "Server/LauncherBridge.lua",
                "tpv-request.txt tpv-response.txt\nfunction Bridge.Update() end\n" +
                "function applyBotControl() end\nlines[2] == \"list\"\n" +
                "BotManager.GetBots() QueueManualAdd RemoveById RemoveCount respond()\n");
            WriteFile(managementOnly, "Server/BotManager.lua",
                "function BotManager.GetBots() end\nfunction BotManager.QueueManualAdd() end\n" +
                "function BotManager.RemoveById() end\nfunction BotManager.RemoveCount() end\n");
            WriteFile(managementOnly, BotPluginInstaller.ProtocolDescriptorFileName,
                "{\"protocol\":\"TPBP\",\"version\":\"1.0\",\"capabilities\":[\"bot-management\"]}\n");
            var managementReport = BotPluginInstaller.InspectCompatibility(managementOnly);
            Check(managementReport.Supported.Contains(BotPluginCapability.BotManagement) &&
                  managementReport.Missing.Contains(BotPluginCapability.BehaviorControl) &&
                  !BotPluginInstaller.SupportsBehaviorControl(managementOnly),
                "Bot management remains usable when optional behavior control is absent");

            WriteFile(partialSource, "Server/init.lua",
                "require('LauncherBridge').Install(BotManager)\n" +
                "Events:Subscribe(\"Level:Loaded\")\n" +
                "BotSpawner.OnLevelLoaded()\n" +
                "Events:Subscribe(\"Server:RoundReset\")\n" +
                "require('ServerRules').Reset()\n");
            WriteFile(partialSource, "Server/Behavior.lua", BehaviorFixtureText());
            WriteFile(partialSource, "Server/LauncherBridge.lua",
                "local Behavior = require('Behavior')\nlocal requestFile, responseFile = " +
                "\"tpv-request.txt\", \"tpv-response.txt\"\n" +
                "function snapshot() return \"global.AttackPressure=50\" end\n" +
                "function Bridge.Update() end\nBehavior.Set()\nBehavior.Refresh()\n" +
                "Commands.SaveBehavior() Commands.BeginLauncherSession() respond() global. team\n" +
                "function applyBotControl() end\nlines[2] == \"list\"\n" +
                "BotManager.GetBots() QueueManualAdd RemoveById RemoveCount\n");
            WriteFile(partialSource, "Server/BotManager.lua",
                "function BotManager.GetBots() end\nfunction BotManager.QueueManualAdd() end\n" +
                "function BotManager.RemoveById() end\nfunction BotManager.RemoveCount() end\n");
            WriteFile(partialSource, "Server/Commands.lua",
                "function Commands.BeginLauncherSession() end\ntpv-launch-session.txt\n");
            WriteFile(partialSource, BotPluginInstaller.ProtocolDescriptorFileName,
                "{\"protocol\":\"TPBP\",\"version\":\"1.0\",\"capabilities\":[\"server-rules\",\"bot-management\",\"behavior-control\"]}\n");
            var complete = BotPluginInstaller.InspectCompatibility(partialSource);
            Check(BotPluginInstaller.SupportsBotManagement(partialSource) &&
                  complete.Supported.SetEquals(Enum.GetValues<BotPluginCapability>()) &&
                  complete.Missing.Count == 0,
                "the three launcher interfaces are paired by their bridge markers");
        }
        finally { try { Directory.Delete(partialRoot, true); } catch { } }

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
