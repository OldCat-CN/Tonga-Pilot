using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static Task ThreeWayBotMergeTests()
    {
        var merged = ThreeWayTextMerge.Merge(
            "one\ntwo\nthree\nfour\n",
            "ONE\ntwo\nthree\nfour\n",
            "one\ntwo\nTHREE\nfour\n");
        Check(merged == "ONE\ntwo\nTHREE\nfour\n", "nonoverlapping plugin changes merge");
        var conflicted = false;
        try
        {
            _ = ThreeWayTextMerge.Merge("one\ntwo\n", "local\ntwo\n", "upstream\ntwo\n");
        }
        catch (InvalidOperationException) { conflicted = true; }
        Check(conflicted, "overlapping plugin changes stop the update");
        Check(ThreeWayTextMerge.Merge("one\ntwo", "one\ntwo", "one\nTWO") == "one\nTWO",
            "upstream-only edit applies");
        return Task.CompletedTask;
    }

    private static async Task BotControlBridgeTests()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotBotControl-" + Guid.NewGuid().ToString("N"));
        var data = Path.Combine(root, "plugins", "Tonga-Bots", "data");
        Directory.CreateDirectory(data);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            var requests = new List<string>();
            var server = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested && requests.Count < 16)
                {
                    var request = Path.Combine(data, BotBehaviorBridge.RequestFile);
                    if (!File.Exists(request))
                    {
                        await Task.Delay(10, stop.Token);
                        continue;
                    }

                    var raw = await File.ReadAllTextAsync(request, stop.Token);
                    File.Delete(request);
                    requests.Add(raw);
                    var header = raw.Split('\n')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    var id = header[1];
                    var response = Path.Combine(data, BotBehaviorBridge.ResponseFile);
                    if (header[2] == "probe")
                    {
                        BotBehaviorBridge.AtomicWrite(response,
                            "TPV1 " + id + " ok\n" + string.Join("\n", BotSnapshotLines()) + "\n");
                    }
                    else
                    {
                        var payload = raw.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).FirstOrDefault();
                        var result = payload switch
                        {
                            "list" => "bot|17|1|" + Convert.ToHexString(Encoding.UTF8.GetBytes("Bot Alpha")).ToLowerInvariant() + "\n",
                            "add 2 2" => "added=2\n",
                            "remove 17" => "removed=1\n",
                            "remove 2 1" => "removed=2|2|0\n",
                            "remove 3 0" => "removed=1|0|1\n",
                            "remove 32 2" => "removed=0|0|0\n",
                            "remove 1 2" => "removed=1|1|0\n",
                            "remove 4 0" => "removed=4|1|2\n",
                            _ => ""
                        };
                        if (payload == "remove 2 1")
                        {
                            BotBehaviorBridge.AtomicWrite(response, "TPV1 " + id + " ok\n");
                            await Task.Delay(150, stop.Token);
                        }
                        BotBehaviorBridge.AtomicWrite(response, "TPV1 " + id + " ok\n" + result);
                    }
                }
            }, stop.Token);

            var bridge = new BotBehaviorBridge(root);
            var rejected = false;
            try { await bridge.AddBotsAsync(33, 0, stop.Token); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected, "bot additions validate count before sending");

            var bots = await bridge.ListBotsAsync(stop.Token);
            Check(bots.Count == 1 && bots[0] == new BotControlBot(17, 1, "Bot Alpha"), "bot list response parses UTF-8 names");
            Check(await bridge.AddBotsAsync(2, 2, stop.Token) == 2, "bot add response parses count");
            await bridge.RemoveBotAsync(17, stop.Token);
            Check(await bridge.RemoveBotsAsync(2, 1, stop.Token) == new BotControlRemoval(2, 2, 0),
                "bot removal result parses the requested team's count");
            Check(await bridge.RemoveBotsAsync(3, 0, stop.Token) == new BotControlRemoval(1, 0, 1),
                "balanced bot removal accepts a partial result");
            Check(await bridge.RemoveBotsAsync(32, 2, stop.Token) == new BotControlRemoval(0, 0, 0),
                "empty Axis roster returns zero");
            foreach (var (count, team) in new[] { (1, 2), (4, 0) })
            {
                rejected = false;
                try { await bridge.RemoveBotsAsync(count, team, stop.Token); }
                catch (InvalidDataException) { rejected = true; }
                Check(rejected, "reject cross-team or inconsistent removal results");
            }
            rejected = false;
            try { await bridge.RemoveBotsAsync(33, 0, stop.Token); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected, "bot removals validate count before sending");
            await server;
            Check(requests.Count == 16 && requests.Count(x => x.Contains(" bots ", StringComparison.Ordinal)) == 8,
                "bot control uses a fresh probe lease per operation");
        }
        finally
        {
            stop.Cancel();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static async Task BotPluginUpdaterTests()
    {
        await RunBotPluginUpdateScenario(conflict: false, maliciousArchive: false);
        await RunBotPluginUpdateScenario(conflict: false, maliciousArchive: false, githubUnavailable: true);
        await RunBotPluginUpdateScenario(conflict: false, maliciousArchive: false, upstreamUnchanged: true);
        await RunBotPluginUpdateScenario(conflict: true, maliciousArchive: false);
        await RunBotPluginUpdateScenario(conflict: false, maliciousArchive: true);
        await RunBotPluginUpdateScenario(conflict: false, maliciousArchive: false, refsUnavailable: true);
    }

    private static async Task RunBotPluginUpdateScenario(bool conflict, bool maliciousArchive,
        bool githubUnavailable = false, bool upstreamUnchanged = false, bool refsUnavailable = false)
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotBotUpdate-" + Guid.NewGuid().ToString("N"));
        var botsRoot = Path.Combine(root, "bots");
        var bundle = Path.Combine(botsRoot, "Tonga-Bots");
        var baseline = Path.Combine(botsRoot, "Tonga-Bots-base");
        var baseCommit = new string('a', 40);
        var latestCommit = new string('b', 40);
        Directory.CreateDirectory(bundle);
        Directory.CreateDirectory(baseline);
        try
        {
            var baseInit = "-- upstream v1\nlocal ready = true\n";
            var currentInit = conflict
                ? "-- local changed first line\nlocal ready = true\nrequire('LauncherBridge').Install(BotManager)\n"
                : baseInit + "require('LauncherBridge').Install(BotManager)\n";
            var upstreamInit = conflict
                ? "-- upstream changed first line\nlocal ready = true\n"
                : upstreamUnchanged ? baseInit : "-- upstream v2\nlocal ready = true\n";
            WritePluginFixture(baseline, baseInit,
                "function run() end\nreturn Commands\n", includeIntegration: false);
            WritePluginFixture(bundle, currentInit,
                "function run() end\nfunction Commands.SaveBehavior() end\nreturn Commands\n", includeIntegration: true);
            WriteFile(bundle, "tests/keep.txt", "retained");
            File.WriteAllText(Path.Combine(botsRoot, "upstream-base.json"),
                "{\"repository\":\"https://github.com/MarneBF/Tonga-Bots\",\"branch\":\"main\",\"commit\":\"" + baseCommit + "\"}\n");

            var archiveFiles = new Dictionary<string, string>
            {
                ["plugin.json"] = "{\"Name\":\"Tonga-Bots\"}\n",
                ["README.md"] = upstreamUnchanged ? "# Bot plugin\n" : "# Updated upstream\n",
                ["Server/init.lua"] = upstreamInit,
                ["Server/Commands.lua"] = upstreamUnchanged
                    ? "function run() end\nreturn Commands\n"
                    : "function runLatest() end\nreturn Commands\n",
                ["Shared/Config.lua"] = "return { MaxBots = 64 }\n"
            };
            if (!upstreamUnchanged)
                archiveFiles["Server/Latest.lua"] = "return true\n";
            var zip = CreateBotSourceZip(archiveFiles, maliciousArchive);
            var cnbZip = CreateBotSourceZip(archiveFiles, maliciousArchive, wrapped: false);
            var requests = new List<string>();
            using var client = new HttpClient(new BotArchiveHandler(
                zip, cnbZip, githubUnavailable, requests, latestCommit, refsUnavailable));
            var updater = new BotPluginUpdater(client);
            var rejected = false;
            BotPluginUpdateResult? result = null;
            var progress = new ProgressRecorder();
            BotPluginUpdateCheck? check = null;
            if (!refsUnavailable)
            {
                check = await updater.CheckForUpdateAsync();
                Check(check.Commit == latestCommit &&
                      check.Source == (githubUnavailable ? "CNB" : "GitHub"),
                    "updater resolves the main commit without downloading an archive");
                Check(requests.All(x => !x.Contains(".zip", StringComparison.OrdinalIgnoreCase)),
                    "update check does not download the plugin archive");
            }
            try { result = await updater.UpdateBundledAsync(bundle, check, progress); }
            catch (BotPluginMergeConflictException) { rejected = true; }
            catch (IOException) when (maliciousArchive) { rejected = true; }

            Check(requests.All(x => !x.Contains("api.github.com", StringComparison.OrdinalIgnoreCase)),
                "updater avoids GitHub REST API requests");
            if (refsUnavailable)
                Check(requests.Any(x => x.EndsWith(
                          "https://github.com/MarneBF/Tonga-Bots/archive/refs/heads/main.zip",
                          StringComparison.Ordinal)) &&
                      result is { Commit: null, Changed: true },
                    "ref discovery failure falls back to a branch archive without inventing a commit");
            else if (conflict)
            {
                Check(requests.Any(x => x.Contains(latestCommit, StringComparison.Ordinal)),
                    "updater downloads the commit resolved by the update check");
            }
            else
            {
                Check(requests.Any(x => x.EndsWith(
                          (githubUnavailable
                              ? "https://cnb.cool/dm_tomhe/Tonga-Bots/-/git/archive/"
                              : "https://github.com/MarneBF/Tonga-Bots/archive/") +
                          latestCommit + ".zip", StringComparison.Ordinal)),
                    "updater downloads a commit-pinned archive from the checked source");
            }

            if (conflict || maliciousArchive)
            {
                Check(rejected, conflict ? "updater rejects integration conflicts" : "updater rejects archive traversal");
                Check(File.ReadAllText(Path.Combine(bundle, "Server", "init.lua")) == currentInit,
                    "failed update leaves current plugin untouched");
                Check(File.ReadAllText(Path.Combine(botsRoot, "upstream-base.json")).Contains(baseCommit, StringComparison.Ordinal),
                    "failed update leaves baseline unchanged");
                return;
            }

            if (upstreamUnchanged)
            {
                Check(result is { Changed: false, UpdatedFiles: 0, Commit: not null } && result.Source == "GitHub" &&
                      string.Equals(result.Commit, latestCommit, StringComparison.Ordinal),
                    "identical branch archive is detected by its source snapshot");
                Check(File.ReadAllText(Path.Combine(bundle, "Server", "init.lua")) == currentInit,
                    "unchanged upstream archive leaves integrated source intact");
                Check(File.ReadAllText(Path.Combine(botsRoot, "upstream-base.json"))
                          .Contains(latestCommit, StringComparison.Ordinal),
                    "unchanged archive still records the resolved commit");
                Check(progress.Events.Any(x => x.Stage == BotPluginUpdateStage.Downloading &&
                                               x.BytesReceived == zip.Length &&
                                               x.Source == "GitHub"),
                    "download reports real archive progress");
                return;
            }

            Check(result is { Changed: true, Snapshot.Length: 64 } &&
                result.Source == (githubUnavailable ? "CNB" : "GitHub"),
                "updater records a source snapshot and archive source");
            if (githubUnavailable)
                Check(requests.Any(x => x.StartsWith(
                          "https://cnb.cool/dm_tomhe/Tonga-Bots/-/git/archive/" + latestCommit,
                          StringComparison.Ordinal)),
                    "updater falls back to CNB after GitHub fails");
            else if (!refsUnavailable)
                Check(result is { Commit: not null } &&
                      string.Equals(result.Commit, latestCommit, StringComparison.Ordinal),
                    "successful update reports the resolved commit");
            Check(progress.Events.Any(x => x.Stage == BotPluginUpdateStage.Verifying) &&
                  progress.Events.Any(x => x.Stage == BotPluginUpdateStage.Merging),
                "update reports verification and merge stages");
            var mergedInit = File.ReadAllText(Path.Combine(bundle, "Server", "init.lua"));
            Check(mergedInit.Contains("upstream v2", StringComparison.Ordinal) &&
                  mergedInit.Contains("LauncherBridge", StringComparison.Ordinal), "updater merges upstream and launcher hook");
            Check(File.ReadAllText(Path.Combine(bundle, "Server", "Commands.lua")).Contains("SaveBehavior", StringComparison.Ordinal) &&
                  File.Exists(Path.Combine(bundle, "Server", "Latest.lua")), "updater keeps integration and adds upstream files");
            Check(File.ReadAllText(Path.Combine(bundle, "tests", "keep.txt")) == "retained", "updater retains local Lua tests");
            Check(File.ReadAllText(Path.Combine(baseline, "Server", "init.lua")) == upstreamInit,
                "updater advances its pristine merge baseline");
            var updatedMetadata = File.ReadAllText(Path.Combine(botsRoot, "upstream-base.json"));
            Check(updatedMetadata.Contains("snapshotSha256", StringComparison.Ordinal) &&
                  (refsUnavailable
                      ? !updatedMetadata.Contains("\"commit\"", StringComparison.Ordinal)
                      : updatedMetadata.Contains(latestCommit, StringComparison.Ordinal)),
                "updater records the verified commit with its source snapshot");
            var bundledIdentity = BotPluginUpdater.ReadBundledIdentity(bundle, "0.22.0");
            Check(bundledIdentity is { LauncherVersion: "0.22.0" } &&
                  (refsUnavailable
                      ? bundledIdentity.UpstreamCommit is null && bundledIdentity.UpstreamSnapshotSha256 is not null
                      : string.Equals(bundledIdentity.UpstreamCommit, latestCommit, StringComparison.Ordinal)),
                "bundled identity exposes the verified commit for installed metadata");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static async Task BotPluginRepositoryTests()
    {
        Check(BotPluginRepository.TryParse("MarneBF/Tonga-Bots", out var shorthand) &&
              shorthand is { Url: BotPluginRepository.DefaultUrl, IsOfficial: true, Name: "GitHub" },
            "GitHub repository shorthand resolves to the official repository");
        Check(BotPluginRepository.TryParse(
                  "https://github.com/TestFork/Tonga-Bots.git/", out var github) &&
              github is { Url: "https://github.com/TestFork/Tonga-Bots", IsOfficial: false },
            "GitHub HTTPS repositories normalize to a canonical address");
        Check(BotPluginRepository.TryParse(
                  "https://cnb.cool/team/sub/Tonga-Bots/", out var cnb) &&
              github is not null && cnb is not null &&
              cnb is { Url: "https://cnb.cool/team/sub/Tonga-Bots", Name: "CNB" } &&
              github.ArchiveUrl("abc") == "https://github.com/TestFork/Tonga-Bots/archive/abc.zip" &&
              github.ArchiveUrl(null) == "https://github.com/TestFork/Tonga-Bots/archive/refs/heads/main.zip" &&
              cnb.ArchiveUrl("abc") == "https://cnb.cool/team/sub/Tonga-Bots/-/git/archive/abc.zip" &&
              cnb.ArchiveUrl(null) == "https://cnb.cool/team/sub/Tonga-Bots/-/git/archive/refs/heads/main.zip",
            "CNB HTTPS repositories support nested groups and source-specific archive URLs");
        Check(!BotPluginRepository.TryParse("http://github.com/TestFork/Tonga-Bots", out _) &&
              !BotPluginRepository.TryParse("https://github.com/TestFork/Tonga-Bots/tree/main", out _) &&
              !BotPluginRepository.TryParse("https://gitlab.com/TestFork/Tonga-Bots", out _) &&
              !BotPluginRepository.TryParse("https://github.com/TestFork/Tonga-Bots?tab=readme", out _) &&
              !BotPluginRepository.TryParse("https://user@github.com/TestFork/Tonga-Bots", out _) &&
              !BotPluginRepository.TryParse(" ", out _),
            "unsupported repository addresses are rejected");

        const string commit = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee";
        var requests = new List<string>();
        using (var client = new HttpClient(new RepositoryRefHandler(commit, requests)))
        {
            var updater = new BotPluginUpdater(client,
                repositoryUrl: "https://github.com/TestFork/Tonga-Bots");
            var check = await updater.CheckForUpdateAsync();
            Check(check.Commit == commit && check.Source == "GitHub" &&
                  requests.Count == 1 &&
                  requests[0] == "https://github.com/TestFork/Tonga-Bots.git/info/refs?service=git-upload-pack",
                "custom GitHub repository is the only update source");
        }

        requests.Clear();
        using (var client = new HttpClient(new RepositoryRefHandler(commit, requests)))
        {
            var updater = new BotPluginUpdater(client,
                repositoryUrl: "https://cnb.cool/team/Tonga-Bots");
            var check = await updater.CheckForUpdateAsync();
            Check(check.Commit == commit && check.Source == "CNB" &&
                  requests.Count == 1 &&
                  requests[0] == "https://cnb.cool/team/Tonga-Bots.git/info/refs?service=git-upload-pack",
                "custom CNB repository is the only update source");
        }

        var root = Directory.CreateTempSubdirectory("TongaPilotBotRepo-").FullName;
        try
        {
            var settingsPath = Path.Combine(root, "settings.json");
            var settings = new LauncherSettings
            {
                BotPluginRepositoryUrl = "TestFork/Tonga-Bots"
            };
            settings.Save(settingsPath);
            var loaded = LauncherSettings.Load(settingsPath);
            Check(loaded.BotPluginRepositoryUrl == "https://github.com/TestFork/Tonga-Bots",
                "launcher settings persist and normalize the bot repository");
            File.WriteAllText(settingsPath,
                "{\"botPluginRepositoryUrl\":\"https://gitlab.com/bad/repo\"}",
                new UTF8Encoding(false));
            Check(LauncherSettings.Load(settingsPath).BotPluginRepositoryUrl == BotPluginRepository.DefaultUrl,
                "an unsupported stored repository falls back to the official repository");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class RepositoryRefHandler(string commit, List<string> requests) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            requests.Add(request.RequestUri?.ToString() ?? string.Empty);
            var line = commit + " refs/heads/main\n";
            var body = "001e# service=git-upload-pack\n0000" +
                       (line.Length + 4).ToString("x4") + line;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.ASCII, "text/plain")
            });
        }
    }

    private static Task BotPluginUninstallTests()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotBotUninstall-" + Guid.NewGuid().ToString("N"));
        var source = Path.Combine(root, "bundle");
        var instance = Path.Combine(root, "instance");
        var plugins = Path.Combine(instance, "plugins");
        var target = Path.Combine(plugins, "Tonga-Bots");
        var modlist = Path.Combine(plugins, "modlist.txt");
        try
        {
            Directory.CreateDirectory(instance);
            WritePluginFixture(source, "require('LauncherBridge').Install(BotManager)",
                "function Commands.SaveBehavior() end", includeIntegration: true);
            BotPluginInstaller.Install(source, instance);
            WriteFile(target, "Shared/Config.lua", "-- custom admins\n");
            WriteFile(target, "data/settings.txt", "AttackPressure 70\n");
            var originalModlist = "Other-Mod\r\n# keep comment\r\nTonga-Bots\r\n\r\nTonga-Bots"u8.ToArray();
            File.WriteAllBytes(modlist, originalModlist);

            var result = BotPluginInstaller.Uninstall(instance);
            Check(result.PluginRemoved && result.ModListChanged &&
                  result.BackupDirectory is not null &&
                  Directory.Exists(result.BackupDirectory) &&
                  !Directory.Exists(target),
                "uninstall removes the active plugin and reports its backup");
            var backupPlugin = Path.Combine(result.BackupDirectory!, "Plugin");
            Check(File.ReadAllText(Path.Combine(backupPlugin, "Shared", "Config.lua")) == "-- custom admins\n" &&
                  File.ReadAllText(Path.Combine(backupPlugin, "data", "settings.txt")) == "AttackPressure 70\n" &&
                  File.ReadAllBytes(Path.Combine(result.BackupDirectory!, "modlist.txt")).SequenceEqual(originalModlist),
                "uninstall backs up plugin data and the original modlist");
            Check(File.ReadAllText(modlist) == "Other-Mod\r\n# keep comment\r\n\r\n",
                "uninstall removes every Tonga-Bots entry and preserves other modlist lines");
            var after = BotPluginInstaller.InspectTarget(instance);
            Check(!after.PluginDirectoryExists && !after.BotEnabled,
                "uninstall leaves the target unregistered");
            var rejected = false;
            try { BotPluginInstaller.Uninstall(instance); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected, "uninstall refuses a target with no plugin or registration");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
        return Task.CompletedTask;
    }

    private static async Task LegacyBotUpgradeTests()
    {
        var root = Directory.CreateTempSubdirectory("TongaPilotLegacy-").FullName;
        var source = Path.Combine(root, "bundle");
        var target = Path.Combine(root, "plugins", "Tonga-Bots");
        const string init = "require('LauncherBridge').Install(BotManager)";
        const string commands = "function Commands.SaveBehavior() end";
        const string oldBridge = "BotManager.RemoveById(id)\n";
        try
        {
            WritePluginFixture(target, init, commands, includeIntegration: true);
            WriteFile(target, "Server/LauncherBridge.lua", oldBridge);
            WriteFile(target, "Server/BotManager.lua", "function BotManager.RemoveById(id) end\n");
            WriteFile(target, "data/settings.txt", "AttackPressure 70\n");
            WriteFile(root, "plugins/modlist.txt", "Other-Mod\nTonga-Bots\n");
            var before = BotPluginInstaller.InspectTarget(root);
            Check(before.BotEnabled && before.PluginStructureValid && before.LauncherBridgePresent &&
                !before.SupportsCountRemoval, "recognize a registered legacy bridge");
            var blocked = false;
            try { await new BotBehaviorBridge(root).RemoveBotsAsync(3, 2); }
            catch (BotCountRemovalUnsupportedException) { blocked = true; }
            Check(blocked && !File.Exists(Path.Combine(target, "data", BotBehaviorBridge.RequestFile)),
                "never send count or ID removal to an older bridge");

            WritePluginFixture(source, init, commands, includeIntegration: true);
            WriteFile(source, "Server/BotManager.lua", "-- function BotManager.RemoveCount(count, team) end\n");
            var rejected = false;
            try { BotPluginInstaller.Install(source, root); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected && File.ReadAllText(Path.Combine(target, "Server", "LauncherBridge.lua")) == oldBridge,
                "reject incomplete plugin before replacing old files");

            WritePluginFixture(source, init, commands, includeIntegration: true);
            var result = BotPluginInstaller.Install(source, root);
            Check(result.BackupDirectory != null && File.ReadAllText(Path.Combine(result.BackupDirectory,
                "Plugin", "Server", "LauncherBridge.lua")) == oldBridge, "back up legacy bridge");
            Check(BotPluginInstaller.InspectTarget(root).SupportsCountRemoval &&
                File.ReadAllText(Path.Combine(target, "data", "settings.txt")) == "AttackPressure 70\n" &&
                File.ReadAllLines(Path.Combine(root, "plugins", "modlist.txt")).SequenceEqual(["Other-Mod", "Tonga-Bots"]),
                "upgrade legacy plugin while preserving data and registrations");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void WritePluginFixture(string directory, string init, string commands, bool includeIntegration)
    {
        WriteFile(directory, "plugin.json", "{\"Name\":\"Tonga-Bots\"}\n");
        WriteFile(directory, "README.md", "# Bot plugin\n");
        WriteFile(directory, "Server/init.lua", init);
        WriteFile(directory, "Server/Commands.lua", commands);
        WriteFile(directory, "Shared/Config.lua", "return { MaxBots = 64 }\n");
        if (includeIntegration)
        {
            WriteFile(directory, "Server/LauncherBridge.lua", "local removed = BotManager.RemoveCount(count, team)\n");
            WriteFile(directory, "Server/BotManager.lua", "function BotManager.RemoveCount(count, team) end\n");
            WriteFile(directory, "Server/Behavior.lua", "return {}\n");
        }
    }

    private static void WriteFile(string root, string relative, string text)
    {
        var path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }

    private static byte[] CreateBotSourceZip(
        IReadOnlyDictionary<string, string> files,
        bool malicious,
        bool wrapped = true)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            var prefix = wrapped ? "Tonga-Bots-main/" : string.Empty;
            if (!wrapped)
            {
                using (var metadata = zip.CreateEntry(".github/ISSUE_TEMPLATE/config.yml").Open())
                    metadata.Write("blank_issues_enabled: false\n"u8);
                using (var gitignore = zip.CreateEntry(".gitignore").Open())
                    gitignore.Write("*.log\n"u8);
            }
            foreach (var pair in files)
            {
                var entry = zip.CreateEntry(prefix + pair.Key);
                using var output = entry.Open();
                var bytes = Encoding.UTF8.GetBytes(pair.Value);
                output.Write(bytes);
            }
            if (malicious)
            {
                var entry = zip.CreateEntry(prefix + "../escape.txt");
                using var output = entry.Open();
                output.Write(Encoding.UTF8.GetBytes("unsafe"));
            }
        }
        return memory.ToArray();
    }

    private sealed class ProgressRecorder : IProgress<BotPluginUpdateProgress>
    {
        public List<BotPluginUpdateProgress> Events { get; } = new();

        public void Report(BotPluginUpdateProgress value) => Events.Add(value);
    }

    private sealed class BotArchiveHandler(
        byte[] archive,
        byte[] cnbArchive,
        bool githubUnavailable,
        List<string> requests,
        string latestCommit,
        bool refsUnavailable = false) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri?.ToString() ?? "";
            requests.Add(uri);
            if (request.RequestUri is { } requestUri)
            {
                if (requestUri.AbsolutePath.EndsWith("/info/refs", StringComparison.Ordinal))
                {
                    if (refsUnavailable)
                        return NotFound();
                    if (requestUri.Host == "github.com" && githubUnavailable)
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
                        {
                            Content = new StringContent("GitHub unavailable")
                        });
                    if (requestUri.Host is "github.com" or "cnb.cool")
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new StringContent(GitRefResponse(latestCommit), Encoding.ASCII, "text/plain")
                        });
                }

                if (requestUri.Host == "github.com" &&
                    requestUri.AbsolutePath == "/MarneBF/Tonga-Bots/archive/refs/heads/main.zip")
                    return githubUnavailable ? NotFound() : Archive();
                if (requestUri.Host == "github.com" &&
                    requestUri.AbsolutePath == "/MarneBF/Tonga-Bots/archive/" + latestCommit + ".zip")
                    return githubUnavailable ? NotFound() : Archive();
                if (requestUri.Host == "cnb.cool" &&
                    requestUri.AbsolutePath == "/dm_tomhe/Tonga-Bots/-/git/archive/refs/heads/main.zip")
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(cnbArchive)
                    });
                if (requestUri.Host == "cnb.cool" &&
                    requestUri.AbsolutePath == "/dm_tomhe/Tonga-Bots/-/git/archive/" + latestCommit + ".zip")
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(cnbArchive)
                    });
            }
            return NotFound();
        }

        private Task<HttpResponseMessage> Archive() => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(archive)
        });

        private static Task<HttpResponseMessage> NotFound() => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.NotFound));

        private static string GitRefResponse(string commit)
        {
            var line = commit + " refs/heads/main\n";
            return "001e# service=git-upload-pack\n0000" + (line.Length + 4).ToString("x4") + line;
        }
    }
}
