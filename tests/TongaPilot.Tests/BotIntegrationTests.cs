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
    }

    private static async Task RunBotPluginUpdateScenario(bool conflict, bool maliciousArchive,
        bool githubUnavailable = false, bool upstreamUnchanged = false)
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotBotUpdate-" + Guid.NewGuid().ToString("N"));
        var botsRoot = Path.Combine(root, "bots");
        var bundle = Path.Combine(botsRoot, "Tonga-Bots");
        var baseline = Path.Combine(botsRoot, "Tonga-Bots-base");
        var baseCommit = new string('a', 40);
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
            var requests = new List<string>();
            using var client = new HttpClient(new BotArchiveHandler(zip, githubUnavailable, requests));
            var updater = new BotPluginUpdater(client);
            var rejected = false;
            BotPluginUpdateResult? result = null;
            try { result = await updater.UpdateBundledAsync(bundle); }
            catch (BotPluginMergeConflictException) { rejected = true; }
            catch (IOException) when (maliciousArchive) { rejected = true; }

            Check(requests.All(x => !x.Contains("api.github.com", StringComparison.OrdinalIgnoreCase)),
                "updater avoids GitHub REST API requests");
            Check(requests.FirstOrDefault()?.StartsWith(
                "https://github.com/MarneBF/Tonga-Bots/archive/refs/heads/main.zip", StringComparison.Ordinal) == true,
                "updater downloads the GitHub main branch archive directly");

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
                Check(result is { Changed: false, UpdatedFiles: 0 } && result.Source == "GitHub",
                    "identical branch archive is detected by its source snapshot");
                Check(File.ReadAllText(Path.Combine(bundle, "Server", "init.lua")) == currentInit,
                    "unchanged upstream archive leaves integrated source intact");
                return;
            }

            Check(result is { Changed: true, Snapshot.Length: 64 } &&
                result.Source == (githubUnavailable ? "CNB" : "GitHub"),
                "updater records a source snapshot and archive source");
            if (githubUnavailable)
                Check(requests.Count == 2 && requests[1].StartsWith(
                    "https://cnb.cool/dm_tomhe/Tonga-Bots/-/git/archive/refs/heads/main.zip", StringComparison.Ordinal),
                    "updater falls back to CNB after GitHub fails");
            var mergedInit = File.ReadAllText(Path.Combine(bundle, "Server", "init.lua"));
            Check(mergedInit.Contains("upstream v2", StringComparison.Ordinal) &&
                  mergedInit.Contains("LauncherBridge", StringComparison.Ordinal), "updater merges upstream and launcher hook");
            Check(File.ReadAllText(Path.Combine(bundle, "Server", "Commands.lua")).Contains("SaveBehavior", StringComparison.Ordinal) &&
                  File.Exists(Path.Combine(bundle, "Server", "Latest.lua")), "updater keeps integration and adds upstream files");
            Check(File.ReadAllText(Path.Combine(bundle, "tests", "keep.txt")) == "retained", "updater retains local Lua tests");
            Check(File.ReadAllText(Path.Combine(baseline, "Server", "init.lua")) == upstreamInit,
                "updater advances its pristine merge baseline");
            Check(File.ReadAllText(Path.Combine(botsRoot, "upstream-base.json"))
                .Contains("snapshotSha256", StringComparison.Ordinal),
                "updater records a source snapshot instead of a GitHub API commit");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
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

    private static byte[] CreateBotSourceZip(IReadOnlyDictionary<string, string> files, bool malicious)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            const string prefix = "Tonga-Bots-main/";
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

    private sealed class BotArchiveHandler(byte[] archive, bool githubUnavailable, List<string> requests) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri?.ToString() ?? "";
            requests.Add(uri);
            if (request.RequestUri?.Host == "github.com" &&
                request.RequestUri.AbsolutePath == "/MarneBF/Tonga-Bots/archive/refs/heads/main.zip" && githubUnavailable)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
                {
                    Content = new StringContent("GitHub rate limit exceeded")
                });
            if (request.RequestUri?.Host == "github.com" &&
                request.RequestUri.AbsolutePath == "/MarneBF/Tonga-Bots/archive/refs/heads/main.zip")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) });
            if (request.RequestUri?.Host == "cnb.cool" &&
                request.RequestUri.AbsolutePath == "/dm_tomhe/Tonga-Bots/-/git/archive/refs/heads/main.zip")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
