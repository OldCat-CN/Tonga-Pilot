using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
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
        var chineseNotes = manifest.ResolveNotes(LauncherLocalization.SimplifiedChinese);
        var englishNotes = manifest.ResolveNotes(LauncherLocalization.English);
        Check(manifest.SchemaVersion == LauncherReleaseManifest.LegacySchemaVersion &&
              manifest.Version == LauncherSemanticVersion.Parse("1.0.1") &&
              manifest.Tag == "v1.0.1" &&
              chineseNotes.Text.Contains("item", StringComparison.Ordinal) &&
              !chineseNotes.IsFallback &&
              englishNotes.Text == chineseNotes.Text &&
              englishNotes.IsFallback &&
              manifest.FindAsset("framework-dependent")?.FileName == "update.zip" &&
              manifest.FindAsset("self-contained") is null,
            "a valid schema 1 update manifest should parse, fall back for missing translations and select assets by flavor");
        Check(!LauncherReleaseManifest.TryParseSafe(
                  json.Replace("\"schemaVersion\":1", "\"schemaVersion\":3"), out _),
            "an unknown schema should be rejected");
        Check(!LauncherReleaseManifest.TryParseSafe(
                  json.Replace("\"tag\":\"v1.0.1\"", "\"tag\":\"v9.9.9\""), out _),
            "a mismatched tag should be rejected");
        Check(!LauncherReleaseManifest.TryParseSafe(
                  json.Replace("\"update.zip\"", "\"../update.zip\""), out _),
            "an asset file with path segments should be rejected");

        var notesI18n = "{\"zh-CN\":\"中文说明\",\"en-US\":\"English notes\"}";
        var localizedV1 = LauncherReleaseManifest.Parse(BuildLauncherUpdateManifestJson(
            "1.0.1", "v1.0.1", runtimeHash, assetHash, "中文说明",
            schemaVersion: LauncherReleaseManifest.LegacySchemaVersion,
            notesI18nJson: notesI18n));
        Check(localizedV1.ResolveNotes(LauncherLocalization.English).Text == "English notes" &&
              !localizedV1.ResolveNotes(LauncherLocalization.English).IsFallback,
            "schema 1 should accept localized notes alongside the legacy field");
        var localizedV2 = LauncherReleaseManifest.Parse(BuildLauncherUpdateManifestJson(
            "1.0.1", "v1.0.1", runtimeHash, assetHash, string.Empty,
            schemaVersion: LauncherReleaseManifest.LocalizedSchemaVersion,
            notesI18nJson: notesI18n));
        Check(localizedV2.SchemaVersion == LauncherReleaseManifest.LocalizedSchemaVersion &&
              localizedV2.LegacyNotes.Length == 0 &&
              localizedV2.ResolveNotes(LauncherLocalization.SimplifiedChinese).Text == "中文说明" &&
              localizedV2.ResolveNotes(LauncherLocalization.English).Text == "English notes",
            "schema 2 should parse notesI18n without the legacy notes field");
        Check(!LauncherReleaseManifest.TryParseSafe(BuildLauncherUpdateManifestJson(
                  "1.0.1", "v1.0.1", runtimeHash, assetHash, string.Empty,
                  schemaVersion: LauncherReleaseManifest.LocalizedSchemaVersion), out _),
            "schema 2 without notesI18n should be rejected");
        Check(!LauncherReleaseManifest.TryParseSafe(
                  BuildLauncherUpdateManifestJson(
                      "1.0.1", "v1.0.1", runtimeHash, assetHash, "legacy",
                      schemaVersion: LauncherReleaseManifest.LocalizedSchemaVersion,
                      notesI18nJson: notesI18n).Replace(
                      "\"assets\"",
                      "\"notes\":\"legacy\",\"assets\"",
                      StringComparison.Ordinal),
                  out _),
            "schema 2 with the legacy notes field should be rejected");
        return Task.CompletedTask;
    }

    private static Task LauncherUpdateNotesLocalization()
    {
        var runtimeHash = new string('A', 64);
        var assetHash = new string('B', 64);
        var legacyOnly = LauncherReleaseManifest.Parse(BuildLauncherUpdateManifestJson(
            "1.0.1", "v1.0.1", runtimeHash, assetHash, "旧版中文说明"));
        Check(legacyOnly.ResolveNotes(LauncherLocalization.SimplifiedChinese) is
                  { Text: "旧版中文说明", Language: "zh-CN", IsFallback: false },
            "Chinese UI should use the legacy notes without a fallback notice");

        var legacyEnglish = legacyOnly.ResolveNotes(LauncherLocalization.English);
        Check(legacyEnglish.Text == "旧版中文说明" &&
              legacyEnglish.Language == LauncherLocalization.SimplifiedChinese &&
              legacyEnglish.IsFallback,
            "English UI should fall back to legacy Chinese notes with a fallback notice");

        var localized = LauncherReleaseManifest.Parse(BuildLauncherUpdateManifestJson(
            "1.0.1", "v1.0.1", runtimeHash, assetHash, "旧版中文说明",
            notesI18nJson: "{\"zh-CN\":\"中文说明\",\"en-US\":\"English notes\"}"));
        var english = localized.ResolveNotes("en");
        Check(english.Text == "English notes" && !english.IsFallback &&
              localized.ResolveNotes(LauncherLocalization.SimplifiedChinese).Text == "中文说明",
            "localized notes should follow the requested UI language, including language aliases");
        var emptyEnglish = LauncherReleaseManifest.Parse(BuildLauncherUpdateManifestJson(
            "1.0.1", "v1.0.1", runtimeHash, assetHash, "旧版中文说明",
            notesI18nJson: "{\"zh-CN\":\"中文\",\"en-US\":\"\"}"));
        Check(emptyEnglish.ResolveNotes(LauncherLocalization.English) is
                  { Text: "中文", IsFallback: true },
            "an empty translation should fall back to localized Chinese notes");

        var v2EnglishOnly = LauncherReleaseManifest.Parse(BuildLauncherUpdateManifestJson(
            "1.0.1", "v1.0.1", runtimeHash, assetHash, string.Empty,
            schemaVersion: LauncherReleaseManifest.LocalizedSchemaVersion,
            notesI18nJson: "{\"en-US\":\"English only\"}"));
        Check(v2EnglishOnly.ResolveNotes(LauncherLocalization.SimplifiedChinese) is
                  { Text: "English only", Language: "en-US", IsFallback: true } &&
              v2EnglishOnly.ResolveNotes(LauncherLocalization.English) is
                  { Text: "English only", IsFallback: false },
            "schema 2 should fall back to another available language when the requested one is absent");

        var noNotes = LauncherReleaseManifest.Parse(BuildLauncherUpdateManifestJson(
            "1.0.1", "v1.0.1", runtimeHash, assetHash, string.Empty));
        var none = noNotes.ResolveNotes(LauncherLocalization.English);
        Check(!none.HasText && !none.IsFallback,
            "missing notes should not show a language fallback notice");

        Check(!LauncherReleaseManifest.TryParseSafe(BuildLauncherUpdateManifestJson(
                  "1.0.1", "v1.0.1", runtimeHash, assetHash, string.Empty,
                  schemaVersion: LauncherReleaseManifest.LocalizedSchemaVersion,
                  notesI18nJson: "{\"en-US\":\"one\",\"EN-us\":\"two\"}"), out _),
            "duplicate localized note languages should be rejected");
        Check(!LauncherReleaseManifest.TryParseSafe(BuildLauncherUpdateManifestJson(
                  "1.0.1", "v1.0.1", runtimeHash, assetHash, string.Empty,
                  schemaVersion: LauncherReleaseManifest.LocalizedSchemaVersion,
                  notesI18nJson: "[]"), out _),
            "notesI18n must be an object");
        Check(!LauncherReleaseManifest.TryParseSafe(BuildLauncherUpdateManifestJson(
                  "1.0.1", "v1.0.1", runtimeHash, assetHash, string.Empty,
                  schemaVersion: LauncherReleaseManifest.LocalizedSchemaVersion,
                  notesI18nJson: "{\"en-US\":\"" +
                      new string('x', LauncherReleaseManifest.MaxNotesCharacters + 1) + "\"}"), out _),
            "a localized note over the character limit should be rejected");
        var tooManyLanguages = string.Join(",", Enumerable.Range(0, LauncherReleaseManifest.MaxNotesLanguages + 1)
            .Select(index => $"\"l{index}\":\"notes\""));
        Check(!LauncherReleaseManifest.TryParseSafe(BuildLauncherUpdateManifestJson(
                  "1.0.1", "v1.0.1", runtimeHash, assetHash, string.Empty,
                  schemaVersion: LauncherReleaseManifest.LocalizedSchemaVersion,
                  notesI18nJson: "{" + tooManyLanguages + "}"), out _),
            "too many localized note languages should be rejected");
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

    private static async Task LauncherUpdateManifestCache()
    {
        var runtimeHash = new string('A', 64);
        var assetHash = new string('B', 64);
        var manifestJson = BuildLauncherUpdateManifestJson(
            "1.0.1", "v1.0.1", runtimeHash, assetHash, "cached release notes");
        var manifest = LauncherReleaseManifest.Parse(manifestJson);
        var repository = LauncherUpdateRepository.Default;
        var otherRepository = LauncherUpdateRepository.Resolve("https://github.com/example/Tonga-Pilot");
        var updatedAt = new DateTimeOffset(2026, 12, 26, 8, 30, 0, TimeSpan.Zero);
        var cachedAt = new DateTimeOffset(2026, 12, 26, 8, 31, 0, TimeSpan.Zero);
        const string etag = "\"manifest-1\"";
        var entry = new LauncherUpdateCacheEntry(
            repository.Url, manifest, manifestJson, updatedAt, etag, cachedAt);
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotUpdateCache-" + Guid.NewGuid().ToString("N"));
        var updates = Path.Combine(root, "updates");
        var cachePath = Path.Combine(updates, "manifest-cache.json");
        Directory.CreateDirectory(root);
        try
        {
            Check(LauncherUpdateCache.TrySave(cachePath, entry),
                "the validated update manifest cache should be saved");
            var loaded = LauncherUpdateCache.TryLoad(cachePath, repository);
            Check(loaded is not null &&
                  loaded.RepositoryUrl == repository.Url &&
                  loaded.Manifest.Version == manifest.Version &&
                  loaded.ManifestJson == manifestJson &&
                  loaded.ManifestUpdatedAtUtc == updatedAt &&
                  loaded.ETag == etag &&
                  loaded.CachedAtUtc == cachedAt &&
                  loaded.Manifest.ResolveNotes(LauncherLocalization.SimplifiedChinese).Text ==
                      "cached release notes",
                "the saved update manifest cache should round-trip with its validators and release notes");
            Check(LauncherUpdateCache.TryLoad(cachePath, otherRepository) is null,
                "a cache from another update repository should not be displayed");

            var downloads = Path.Combine(updates, "downloads");
            var staging = Path.Combine(updates, "staging");
            Directory.CreateDirectory(downloads);
            Directory.CreateDirectory(staging);
            File.WriteAllText(Path.Combine(downloads, "partial.zip.part"), "partial");
            File.WriteAllText(Path.Combine(staging, "plan.json"), "plan");
            LauncherUpdateStorage.Cleanup(downloads, staging);
            Check(!Directory.Exists(downloads) && !Directory.Exists(staging) &&
                  File.Exists(cachePath) && LauncherUpdateCache.TryLoad(cachePath, repository) is not null,
                "update cleanup should remove only downloads and staging and preserve the manifest cache");

            var corruptPath = Path.Combine(root, "corrupt-cache.json");
            File.WriteAllText(corruptPath, "{");
            Check(LauncherUpdateCache.TryLoad(corruptPath, repository) is null,
                "a corrupt update manifest cache should be treated as a cache miss");
            File.WriteAllText(corruptPath, "{\"schemaVersion\":99,\"repositoryUrl\":\"" + repository.Url +
                                           "\",\"manifestJson\":\"{}\"}");
            Check(LauncherUpdateCache.TryLoad(corruptPath, repository) is null,
                "an unknown update manifest cache schema should be rejected");

            var firstCheck = new LauncherUpdateCheckResult(
                manifest, updatedAt, etag, manifestJson, IsNotModified: false);
            Check(LauncherUpdateCache.Classify(null, firstCheck) == LauncherUpdateCacheChange.NoCache,
                "the first validated manifest should populate the cache");
            Check(LauncherUpdateCache.Classify(entry, firstCheck) == LauncherUpdateCacheChange.Unchanged,
                "an identical manifest should not replace the cache");
            Check(LauncherUpdateCache.Classify(entry, firstCheck with { IsNotModified = true }) ==
                  LauncherUpdateCacheChange.Unchanged,
                "a not-modified response should reuse the cache");

            var correctedJson = BuildLauncherUpdateManifestJson(
                "1.0.1", "v1.0.1", runtimeHash, assetHash, "corrected release notes");
            var corrected = new LauncherUpdateCheckResult(
                LauncherReleaseManifest.Parse(correctedJson),
                updatedAt.AddMinutes(1),
                "\"manifest-1b\"",
                correctedJson,
                IsNotModified: false);
            Check(LauncherUpdateCache.Classify(entry, corrected) == LauncherUpdateCacheChange.Updated,
                "corrected notes for the same release version should replace the cached notes");

            var newerJson = BuildLauncherUpdateManifestJson(
                "1.0.2", "v1.0.2", runtimeHash, assetHash, "new release notes");
            var newer = new LauncherUpdateCheckResult(
                LauncherReleaseManifest.Parse(newerJson),
                updatedAt.AddDays(1),
                "\"manifest-2\"",
                newerJson,
                IsNotModified: false);
            Check(LauncherUpdateCache.Classify(entry, newer) == LauncherUpdateCacheChange.Updated,
                "a newer release should replace the cached manifest");

            var olderJson = BuildLauncherUpdateManifestJson(
                "1.0.0", "v1.0.0", runtimeHash, assetHash, "older release notes");
            var older = new LauncherUpdateCheckResult(
                LauncherReleaseManifest.Parse(olderJson),
                updatedAt.AddDays(-1),
                "\"manifest-0\"",
                olderJson,
                IsNotModified: false);
            Check(LauncherUpdateCache.Classify(entry, older) == LauncherUpdateCacheChange.SourceOlder,
                "a source that returns an older release must not overwrite the cache");

            string? seenIfNoneMatch = null;
            DateTimeOffset? seenIfModifiedSince = null;
            var remoteJson = manifestJson;
            var remoteETag = etag;
            var remoteUpdatedAt = updatedAt;
            var handler = new StubHandler(request =>
            {
                if (request.RequestUri!.AbsoluteUri != repository.ManifestUrl)
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                seenIfNoneMatch = request.Headers.IfNoneMatch.FirstOrDefault()?.ToString();
                seenIfModifiedSince = request.Headers.IfModifiedSince;
                if (seenIfNoneMatch == remoteETag ||
                    seenIfNoneMatch is null && seenIfModifiedSince == remoteUpdatedAt)
                {
                    var notModified = new HttpResponseMessage(HttpStatusCode.NotModified);
                    notModified.Headers.ETag = new EntityTagHeaderValue(remoteETag);
                    return notModified;
                }

                var response = JsonResponse(remoteJson);
                response.Headers.ETag = new EntityTagHeaderValue(remoteETag);
                response.Content.Headers.LastModified = remoteUpdatedAt;
                return response;
            });
            using var http = new HttpClient(handler);
            var updateClient = new LauncherUpdateClient(http, repository);

            var initial = await updateClient.FetchLatestAsync();
            Check(!initial.IsNotModified &&
                  initial.ETag == etag &&
                  initial.ManifestJson == manifestJson &&
                  initial.ManifestUpdatedAtUtc == updatedAt &&
                  seenIfNoneMatch is null && seenIfModifiedSince is null,
                "the first manifest request should be unconditional and expose validators plus raw manifest JSON");

            var notModifiedResult = await updateClient.FetchLatestAsync(entry);
            Check(notModifiedResult.IsNotModified &&
                  ReferenceEquals(notModifiedResult.Manifest, entry.Manifest) &&
                  notModifiedResult.ManifestJson == entry.ManifestJson &&
                  notModifiedResult.ETag == etag &&
                  notModifiedResult.ManifestUpdatedAtUtc == updatedAt &&
                  seenIfNoneMatch == etag,
                "a cached manifest should send If-None-Match and a 304 should reuse it without a body");

            var noETagEntry = entry with { ETag = null };
            var ifModifiedSinceResult = await updateClient.FetchLatestAsync(noETagEntry);
            Check(seenIfNoneMatch is null &&
                  seenIfModifiedSince == updatedAt &&
                  ifModifiedSinceResult.IsNotModified,
                "without an ETag the cached Last-Modified time should be sent as If-Modified-Since");

            remoteJson = newerJson;
            remoteETag = "\"manifest-2\"";
            remoteUpdatedAt = updatedAt.AddDays(1);
            var changed = await updateClient.FetchLatestAsync(entry);
            Check(!changed.IsNotModified &&
                  changed.ETag == remoteETag &&
                  changed.ManifestJson == newerJson &&
                  changed.ManifestUpdatedAtUtc == remoteUpdatedAt &&
                  changed.Manifest.Version == LauncherSemanticVersion.Parse("1.0.2") &&
                  seenIfNoneMatch == etag,
                "a changed manifest should return the new body, ETag and last-modified time");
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
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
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
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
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
        string notes,
        int schemaVersion = 1,
        string? notesI18nJson = null)
    {
        var escapedNotes = notes
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r\n", "\\n", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
        var notesProperty = schemaVersion == LauncherReleaseManifest.LegacySchemaVersion
            ? $"\"notes\":\"{escapedNotes}\","
            : string.Empty;
        var notesI18nProperty = notesI18nJson is null
            ? string.Empty
            : $"\"notesI18n\":{notesI18nJson},";
        return "{" +
               $"\"schemaVersion\":{schemaVersion},\"version\":\"{version}\",\"tag\":\"{tag}\"," +
               $"\"runtimeSha256\":\"{runtimeHash}\",{notesProperty}{notesI18nProperty}" +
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
