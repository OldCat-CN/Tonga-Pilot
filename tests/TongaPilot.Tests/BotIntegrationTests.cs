using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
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

    private static Task BotPluginAdapterTests()
    {
        if (!HasBotTestFixtures())
            return Task.CompletedTask;
        var root = FindBotRepoRoot();
        var baseline = ReadBotTestFiles(Path.Combine(root, "bots", "Tonga-Bots-base"));
        var expected = ReadBotTestFiles(Path.Combine(root, "bots", "Tonga-Bots"));
        var generated = BotPluginAdapter.Adapt(baseline);
        Check(generated.Count == baseline.Count + 2, "only two integration modules are added");
        foreach (var file in generated)
            Check(expected.TryGetValue(file.Key, out var bytes) &&
                Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n") ==
                Encoding.UTF8.GetString(file.Value).Replace("\r\n", "\n"),
                "explicit adapter reproduces audited integration " + file.Key);
        foreach (var path in new[] { "Server/Movement/Navigator.lua", "Server/Combat/Perception.lua", "README.md", "plugin.json" })
            Check(generated[path].SequenceEqual(baseline[path]), "untouched upstream bytes survive " + path);
        var second = BotPluginAdapter.Adapt(baseline);
        Check(generated.All(x => second[x.Key].SequenceEqual(x.Value)), "adapter is deterministic");
        var behaviorOnly = BotPluginAdapter.Adapt(baseline, new BotPluginFeatureOptions(true, false));
        Check(behaviorOnly.ContainsKey("Server/Behavior.lua") && behaviorOnly.ContainsKey("Server/LauncherBridge.lua") &&
              !Encoding.UTF8.GetString(behaviorOnly["Server/BotManager.lua"]).Contains("DakarSquad0", StringComparison.Ordinal) &&
               !Encoding.UTF8.GetString(behaviorOnly["Server/BotSpawner.lua"]).Contains("firestormLoadout", StringComparison.Ordinal) &&
               !Encoding.UTF8.GetString(behaviorOnly["Server/BotSpawner.lua"]).Contains("name = entry.name", StringComparison.Ordinal) &&
               !Encoding.UTF8.GetString(behaviorOnly["Server/Bot.lua"]).Contains("enforceFirestormMelee", StringComparison.Ordinal),
            "behavior-only generation excludes Firestorm changes");
        var firestormOnly = BotPluginAdapter.Adapt(baseline, new BotPluginFeatureOptions(false, true));
        Check(!firestormOnly.ContainsKey("Server/Behavior.lua") && !firestormOnly.ContainsKey("Server/LauncherBridge.lua") &&
              Encoding.UTF8.GetString(firestormOnly["Server/BotManager.lua"]).Contains("DakarSquad0", StringComparison.Ordinal) &&
              Encoding.UTF8.GetString(firestormOnly["Server/BotSpawner.lua"]).Contains("firestormLoadout", StringComparison.Ordinal) &&
              Encoding.UTF8.GetString(firestormOnly["Server/BotSpawner.lua"]).Contains("name = entry.name", StringComparison.Ordinal) &&
              Encoding.UTF8.GetString(firestormOnly["Server/Bot.lua"]).Contains("enforceFirestormMelee", StringComparison.Ordinal) &&
              Encoding.UTF8.GetString(firestormOnly["Server/Combat/Firing.lua"]).Contains("TryFirestormAttack", StringComparison.Ordinal) &&
              Encoding.UTF8.GetString(firestormOnly["Server/Combat/Melee.lua"]).Contains("function Melee.TryFirestormAttack", StringComparison.Ordinal),
            "Firestorm-only generation excludes behavior bridge and keeps dedicated equipment");
        var crlf = baseline.ToDictionary(x => x.Key, x =>
            Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(x.Value).Replace("\r\n", "\n").Replace("\n", "\r\n")));
        var converted = BotPluginAdapter.Adapt(crlf);
        Check(converted.All(x => Encoding.UTF8.GetString(x.Value).Replace("\r\n", "\n") ==
            Encoding.UTF8.GetString(generated[x.Key]).Replace("\r\n", "\n")), "adapter supports CRLF upstream files");
        var extended = new Dictionary<string, byte[]>(baseline) { ["Server/UpstreamExtra.lua"] = "return 42\n"u8.ToArray() };
        Check(BotPluginAdapter.Adapt(extended)["Server/UpstreamExtra.lua"].SequenceEqual(extended["Server/UpstreamExtra.lua"]),
            "unmodified upstream additions pass through");
        extended["Server/Behavior.lua"] = "return {}\n"u8.ToArray();
        var rejected = false;
        try { BotPluginAdapter.Adapt(extended); } catch (BotPluginAdaptationException) { rejected = true; }
        Check(rejected, "upstream module collision stops generation");
        var forced = BotPluginAdapter.Adapt(extended, BotPluginFeatureOptions.All, force: true);
        Check(forced["Server/Behavior.lua"].SequenceEqual(expected["Server/Behavior.lua"]),
            "force mode replaces a colliding integration module after explicit confirmation");

        var missingContext = baseline.ToDictionary(x => x.Key, x => x.Value.ToArray());
        var managerText = Encoding.UTF8.GetString(missingContext["Server/BotManager.lua"])
            .Replace("local function modePlayerCount()", "local function modePlayerCountChanged()",
                StringComparison.Ordinal);
        missingContext["Server/BotManager.lua"] = Encoding.UTF8.GetBytes(managerText);
        rejected = false;
        try { BotPluginAdapter.Adapt(missingContext); } catch (BotPluginAdaptationException ex) { rejected = ex.CanForce; }
        Check(rejected, "missing adaptation context offers a force path");
        Check(BotPluginAdapter.Adapt(missingContext, BotPluginFeatureOptions.All, force: true).Count ==
              missingContext.Count + 2, "force mode keeps generation transactional when a context is absent");
        return Task.CompletedTask;
    }

    private static async Task RunBotPluginUpdateScenario(string scenario)
    {
        if (!HasBotTestFixtures())
            return;
        var root = Directory.CreateTempSubdirectory("TongaPilotBotUpdate-").FullName;
        var botsRoot = Path.Combine(root, "bots");
        var bundle = Path.Combine(botsRoot, "Tonga-Bots");
        var baseline = Path.Combine(botsRoot, "Tonga-Bots-base");
        var original = ReadBotTestFiles(Path.Combine(FindBotRepoRoot(), "bots", "Tonga-Bots-base"));
        var oldCommit = new string('a', 40);
        var latestCommit = new string('b', 40);
        var requests = new List<string>();
        try
        {
            var localCommit = scenario is "latest" or "different-repository" ? latestCommit : oldCommit;
            WriteBotBaseline(botsRoot, original, localCommit,
                scenario == "different-repository" ? "https://github.com/TestFork/Tonga-Bots" : BotPluginRepository.DefaultUrl);
            using var noNetwork = new HttpClient(new BotArchiveHandler([], [], false, requests, latestCommit));
            await new BotPluginUpdater(noNetwork).PrepareBundledAsync(bundle);
            Check(requests.Count == 0, "bundled generation never contacts the network");
            var oldIdentity = BotPluginUpdater.ReadBundledIdentity(bundle, "1.3.4");
            Check(oldIdentity?.UpstreamCommit == localCommit, "generated identity records local upstream");
            var instance = Path.Combine(root, "instance");
            Directory.CreateDirectory(instance);
            BotPluginInstaller.Install(bundle, instance, oldIdentity);
            var installed = Path.Combine(instance, "plugins", "Tonga-Bots");
            WriteFile(installed, "Shared/Config.lua", "-- custom admins\n");
            WriteFile(installed, "data/settings.txt", "AttackPressure 75\n");
            WriteFile(instance, "plugins/modlist.txt", "Other-Mod\nTonga-Bots\n");
            WriteFile(bundle, "Server/Unwanted.lua", "unwanted_ai()\n");
            WriteFile(bundle, "Server/Movement/Navigator.lua", "unwanted_pathfinding()\n");
            var oldInit = File.ReadAllBytes(Path.Combine(bundle, "Server", "init.lua"));
            if (scenario == "legacy")
                File.WriteAllText(Path.Combine(botsRoot, "upstream-base.json"),
                    "{\"repository\":\"" + BotPluginRepository.DefaultUrl + "\",\"commit\":\"" + oldCommit + "\"}");
            if (scenario == "dirty")
                WriteFile(baseline, "Server/LocalExtra.lua", "return false\n");
            if (scenario == "missing")
                Directory.Delete(bundle, true);

            var incoming = original.ToDictionary(x => x.Key, x => Encoding.UTF8.GetString(x.Value));
            if (scenario != "latest")
            {
                incoming["Server/Latest.lua"] = "return 42\n";
                incoming["README.md"] += "\nUpstream revision\n";
            }
            if (scenario is "conflict" or "conflict-valid")
                incoming["Server/Commands.lua"] = "return {}\n";
            var malicious = scenario == "traversal";
            var zip = CreateBotSourceZip(incoming, malicious);
            using var client = new HttpClient(new BotArchiveHandler(zip,
                CreateBotSourceZip(incoming, malicious, wrapped: false), scenario == "mirror",
                requests, latestCommit, refsUnavailable: scenario == "refs"));
            var updater = new BotPluginUpdater(client);
            using var cancellation = new CancellationTokenSource();
            var progress = new ProgressRecorder();
            progress.OnReport = value =>
            {
                if (scenario == "cancel" && value.Stage == BotPluginUpdateStage.Adapting) cancellation.Cancel();
            };
            var rejected = false;
            BotPluginUpdateResult? result = null;
            try
            {
                result = await updater.UpdateBundledAsync(bundle, progress, cancellation.Token);
                BotPluginInstaller.Install(bundle, instance, new(result.Commit, result.Snapshot,
                    result.Source, "1.3.4", DateTimeOffset.UtcNow));
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidDataException) { rejected = true; }

            if (scenario is "conflict" or "conflict-valid" or "traversal" or "refs" or "cancel")
            {
                Check(rejected && result is null, "unsafe or cancelled update is rejected " + scenario);
                Check(File.ReadAllBytes(Path.Combine(bundle, "Server", "init.lua")).SequenceEqual(oldInit),
                    "failed generation preserves existing bundle " + scenario);
                Check(BotPluginInstaller.InspectTarget(instance).InstallIdentity?.UpstreamCommit == oldCommit,
                    "failed update never installs game plugin " + scenario);
                var state = BotPluginUpdater.ReadBaselineState(bundle);
                Check(state.Verified && state.Commit == (scenario is "conflict" or "conflict-valid" or "cancel" ? latestCommit : oldCommit),
                    "baseline refresh precedes integration " + scenario);
                if (scenario is "conflict" or "conflict-valid")
                    Check(BotPluginUpdater.ReadBundledIdentity(bundle) is null,
                        "contaminated generated source cannot borrow refreshed baseline identity");
                if (scenario == "refs")
                    Check(requests.All(x => !x.Contains(".zip", StringComparison.OrdinalIgnoreCase)),
                        "unresolved commit never falls back to an unverified branch archive");
                return;
            }

            Check(!rejected && result?.Commit == latestCommit, "successful fixed-commit update " + scenario);
            Check(!File.Exists(Path.Combine(bundle, "Server", "Unwanted.lua")) &&
                File.ReadAllBytes(Path.Combine(bundle, "Server", "Movement", "Navigator.lua"))
                    .SequenceEqual(original["Server/Movement/Navigator.lua"]),
                "generation discards old integration contamination " + scenario);
            Check(requests.All(x => !x.Contains("api.github.com", StringComparison.OrdinalIgnoreCase)),
                "reference checks do not use REST quota");
            if (scenario == "latest")
                Check(requests.All(x => !x.Contains(".zip", StringComparison.OrdinalIgnoreCase)),
                    "verified latest baseline skips source archive download");
            else
                Check(requests.Any(x => x.Contains(latestCommit + ".zip", StringComparison.Ordinal)),
                    "stale, dirty, legacy or foreign baseline downloads immutable source " + scenario);
            var check = await updater.CheckForUpdateAsync(bundle);
            Check(check.IsCurrent && check.Local?.Verified == true,
                "check compares launcher-local baseline independently from installed game plugin");
            Check(File.ReadAllText(Path.Combine(installed, "Shared", "Config.lua")) == "-- custom admins\n" &&
                File.ReadAllText(Path.Combine(installed, "data", "settings.txt")) == "AttackPressure 75\n" &&
                File.ReadAllText(Path.Combine(instance, "plugins", "modlist.txt")).Contains("Other-Mod"),
                "generate-to-install preserves settings, data and other mods");
            var before = ReadBotTestFiles(bundle);
            requests.Clear();
            await updater.PrepareBundledAsync(bundle);
            Check(requests.Count == 0 && ReadBotTestFiles(bundle).All(x => before[x.Key].SequenceEqual(x.Value)),
                "offline regeneration is repeatable and uses no network " + scenario);
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task BotPluginBaselineTests()
    {
        if (!HasBotTestFixtures())
            return;
        var root = Directory.CreateTempSubdirectory("TongaPilotBaseline-").FullName;
        var bundle = Path.Combine(root, "Tonga-Bots");
        var files = ReadBotTestFiles(Path.Combine(FindBotRepoRoot(), "bots", "Tonga-Bots-base"));
        var commit = new string('c', 40);
        var requests = new List<string>();
        using var client = new HttpClient(new RepositoryRefHandler(commit, requests));
        var updater = new BotPluginUpdater(client);
        try
        {
            var missing = await updater.CheckForUpdateAsync(bundle);
            Check(!missing.IsCurrent && missing.Local is { Exists: false }, "check works without game or baseline");
            WriteBotBaseline(root, files, commit);
            var current = await updater.CheckForUpdateAsync(bundle);
            Check(current.IsCurrent, "verified baseline alone is latest");
            Check(!current.HasUpdateFor(commit) && !current.HasUpdateFor(null) &&
                  !current.HasUpdateFor(" "),
                "same or unknown installed commit does not offer a one-click update");
            Check(current.HasUpdateFor(new string('d', 40)),
                "an installed plugin with another commit offers a one-click update");
            WriteFile(Path.Combine(root, "Tonga-Bots-base"), "Server/Changed.lua", "local changed = true\n");
            var dirty = await updater.CheckForUpdateAsync(bundle);
            Check(!dirty.IsCurrent, "dirty baseline cannot appear latest");
            var rejected = false;
            requests.Clear();
            try { await updater.PrepareBundledAsync(bundle); } catch (InvalidDataException) { rejected = true; }
            Check(rejected && requests.Count == 0 && !Directory.Exists(bundle),
                "offline invalid baseline fails without network or partial output");
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task BotPluginSessionCheckReuseTests()
    {
        if (!HasBotTestFixtures())
            return;
        var root = Directory.CreateTempSubdirectory("TongaPilotBotSessionCheck-").FullName;
        var botsRoot = Path.Combine(root, "bots");
        var bundle = Path.Combine(botsRoot, "Tonga-Bots");
        var original = ReadBotTestFiles(Path.Combine(FindBotRepoRoot(), "bots", "Tonga-Bots-base"));
        var oldCommit = new string('a', 40);
        var latestCommit = new string('b', 40);
        var requests = new List<string>();
        try
        {
            WriteBotBaseline(botsRoot, original, oldCommit);
            using var offline = new HttpClient(new BotArchiveHandler([], [], false, requests, latestCommit));
            await new BotPluginUpdater(offline).PrepareBundledAsync(bundle);

            var incoming = original.ToDictionary(x => x.Key, x => Encoding.UTF8.GetString(x.Value));
            incoming["Server/Fresh.lua"] = "return 7\n";
            var zip = CreateBotSourceZip(incoming, malicious: false);
            using var client = new HttpClient(new BotArchiveHandler(zip, zip, false, requests, latestCommit));
            var updater = new BotPluginUpdater(client);

            var check = new BotPluginUpdateCheck(latestCommit, "GitHub",
                BotPluginRepository.DefaultUrl);

            requests.Clear();
            var reused = await updater.UpdateBundledAsync(bundle, progress: null,
                cancellationToken: default, previousCheck: check);
            Check(reused.Commit == latestCommit && requests.Count == 1 &&
                  requests[0].Contains(latestCommit + ".zip", StringComparison.Ordinal),
                "a previous check reuses its commit and skips remote ref discovery");

            requests.Clear();
            var repeated = await updater.UpdateBundledAsync(bundle, progress: null,
                cancellationToken: default, previousCheck: check);
            Check(repeated.Commit == latestCommit && requests.Count == 1 &&
                  requests[0].Contains(latestCommit + ".zip", StringComparison.Ordinal),
                "a reused check always downloads its fixed commit instead of confirming the local baseline");

            requests.Clear();
            var foreign = check with { Repository = "https://github.com/TestFork/Tonga-Bots" };
            await updater.UpdateBundledAsync(bundle, progress: null,
                cancellationToken: default, previousCheck: foreign);
            Check(requests.Count == 1 &&
                  requests[0].EndsWith("/info/refs?service=git-upload-pack", StringComparison.Ordinal),
                "a check from another repository is not reused");

            requests.Clear();
            var invalidSource = check with { Source = "Unknown" };
            await updater.UpdateBundledAsync(bundle, progress: null,
                cancellationToken: default, previousCheck: invalidSource);
            Check(requests.Count == 1 &&
                  requests[0].EndsWith("/info/refs?service=git-upload-pack", StringComparison.Ordinal),
                "a check with an unsupported source is not reused");

            requests.Clear();
            await updater.UpdateBundledAsync(bundle, progress: null, cancellationToken: default);
            Check(requests.Count == 1 &&
                  requests[0].EndsWith("/info/refs?service=git-upload-pack", StringComparison.Ordinal),
                "an update without a previous check re-fetches the remote ref");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static string FindBotRepoRoot()
    {
        var configured = Environment.GetEnvironmentVariable("TONGA_BOTS_TEST_ROOT");
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(Path.Combine(configured, "Tonga-Bots-base")))
            return Directory.GetParent(configured)?.FullName ?? configured;
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "TongaPilot.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Bot test sources are missing.");
    }

    private static bool HasBotTestFixtures()
    {
        var configured = Environment.GetEnvironmentVariable("TONGA_BOTS_TEST_ROOT");
        if (!string.IsNullOrWhiteSpace(configured))
            return Directory.Exists(Path.Combine(configured, "Tonga-Bots-base"));
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (Directory.Exists(Path.Combine(directory.FullName, "bots", "Tonga-Bots-base")))
                return true;
        return false;
    }

    private static Dictionary<string, byte[]> ReadBotTestFiles(string directory) =>
        Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(path => (Path: Path.GetRelativePath(directory, path).Replace('\\', '/'), Bytes: File.ReadAllBytes(path)))
            .Where(x => x.Path is "plugin.json" or "README.md" ||
                x.Path.StartsWith("Server/") || x.Path.StartsWith("Shared/") || x.Path.StartsWith("Client/"))
            .ToDictionary(x => x.Path, x => x.Bytes, StringComparer.OrdinalIgnoreCase);

    private static void WriteBotBaseline(string botsRoot, IReadOnlyDictionary<string, byte[]> files,
        string commit, string repository = BotPluginRepository.DefaultUrl)
    {
        foreach (var file in files)
        {
            var target = Path.Combine(botsRoot, "Tonga-Bots-base", file.Key.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, file.Value);
        }
        Directory.CreateDirectory(botsRoot);
        File.WriteAllText(Path.Combine(botsRoot, "upstream-base.json"), System.Text.Json.JsonSerializer.Serialize(new
        {
            repository, branch = "main", commit, snapshotSha256 = BotPluginUpdater.ComputeSnapshot(files)
        }));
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

        public Action<BotPluginUpdateProgress>? OnReport { get; set; }
        public void Report(BotPluginUpdateProgress value) { Events.Add(value); OnReport?.Invoke(value); }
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
