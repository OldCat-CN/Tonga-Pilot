using System.Net;
using System.IO.Compression;
using System.Security.Cryptography;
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
                        // Bot management leases are independent of the
                        // optional behavior-control snapshot.
                        BotBehaviorBridge.AtomicWrite(response, "TPV1 " + id + " ok\n");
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
                "empty Team 2 roster returns zero");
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

    private static async Task BotPluginRepositoryTests()
    {
        Check(BotPluginRepository.TryParse("mkswel/Tonga-Bots", out var shorthand) &&
              shorthand is { Url: BotPluginRepository.DefaultUrl, IsOfficial: true, Name: "GitHub" },
            "GitHub repository shorthand resolves to the official repository");
        Check(BotPluginRepository.TryParse("https://github.com/TestFork/Tonga-Bots.git/", out var github) &&
              github is { Url: "https://github.com/TestFork/Tonga-Bots", IsOfficial: false },
            "GitHub HTTPS repositories normalize to a canonical address");
        Check(BotPluginRepository.TryParse("https://cnb.cool/team/sub/Tonga-Bots/", out var cnb) &&
              cnb is not null && github is not null &&
              cnb is { Url: "https://cnb.cool/team/sub/Tonga-Bots", Name: "CNB" } &&
              github.ArchiveUrl("abc") == "https://github.com/TestFork/Tonga-Bots/archive/abc.zip" &&
              github.ArchiveUrl(null) == "https://github.com/TestFork/Tonga-Bots/archive/refs/heads/main.zip" &&
              cnb.ArchiveUrl("abc") == "https://cnb.cool/team/sub/Tonga-Bots/-/git/archive/abc.zip" &&
              cnb.ArchiveUrl(null) == "https://cnb.cool/team/sub/Tonga-Bots/-/git/archive/refs/heads/main.zip",
            "CNB HTTPS repositories support nested groups and source-specific archive URLs");
        Check(BotPluginRepository.TryParseMirror(
                  "https://cnb.cool/OldCat-CN/Tonga-Bots.git", out var defaultMirror) &&
              defaultMirror is { IsOfficialCnbMirror: true, IsGitHub: false, Name: "CNB" } &&
              defaultMirror.Url == BotPluginRepository.DefaultCnbMirrorUrl &&
              BotPluginRepository.ResolveMirror("https://github.com/mkswel/Tonga-Bots") is null &&
              BotPluginRepository.ResolveMirror("OldCat-CN/Tonga-Bots") is null &&
              BotPluginRepository.ResolveMirror(" ") is null,
            "the default bot CNB mirror should be OldCat-CN and the mirror field should accept only CNB HTTPS URLs");
        Check(!BotPluginRepository.TryParse("http://github.com/TestFork/Tonga-Bots", out _) &&
              !BotPluginRepository.TryParse("https://github.com/TestFork/Tonga-Bots/tree/main", out _) &&
              !BotPluginRepository.TryParse("https://gitlab.com/TestFork/Tonga-Bots", out _) &&
              !BotPluginRepository.TryParse("https://github.com/TestFork/Tonga-Bots?tab=readme", out _) &&
              !BotPluginRepository.TryParse("https://user@github.com/TestFork/Tonga-Bots", out _) &&
              !BotPluginRepository.TryParse(" ", out _),
            "unsupported repository addresses are rejected");
        Check(BotPluginBranchPolicy.TryParse("main", out var mainBranch) && mainBranch == "main" &&
              BotPluginBranchPolicy.TryParse("refs/heads/dev/bot-branch", out var devBranch) &&
              devBranch == "dev/bot-branch" &&
              BotPluginBranchPolicy.TryParse("feature/foo", out var featureBranch) && featureBranch == "feature/foo",
            "bot plugin branch names accept main and nested branch paths");
        Check(!BotPluginBranchPolicy.TryParse("", out _) &&
              !BotPluginBranchPolicy.TryParse(" ", out _) &&
              !BotPluginBranchPolicy.TryParse("@", out _) &&
              !BotPluginBranchPolicy.TryParse("main..x", out _) &&
              !BotPluginBranchPolicy.TryParse("bad branch", out _) &&
              !BotPluginBranchPolicy.TryParse("bad~branch", out _) &&
              !BotPluginBranchPolicy.TryParse("bad^branch", out _) &&
              !BotPluginBranchPolicy.TryParse("bad:branch", out _) &&
              !BotPluginBranchPolicy.TryParse("bad?branch", out _) &&
              !BotPluginBranchPolicy.TryParse("bad*branch", out _) &&
              !BotPluginBranchPolicy.TryParse("bad[branch", out _) &&
              !BotPluginBranchPolicy.TryParse("bad\\branch", out _) &&
              !BotPluginBranchPolicy.TryParse("/dev", out _) &&
              !BotPluginBranchPolicy.TryParse("dev/", out _) &&
              !BotPluginBranchPolicy.TryParse("dev//x", out _) &&
              !BotPluginBranchPolicy.TryParse(".dev", out _) &&
              !BotPluginBranchPolicy.TryParse("dev.lock", out _) &&
              !BotPluginBranchPolicy.TryParse("dev@{1}", out _),
            "invalid Git branch names are rejected");
        Check(BotPluginBranchPolicy.Resolve("dev/bot-branch", allowSelection: false) == "main" &&
              BotPluginBranchPolicy.Resolve("dev/bot-branch", allowSelection: true) == "dev/bot-branch" &&
              BotPluginBranchPolicy.Resolve("bad branch", allowSelection: true) == "main" &&
              BotPluginBranchPolicy.Resolve(null, allowSelection: true) == "main",
            "Release forces main while Debug accepts a valid selected branch");

        const string commit = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee";
        var requests = new List<string>();
        using var client = new HttpClient(new RepositoryRefHandler(commit, requests));
        var updater = new BotPluginUpdater(client, repositoryUrl: "https://github.com/TestFork/Tonga-Bots");
        var check = await updater.CheckForUpdateAsync();
        Check(check.Commit == commit && check.Source == "GitHub" && requests.Count == 1 &&
              requests[0] == "https://github.com/TestFork/Tonga-Bots.git/info/refs?service=git-upload-pack",
            "custom GitHub repository is the only update source");

        const string mainCommit = "1111111111111111111111111111111111111111";
        const string devCommit = "2222222222222222222222222222222222222222";
        const string extraCommit = "3333333333333333333333333333333333333333";
        var branchRepository = BotPluginRepository.Resolve("https://github.com/TestFork/Tonga-Bots");
        var branchArchive = BuildBotPluginArchive();
        var branchRequests = new List<string>();
        using var branchClient = new HttpClient(new StubHandler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            branchRequests.Add(uri);
            if (uri == branchRepository.RefsUrl)
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(BuildGitRefAdvertisement(
                            (extraCommit, "refs/heads/dev/bot-branch-extra"),
                            (mainCommit, "refs/heads/main"),
                            (devCommit, "refs/heads/dev/bot-branch"),
                            (extraCommit, "refs/tags/v1.0")),
                        Encoding.ASCII, "application/x-git-upload-pack-advertisement")
                };
            if (uri == branchRepository.ArchiveUrl(devCommit) || uri == branchRepository.ArchiveUrl(mainCommit))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(branchArchive) };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));
        var devUpdater = new BotPluginUpdater(branchClient, repositoryUrl: branchRepository.Url,
            branch: "dev/bot-branch", allowBranchSelection: true);
        var devCheck = await devUpdater.CheckForUpdateAsync();
        Check(devCheck.Commit == devCommit && devCheck.Branch == "dev/bot-branch" &&
              devUpdater.Branch == "dev/bot-branch" &&
              branchRequests.Count(url => url == branchRepository.RefsUrl) == 1,
            "Debug bot updates resolve the selected branch commit exactly");
        var branches = await devUpdater.ListBranchesAsync();
        Check(branches.Source == "GitHub" && !branches.UsedMirror &&
              branches.Branches.SequenceEqual(new[] { "dev/bot-branch", "dev/bot-branch-extra", "main" }),
            "bot branch listing returns sorted remote branch refs without tags");
        var releaseUpdater = new BotPluginUpdater(branchClient, repositoryUrl: branchRepository.Url,
            branch: "dev/bot-branch", allowBranchSelection: false);
        var releaseCheck = await releaseUpdater.CheckForUpdateAsync();
        Check(releaseCheck.Commit == mainCommit && releaseCheck.Branch == "main",
            "Release bot updates force the main branch even when a branch is supplied");
        BotPluginUpdateResult? branchDownload = null;
        try
        {
            branchRequests.Clear();
            branchDownload = await devUpdater.DownloadLatestAsync(previousCheck: releaseCheck);
            Check(branchDownload.Commit == devCommit && branchDownload.Branch == "dev/bot-branch" &&
                  branchRequests.Count(url => url == branchRepository.RefsUrl) == 1 &&
                  branchRequests.Contains(branchRepository.ArchiveUrl(devCommit)),
                "a cached bot update check from another branch is not reused");
        }
        finally
        {
            if (branchDownload is not null)
            {
                try { Directory.Delete(branchDownload.WorkingDirectory, recursive: true); } catch { }
            }
        }
    }

    private static async Task BotPluginMirrorFallbackTests()
    {
        const string commit = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee";
        var primary = BotPluginRepository.Default;
        var mirror = BotPluginRepository.DefaultCnbMirror;
        var primaryOnline = false;
        var requests = new List<string>();
        var archive = BuildBotPluginArchive();
        var handler = new StubHandler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            requests.Add(uri);
            if (uri == primary.RefsUrl)
                return primaryOnline
                    ? new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(BuildGitRefAdvertisement((commit, "refs/heads/main")),
                            Encoding.ASCII, "application/x-git-upload-pack-advertisement")
                    }
                    : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            if (uri == mirror.RefsUrl)
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(BuildGitRefAdvertisement((commit, "refs/heads/main")),
                        Encoding.ASCII, "application/x-git-upload-pack-advertisement")
                };
            if (uri == primary.ArchiveUrl(commit))
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            if (uri == mirror.ArchiveUrl(commit))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var client = new HttpClient(handler);
        var updater = new BotPluginUpdater(
            client,
            repositoryUrl: primary.Url,
            mirrorUrl: mirror.Url);
        var check = await updater.CheckForUpdateAsync();
        Check(check.Commit == commit && check.Source == "CNB" && check.UsedMirror &&
              requests.Count(uri => uri == primary.RefsUrl) == 1 &&
              requests.Count(uri => uri == mirror.RefsUrl) == 1,
            "a failed GitHub bot check should use the configured CNB mirror and report that source");

        requests.Clear();
        var remoteBranches = await updater.ListBranchesAsync();
        Check(remoteBranches.Branches.SequenceEqual(new[] { "main" }) &&
              remoteBranches.Source == "CNB" && remoteBranches.UsedMirror &&
              requests.Count(uri => uri == primary.RefsUrl) == 1 &&
              requests.Count(uri => uri == mirror.RefsUrl) == 1,
            "remote bot branch listing falls back to the CNB mirror when GitHub is unreachable");

        primaryOnline = true;
        requests.Clear();
        BotPluginUpdateResult? downloadedMirrorFirst = null;
        BotPluginUpdateResult? downloadedAfterGitHubFailure = null;
        try
        {
            downloadedMirrorFirst = await updater.DownloadLatestAsync(previousCheck: check);
            Check(downloadedMirrorFirst.UsedMirror && downloadedMirrorFirst.Source == "CNB" &&
                  downloadedMirrorFirst.Commit == commit &&
                  File.Exists(Path.Combine(downloadedMirrorFirst.PluginDirectory, "plugin.json")) &&
                  File.Exists(Path.Combine(downloadedMirrorFirst.PluginDirectory, "README.md")) &&
                  File.Exists(Path.Combine(downloadedMirrorFirst.PluginDirectory, "Server", "init.lua")) &&
                  File.Exists(Path.Combine(downloadedMirrorFirst.PluginDirectory, "Shared", "Config.lua")) &&
                  !File.Exists(Path.Combine(downloadedMirrorFirst.PluginDirectory, "data", "settings.txt")) &&
                  !File.Exists(Path.Combine(downloadedMirrorFirst.PluginDirectory, "docs", "installation.md")) &&
                  !File.Exists(Path.Combine(downloadedMirrorFirst.PluginDirectory, "Tests", "fixture.txt")) &&
                  !File.Exists(Path.Combine(downloadedMirrorFirst.PluginDirectory, "LICENSE")) &&
                  requests.Contains(mirror.ArchiveUrl(commit)) &&
                  !requests.Contains(primary.ArchiveUrl(commit)),
                  "a check served by the CNB mirror should keep only supported plugin paths");

            requests.Clear();
            var githubCheck = new BotPluginUpdateCheck(commit, "GitHub", primary.Url);
            downloadedAfterGitHubFailure = await updater.DownloadLatestAsync(previousCheck: githubCheck);
            var primaryArchiveIndex = requests.IndexOf(primary.ArchiveUrl(commit));
            var mirrorArchiveIndex = requests.IndexOf(mirror.ArchiveUrl(commit));
            Check(downloadedAfterGitHubFailure.UsedMirror && downloadedAfterGitHubFailure.Source == "CNB" &&
                  downloadedAfterGitHubFailure.Commit == commit &&
                  File.Exists(Path.Combine(downloadedAfterGitHubFailure.PluginDirectory, "plugin.json")) &&
                  File.Exists(Path.Combine(downloadedAfterGitHubFailure.PluginDirectory, "Server", "init.lua")) &&
                  !File.Exists(Path.Combine(downloadedAfterGitHubFailure.PluginDirectory, "data", "routes.txt")) &&
                  primaryArchiveIndex >= 0 && mirrorArchiveIndex > primaryArchiveIndex,
                "a failed GitHub archive download should retry the same fixed commit on the CNB mirror");
        }
        finally
        {
            foreach (var result in new[] { downloadedMirrorFirst, downloadedAfterGitHubFailure })
            {
                if (result is not null)
                {
                    try { Directory.Delete(result.WorkingDirectory, recursive: true); } catch { }
                }
            }
        }

        var offlineClient = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        var noMirror = new BotPluginUpdater(offlineClient, repositoryUrl: primary.Url, mirrorUrl: "");
        var failed = false;
        try
        {
            await noMirror.CheckForUpdateAsync();
        }
        catch (IOException)
        {
            failed = true;
        }
        finally
        {
            offlineClient.Dispose();
        }
        Check(failed, "a blank bot mirror should disable fallback");
    }

    private static Task BotPluginInstallFailureClassificationTests()
    {
        Check(BotPluginInstallFailureClassifier.Classify(
                  new IOException("The process cannot access the file because it is being used by another process.")) ==
              BotPluginInstallFailureKind.FileInUse,
            "file-in-use errors are classified separately");
        Check(BotPluginInstallFailureClassifier.Classify(
                  new UnauthorizedAccessException("Access to the path is denied.")) ==
              BotPluginInstallFailureKind.AccessDenied,
            "access-denied errors are classified separately");
        Check(BotPluginInstallFailureClassifier.Classify(
                  new AggregateException("Bot plugin installation failed and rollback also failed.",
                      new IOException("The process cannot access the file because it is being used by another process."),
                      new UnauthorizedAccessException("Access to the path is denied."))) ==
              BotPluginInstallFailureKind.RollbackFailed,
            "rollback failures take precedence over nested access errors");
        Check(BotPluginInstallFailureClassifier.Classify(new IOException("A generic file-system failure.")) ==
              BotPluginInstallFailureKind.FileSystemError,
            "other IO errors are classified as file-system failures");
        return Task.CompletedTask;
    }

    private static byte[] BuildBotPluginArchive()
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in new[]
                     {
                         ("plugin.json", "{\"Name\":\"Tonga-Bots\"}\n"),
                         ("README.md", "# Bot plugin\n"),
                         ("Server/init.lua", "-- fixture\n"),
                           ("Shared/Config.lua", "return {}\n"),
                           ("data/settings.txt", "AttackPressure 50\n"),
                           ("data/routes.txt", "route-alpha\n"),
                           ("docs/installation.md", "outside supported paths\n"),
                           ("Tests/fixture.txt", "outside supported paths\n"),
                           ("LICENSE", "outside supported paths\n")
                     })
            {
                var entry = zip.CreateEntry("Tonga-Bots-fixture/" + name);
                using var stream = entry.Open();
                stream.Write(Encoding.UTF8.GetBytes(text));
            }
        }
        return output.ToArray();
    }

    private static async Task BotPluginProgressThrottleTests()
    {
        const string commit = "ffffffffffffffffffffffffffffffffffffffff";
        var primary = BotPluginRepository.Default;
        var archive = BuildPaddedBotPluginArchive(768 * 1024);
        var handler = new StubHandler(request =>
        {
            if (request.RequestUri!.AbsoluteUri != primary.ArchiveUrl(commit))
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            var content = new StreamContent(new DelayedChunkStream(archive, 64 * 1024, 140));
            content.Headers.ContentLength = archive.Length;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        using var client = new HttpClient(handler);
        var updater = new BotPluginUpdater(client, repositoryUrl: primary.Url, mirrorUrl: "");
        var reports = new List<BotPluginUpdateProgress>();
        BotPluginUpdateResult? downloaded = null;
        try
        {
            downloaded = await updater.DownloadLatestAsync(
                new ImmediateProgress<BotPluginUpdateProgress>(reports.Add),
                previousCheck: new BotPluginUpdateCheck(commit, "GitHub", primary.Url));
            var downloadReports = reports
                .Where(progress => progress.Stage == BotPluginUpdateStage.Downloading)
                .ToList();
            Check(downloaded.Commit == commit &&
                  downloadReports.Count is >= 2 and <= 8 &&
                  downloadReports[0].BytesReceived == 0 &&
                  downloadReports[^1].BytesReceived == archive.Length,
                "bot plugin download progress must be time-throttled instead of reporting every read chunk (" +
                downloadReports.Count + " reports for " + archive.Length / (64 * 1024) + " chunks)");
        }
        finally
        {
            if (downloaded is not null)
            {
                try { Directory.Delete(downloaded.WorkingDirectory, recursive: true); } catch { }
            }
        }
    }

    private static byte[] BuildPaddedBotPluginArchive(int paddingBytes)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in new[]
                     {
                         ("plugin.json", "{\"Name\":\"Tonga-Bots\"}\n"),
                         ("README.md", "# Bot plugin\n"),
                         ("Server/init.lua", "-- fixture\n"),
                         ("Shared/Config.lua", "return {}\n")
                     })
            {
                var entry = zip.CreateEntry("Tonga-Bots-fixture/" + name);
                using var stream = entry.Open();
                stream.Write(Encoding.UTF8.GetBytes(text));
            }

            var padding = zip.CreateEntry(
                "Tonga-Bots-fixture/Server/padding.bin", CompressionLevel.NoCompression);
            using var paddingStream = padding.Open();
            paddingStream.Write(RandomNumberGenerator.GetBytes(paddingBytes));
        }
        return output.ToArray();
    }

    private static Task BotPluginRepositoryLegacyMigrationTests()
    {
        var root = Path.Combine(Path.GetTempPath(),
            "TongaPilotBotRepositoryMigration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "settings.json");
            File.WriteAllText(path, "{\"botPluginRepositoryUrl\":\"" +
                BotPluginRepository.LegacyDefaultUrl + "\"}");
            var migrated = LauncherSettings.Load(path);
            Check(migrated.BotPluginRepositoryUrl == BotPluginRepository.DefaultUrl &&
                  migrated.BotPluginRepositoryMigrated,
                "the legacy default bot repository must migrate to the current official repository");

            migrated.Save(path);
            var reloaded = LauncherSettings.Load(path);
            Check(reloaded.BotPluginRepositoryUrl == BotPluginRepository.DefaultUrl &&
                  reloaded.BotPluginRepositoryMigrated,
                "the migrated repository and marker must persist");

            foreach (var legacy in new[]
                     {
                         "MarneBF/Tonga-Bots",
                         "https://github.com/marnebf/tonga-bots.git/"
                     })
            {
                File.WriteAllText(path,
                    "{\"botPluginRepositoryUrl\":\"" + legacy + "\"}");
                Check(LauncherSettings.Load(path).BotPluginRepositoryUrl == BotPluginRepository.DefaultUrl,
                    "legacy shorthand, casing and suffix variants must migrate");
            }

            foreach (var kept in new[]
                     {
                         "https://github.com/TestFork/Tonga-Bots",
                         "https://cnb.cool/dm_tomhe/Tonga-Bots",
                         BotPluginRepository.DefaultUrl
                     })
            {
                File.WriteAllText(path,
                    "{\"botPluginRepositoryUrl\":\"" + kept + "\"}");
                var loaded = LauncherSettings.Load(path);
                Check(loaded.BotPluginRepositoryUrl == kept && loaded.BotPluginRepositoryMigrated,
                    "custom, mirror and current official repositories must not be rewritten");
            }

            File.WriteAllText(path, "{\"botPluginRepositoryUrl\":\"" +
                BotPluginRepository.LegacyDefaultUrl + "\",\"botPluginRepositoryMigrated\":true}");
            Check(LauncherSettings.Load(path).BotPluginRepositoryUrl == BotPluginRepository.LegacyDefaultUrl,
                "a marked settings file must keep an explicit choice of the legacy repository");

            File.WriteAllText(path, "{}");
            Check(LauncherSettings.Load(path).BotPluginRepositoryUrl == BotPluginRepository.DefaultUrl,
                "settings without the repository field must use the current official repository");
            Check(LauncherSettings.Load(path).BotPluginMirrorUrl == BotPluginRepository.DefaultCnbMirrorUrl,
                "old official bot settings without a mirror field should use the default CNB mirror");
            Check(LauncherSettings.Load(path).BotPluginBranch == BotPluginBranchPolicy.DefaultBranch,
                "old settings without a bot branch field must use main");
            File.WriteAllText(path, "{\"botPluginBranch\":\"dev/bot-branch\"}");
            Check(LauncherSettings.Load(path).BotPluginBranch == "dev/bot-branch",
                "a valid bot branch setting must persist");
            File.WriteAllText(path, "{\"botPluginBranch\":\"bad branch\"}");
            Check(LauncherSettings.Load(path).BotPluginBranch == BotPluginBranchPolicy.DefaultBranch,
                "an invalid bot branch setting must normalize to main");
            var branchSettings = new LauncherSettings { BotPluginBranch = "refs/heads/dev/bot-branch" };
            branchSettings.Save(path);
            Check(LauncherSettings.Load(path).BotPluginBranch == "dev/bot-branch",
                "saved bot branch settings use the canonical branch name");

            File.WriteAllText(path,
                "{\"botPluginRepositoryUrl\":\"https://github.com/TestFork/Tonga-Bots\"}");
            Check(LauncherSettings.Load(path).BotPluginMirrorUrl.Length == 0,
                "a custom primary bot repository must not inherit the official CNB mirror");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        return Task.CompletedTask;
    }

    private sealed class RepositoryRefHandler(string commit, List<string> requests) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            requests.Add(request.RequestUri?.ToString() ?? string.Empty);
            var line = commit + " refs/heads/main\n";
            var body = "001e# service=git-upload-pack\n0000" + (line.Length + 4).ToString("x4") + line;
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
            Check(result.PluginRemoved && result.ModListChanged && result.BackupDirectory is not null &&
                  Directory.Exists(result.BackupDirectory) && !Directory.Exists(target),
                "uninstall removes the active plugin and reports its backup");
            var backupPlugin = Path.Combine(result.BackupDirectory!, "Plugin");
            Check(File.ReadAllText(Path.Combine(backupPlugin, "Shared", "Config.lua")) == "-- custom admins\n" &&
                  File.ReadAllText(Path.Combine(backupPlugin, "data", "settings.txt")) == "AttackPressure 70\n" &&
                  File.ReadAllBytes(Path.Combine(result.BackupDirectory!, "modlist.txt")).SequenceEqual(originalModlist),
                "uninstall backs up plugin data and the original modlist");
            Check(File.ReadAllText(modlist) == "Other-Mod\r\n# keep comment\r\n\r\n",
                "uninstall removes every Tonga-Bots entry and preserves other modlist lines");
            var after = BotPluginInstaller.InspectTarget(instance);
            Check(!after.PluginDirectoryExists && !after.BotEnabled, "uninstall leaves the target unregistered");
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

    private static void WritePluginFixture(string directory, string init, string commands, bool includeIntegration)
    {
        WriteFile(directory, "plugin.json", "{\"Name\":\"Tonga-Bots\"}\n");
        WriteFile(directory, "README.md", "# Bot plugin\n");
        WriteFile(directory, "Server/init.lua", init);
        WriteFile(directory, "Server/Commands.lua", commands);
        WriteFile(directory, "Shared/Config.lua", "return { MaxBots = 64 }\n");
        if (includeIntegration)
        {
            WriteFile(directory, "Server/LauncherBridge.lua",
                "local Behavior = require('Behavior')\n" +
                "local requestFile, responseFile = \"tpv-request.txt\", \"tpv-response.txt\"\n" +
                "function snapshot() return \"global.AttackPressure=50\" end\n" +
                "function Bridge.Update() end\nBehavior.Set()\nBehavior.Refresh()\n" +
                "Commands.SaveBehavior() Commands.BeginLauncherSession() respond() global. team\n" +
                "local removed = BotManager.RemoveCount(count, team)\n");
            WriteFile(directory, "Server/BotManager.lua", "function BotManager.RemoveCount(count, team) end\n");
            WriteFile(directory, "Server/Behavior.lua", BehaviorFixtureText());
            WriteFile(directory, "Server/Commands.lua",
                "function Commands.BeginLauncherSession() end\ntpv-launch-session.txt\n");
        }
    }

    private static string BehaviorFixtureText() =>
        "Behavior.Keys = { \"AttackPressure\", \"BattleAttraction\", \"EngagementDistance\", " +
        "\"FlankingAbility\", \"DefenseCommitment\", \"ObjectiveDiscipline\", \"SquadCohesion\", " +
        "\"Awareness\", \"ReactionSpeed\", \"Marksmanship\", \"CoverDiscipline\", \"ReviveWillingness\", " +
        "\"ResupplyWillingness\", \"EngineeringWillingness\", \"AntiVehicleWillingness\", " +
        "\"VehicleUtilization\", \"RespawnDelay\", \"GiveUpSeconds\", \"SquadSpawnChance\", \"DefaultOrder\" }\n" +
        "function Behavior.Key() end\nfunction Behavior.Parse() end\n" +
        "function Behavior.Set() end\nfunction Behavior.Refresh() end\n" +
        "function Behavior.Value() end\nfunction Behavior.Override() end\n";

    private static void WriteFile(string root, string relative, string text)
    {
        var path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }
}
