using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static Task LauncherSemanticVersionAndRepository()
    {
        Check(LauncherSemanticVersion.TryParse("v1.2.3", out var version) &&
              version == new LauncherSemanticVersion(1, 2, 3, null),
            "a v-prefixed semantic version should parse");
        Check(version.CompareTo(LauncherSemanticVersion.Parse("1.2.2")) > 0 &&
              version.CompareTo(LauncherSemanticVersion.Parse("1.2.3+build.5")) == 0 &&
              LauncherSemanticVersion.Parse("1.2.3-beta.1").CompareTo(version) < 0 &&
              LauncherSemanticVersion.Parse("1.2.3-beta.2").CompareTo(
                  LauncherSemanticVersion.Parse("1.2.3-beta.1")) > 0,
            "semantic version ordering should ignore build metadata and compare prereleases");
        Check(!LauncherSemanticVersion.TryParse("1.2", out _) &&
              !LauncherSemanticVersion.TryParse("1.2.3.4", out _) &&
              !LauncherSemanticVersion.TryParse("1.2.-3", out _),
            "invalid semantic versions should be rejected");

        Check(LauncherUpdateRepository.TryParse("OldCat-CN/Tonga-Pilot", out var shorthand) &&
              shorthand!.Url == LauncherUpdateRepository.DefaultUrl,
            "owner/repo should resolve to the official GitHub repository");
        Check(LauncherUpdateRepository.TryParse(
                  "https://github.com/OldCat-CN/Tonga-Pilot.git", out var gitUrl) &&
              gitUrl!.OwnerRepository == "OldCat-CN/Tonga-Pilot",
            "a GitHub repository URL with .git should normalize");
        Check(!LauncherUpdateRepository.TryParse("https://cnb.cool/OldCat-CN/Tonga-Pilot", out _) &&
              !LauncherUpdateRepository.TryParse("http://github.com/OldCat-CN/Tonga-Pilot", out _) &&
              !LauncherUpdateRepository.TryParse("https://github.com/OldCat-CN/Tonga-Pilot/releases", out _) &&
              !LauncherUpdateRepository.TryParse("https://github.com/OldCat-CN/Tonga-Pilot?token=x", out _),
            "non-GitHub, insecure, extra-path and query repositories should be rejected");
        return Task.CompletedTask;
    }

    private static Task LauncherUpdateManifestValidation()
    {
        var runtimeHash = new string('A', 64);
        var assetHash = new string('B', 64);
        var json = BuildLauncherUpdateManifestJson("1.0.1", "v1.0.1", runtimeHash, assetHash, "# notes\n- item");
        var manifest = LauncherReleaseManifest.Parse(json);
        Check(manifest.Version == LauncherSemanticVersion.Parse("1.0.1") &&
              manifest.Tag == "v1.0.1" &&
              manifest.Notes.Contains("item", StringComparison.Ordinal) &&
              manifest.FindAsset("framework-dependent")?.FileName == "update.zip" &&
              manifest.FindAsset("self-contained") is null,
            "a valid update manifest should parse and select assets by flavor");
        Check(!LauncherReleaseManifest.TryParseSafe(
                  json.Replace("\"schemaVersion\":1", "\"schemaVersion\":2"), out _),
            "an unknown schema should be rejected");
        Check(!LauncherReleaseManifest.TryParseSafe(
                  json.Replace("\"tag\":\"v1.0.1\"", "\"tag\":\"v9.9.9\""), out _),
            "a mismatched tag should be rejected");
        Check(!LauncherReleaseManifest.TryParseSafe(
                  json.Replace("\"update.zip\"", "\"../update.zip\""), out _),
            "an asset file with path segments should be rejected");
        return Task.CompletedTask;
    }

    private static async Task LauncherUpdateClientDownload()
    {
        var payload = Encoding.UTF8.GetBytes("verified update package");
        var assetHash = Convert.ToHexString(SHA256.HashData(payload));
        var runtimeHash = new string('C', 64);
        var json = BuildLauncherUpdateManifestJson("1.0.1", "v1.0.1", runtimeHash, assetHash, "notes")
            .Replace("update.zip", "Tonga-Pilot-1.0.1-win-x64-framework-dependent.zip");
        var repository = LauncherUpdateRepository.Default;
        var manifest = LauncherReleaseManifest.Parse(json);
        var asset = manifest.FindAsset("framework-dependent")!;
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotUpdateDownload-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var manifestUpdatedAt = new DateTimeOffset(2026, 12, 23, 17, 12, 20, TimeSpan.Zero);
            var handler = new StubHandler(request =>
            {
                if (request.RequestUri!.AbsoluteUri == repository.ManifestUrl)
                {
                    var response = JsonResponse(json);
                    response.Content.Headers.LastModified = manifestUpdatedAt;
                    return response;
                }
                if (request.RequestUri.AbsoluteUri == repository.AssetUrl(manifest.Tag, asset.FileName))
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });
            using var client = new HttpClient(handler);
            var updateClient = new LauncherUpdateClient(client, repository);
            var check = await updateClient.FetchLatestAsync();
            Check(check.Manifest.Version == manifest.Version &&
                  check.ManifestUpdatedAtUtc == manifestUpdatedAt,
                "manifest fetch should use the latest-release URL and expose the manifest Last-Modified time");

            var destination = Path.Combine(root, asset.FileName);
            await updateClient.DownloadAndVerifyAsync(manifest, asset, destination);
            Check(File.Exists(destination) &&
                  File.ReadAllBytes(destination).AsSpan().SequenceEqual(payload),
                "download should write the verified package atomically");

            var badManifest = LauncherReleaseManifest.Parse(
                json.Replace(assetHash, new string('D', 64)));
            var badAsset = badManifest.FindAsset("framework-dependent")!;
            var failed = false;
            try
            {
                await updateClient.DownloadAndVerifyAsync(badManifest, badAsset,
                    Path.Combine(root, "bad.zip"));
            }
            catch (InvalidDataException)
            {
                failed = true;
            }
            Check(failed && !File.Exists(Path.Combine(root, "bad.zip")) &&
                  !File.Exists(Path.Combine(root, "bad.zip.part")),
                "a SHA-256 mismatch should fail and remove the partial file");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static Task LauncherUpdatePackageExtraction()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotUpdatePackage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var runtime = Encoding.UTF8.GetBytes("runtime payload");
            var runtimeHash = Convert.ToHexString(SHA256.HashData(runtime));
            var testExecutable = File.ReadAllBytes(Environment.ProcessPath!);
            var executableVersion = LauncherSemanticVersion.Parse(
                FileVersionInfo.GetVersionInfo(Environment.ProcessPath!).ProductVersion);
            var archivePath = Path.Combine(root, "package.zip");
            using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
            {
                AddZipEntry(archive, "TongaPilotLauncher.exe", testExecutable);
                AddZipEntry(archive, "Tonga.dll", runtime);
                AddZipEntry(archive, "bots/readme.txt", Encoding.UTF8.GetBytes("bot content"));
                AddZipEntry(archive, "settings.json", Encoding.UTF8.GetBytes("must not be extracted"));
            }

            var manifest = new LauncherReleaseManifest(
                1,
                executableVersion,
                "v" + executableVersion,
                runtimeHash,
                string.Empty,
                new[] { new LauncherReleaseAsset("framework-dependent", "package.zip", archivePath.Length, new string('A', 64)) });
            var extracted = LauncherUpdatePackage.Extract(archivePath, Path.Combine(root, "staging"), manifest);
            Check(extracted.Any(file => file.RelativePath == "TongaPilotLauncher.exe") &&
                  extracted.Any(file => file.RelativePath == "Tonga.dll") &&
                  extracted.All(file => file.RelativePath != "settings.json") &&
                  extracted.All(file => !file.RelativePath.StartsWith("bots/", StringComparison.Ordinal)) &&
                  extracted.First(file => file.RelativePath == "Tonga.dll").Sha256 == runtimeHash,
                "safe package extraction should include release files and skip user-managed data and the bot plugin tree");

            var wrongVersion = new LauncherReleaseManifest(
                1,
                new LauncherSemanticVersion(
                    executableVersion.Major, executableVersion.Minor, executableVersion.Patch + 1, null),
                "v" + executableVersion.Major + "." + executableVersion.Minor + "." + (executableVersion.Patch + 1),
                runtimeHash,
                string.Empty,
                manifest.Assets);
            var versionRejected = false;
            try
            {
                LauncherUpdatePackage.Extract(archivePath, Path.Combine(root, "wrong-version"), wrongVersion);
            }
            catch (InvalidDataException)
            {
                versionRejected = true;
            }
            Check(versionRejected, "an executable version mismatch should be rejected");

            var unsafeArchive = Path.Combine(root, "unsafe.zip");
            using (var archive = ZipFile.Open(unsafeArchive, ZipArchiveMode.Create))
                AddZipEntry(archive, "../outside.txt", Encoding.UTF8.GetBytes("bad"));
            var rejected = false;
            try
            {
                LauncherUpdatePackage.Extract(unsafeArchive, Path.Combine(root, "unsafe"), manifest);
            }
            catch (InvalidDataException)
            {
                rejected = true;
            }
            Check(rejected, "path traversal entries must be rejected");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static Task LauncherUpdateApplierApplyAndRollback()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotUpdateApply-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var install = Path.Combine(root, "install");
            var staging = Path.Combine(root, "staging");
            Directory.CreateDirectory(install);
            Directory.CreateDirectory(staging);
            File.WriteAllText(Path.Combine(install, "TongaPilotLauncher.exe"), "old executable");
            File.WriteAllText(Path.Combine(install, "app.txt"), "old app");
            File.WriteAllText(Path.Combine(staging, "TongaPilotLauncher.exe"), "new executable");
            File.WriteAllText(Path.Combine(staging, "app.txt"), "new app");
            var plan = BuildLauncherUpdatePlan(install, staging);
            var planPath = Path.Combine(root, "apply-plan.json");
            plan.Save(planPath);
            plan = LauncherUpdatePlan.Load(planPath);
            var outcome = LauncherUpdateApplier.Apply(plan);
            Check(outcome.Success &&
                  File.ReadAllText(Path.Combine(install, "TongaPilotLauncher.exe")) == "new executable" &&
                  File.ReadAllText(Path.Combine(install, "app.txt")) == "new app" &&
                  !Directory.EnumerateDirectories(install, ".TongaPilot-update-backup-*").Any(),
                "a verified update should replace the executable and package files");

            var rollbackInstall = Path.Combine(root, "rollback-install");
            var rollbackStaging = Path.Combine(root, "rollback-staging");
            Directory.CreateDirectory(rollbackInstall);
            Directory.CreateDirectory(rollbackStaging);
            File.WriteAllText(Path.Combine(rollbackInstall, "TongaPilotLauncher.exe"), "old executable");
            File.WriteAllText(Path.Combine(rollbackInstall, "app.txt"), "old app");
            File.WriteAllText(Path.Combine(rollbackStaging, "TongaPilotLauncher.exe"), "new executable");
            File.WriteAllText(Path.Combine(rollbackStaging, "app.txt"), "new app");
            var rollbackPlan = BuildLauncherUpdatePlan(rollbackInstall, rollbackStaging);
            using (var locked = new FileStream(
                       Path.Combine(rollbackInstall, "TongaPilotLauncher.exe"),
                       FileMode.Open,
                       FileAccess.ReadWrite,
                       FileShare.None))
            {
                var failed = LauncherUpdateApplier.Apply(rollbackPlan);
                Check(!failed.Success &&
                      File.ReadAllText(Path.Combine(rollbackInstall, "app.txt")) == "old app",
                    "a failed replacement should roll back files already replaced");
            }
            Check(File.ReadAllText(Path.Combine(rollbackInstall, "TongaPilotLauncher.exe")) == "old executable",
                "a locked executable should remain unchanged after rollback");

            var downloads = Path.Combine(root, "updates", "downloads");
            var cleanupStaging = Path.Combine(root, "updates", "staging");
            Directory.CreateDirectory(downloads);
            Directory.CreateDirectory(cleanupStaging);
            File.WriteAllText(Path.Combine(downloads, "package.zip.part"), "partial");
            File.WriteAllText(Path.Combine(cleanupStaging, "apply-plan.json"), "plan");
            LauncherUpdateStorage.Cleanup(downloads, cleanupStaging);
            Check(!Directory.Exists(downloads) && !Directory.Exists(cleanupStaging),
                "update cache cleanup should remove only the updater download/staging folders");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static Task LauncherUpdateSettingsFields()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotUpdateSettings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "settings.json");
            var settings = new LauncherSettings
            {
                LauncherUpdateRepositoryUrl = "https://github.com/example/Tonga-Pilot",
                AutoCheckLauncherUpdates = false
            };
            settings.Save(path);
            var loaded = LauncherSettings.Load(path);
            Check(loaded.LauncherUpdateRepositoryUrl == "https://github.com/example/Tonga-Pilot" &&
                  !loaded.AutoCheckLauncherUpdates,
                "launcher update settings did not round-trip");
            var defaults = new LauncherSettings();
            Check(defaults.LauncherUpdateRepositoryUrl == LauncherUpdateRepository.DefaultUrl &&
                  defaults.AutoCheckLauncherUpdates,
                "launcher update settings should default to the official repository and auto-check");

            File.WriteAllText(path, "{\"launcherUpdateRepositoryUrl\":\"https://cnb.cool/example/Tonga-Pilot\"}");
            Check(LauncherSettings.Load(path).LauncherUpdateRepositoryUrl == LauncherUpdateRepository.DefaultUrl,
                "an unsupported launcher update repository should fall back to the official repository");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        return Task.CompletedTask;
    }

    private static string BuildLauncherUpdateManifestJson(
        string version,
        string tag,
        string runtimeHash,
        string assetHash,
        string notes)
    {
        var escapedNotes = notes
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r\n", "\\n", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
        return "{" +
               $"\"schemaVersion\":1,\"version\":\"{version}\",\"tag\":\"{tag}\"," +
               $"\"runtimeSha256\":\"{runtimeHash}\",\"notes\":\"{escapedNotes}\"," +
               "\"assets\":[{\"flavor\":\"framework-dependent\",\"file\":\"update.zip\"," +
               $"\"size\":{Encoding.UTF8.GetByteCount("verified update package")},\"sha256\":\"{assetHash}\"}}]}}";
    }

    private static LauncherUpdatePlan BuildLauncherUpdatePlan(string install, string staging)
    {
        var plan = new LauncherUpdatePlan
        {
            SourceVersion = "1.1.6",
            TargetVersion = "1.1.7",
            RepositoryUrl = LauncherUpdateRepository.DefaultUrl,
            Flavor = "framework-dependent",
            RuntimeSha256 = new string('A', 64),
            AssetFileName = "package.zip",
            AssetSha256 = new string('B', 64),
            InstallDirectory = install,
            StagingDirectory = staging,
            ParentProcessId = 0,
            ResultPath = Path.Combine(install, "update-result.json"),
            Files = new List<LauncherUpdatePlanFile>
            {
                new()
                {
                    Path = "TongaPilotLauncher.exe",
                    Size = new FileInfo(Path.Combine(staging, "TongaPilotLauncher.exe")).Length,
                    Sha256 = Convert.ToHexString(SHA256.HashData(
                        File.ReadAllBytes(Path.Combine(staging, "TongaPilotLauncher.exe"))))
                },
                new()
                {
                    Path = "app.txt",
                    Size = new FileInfo(Path.Combine(staging, "app.txt")).Length,
                    Sha256 = Convert.ToHexString(SHA256.HashData(
                        File.ReadAllBytes(Path.Combine(staging, "app.txt"))))
                }
            }
        };
        plan.Validate();
        return plan;
    }

    private static void AddZipEntry(ZipArchive archive, string name, byte[] content)
    {
        var entry = archive.CreateEntry(name);
        using var stream = entry.Open();
        stream.Write(content);
    }
}
