using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TongaPilot.Core;

public sealed record BotPluginInstallResult(string PluginDirectory, string? BackupDirectory);

public sealed record BotPluginUninstallResult(
    string InstanceDirectory,
    string? BackupDirectory,
    bool PluginRemoved,
    bool ModListChanged);

public sealed record BotPluginInstallIdentity(
    string? UpstreamCommit,
    string? UpstreamSnapshotSha256,
    string? Source,
    string? LauncherVersion,
    DateTimeOffset? InstalledAtUtc,
    IReadOnlyList<string>? Features = null)
{
    public bool HasFeature(string feature) =>
        Features?.Any(x => string.Equals(x, feature, StringComparison.OrdinalIgnoreCase)) == true;
}

public sealed record BotPluginTargetInspection(
    string InstanceDirectory,
    bool PluginsDirectoryExists,
    bool ModListExists,
    bool BotEnabled,
    bool PluginDirectoryExists,
    bool PluginStructureValid,
    bool LauncherBridgePresent,
    bool SupportsCountRemoval,
    BotPluginInstallIdentity? InstallIdentity)
{
    public bool IsInstalled => PluginDirectoryExists && PluginStructureValid && BotEnabled;
}

public static class BotPluginInstaller
{
    public const string InstallationMetadataFileName = "TongaPilot-install.json";

    // Older builds ship the same plugin.json version and a working add command,
    // but only accept "remove <id>". Check both ends of the counted operation.
    internal static bool SupportsCountRemoval(string plugin)
    {
        bool HasCode(string name, string fragment)
        {
            var path = Path.Combine(plugin, "Server", name);
            if (!File.Exists(path)) return false;
            RejectReparsePoints(path);
            return File.ReadLines(path).Any(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal)
                && line.Contains(fragment, StringComparison.Ordinal));
        }

        return HasCode("LauncherBridge.lua", "BotManager.RemoveCount(")
            && HasCode("BotManager.lua", "function BotManager.RemoveCount(");
    }

    public static BotPluginTargetInspection InspectTarget(string instanceDirectory)
    {
        var instance = Path.GetFullPath(instanceDirectory);
        if (!Directory.Exists(instance))
            throw new DirectoryNotFoundException("The selected game or server instance directory does not exist.");

        var plugins = Path.Combine(instance, "plugins");
        if (File.Exists(plugins))
            throw new InvalidDataException("The plugins path exists as a file instead of a directory.");
        if (Directory.Exists(plugins))
            RejectReparsePoints(plugins);

        var modlist = Path.Combine(plugins, "modlist.txt");
        if (Directory.Exists(modlist))
            throw new InvalidDataException("The plugin modlist path exists as a directory instead of a file.");
        var modListExists = File.Exists(modlist);
        var botEnabled = false;
        if (modListExists)
        {
            RejectReparsePoints(modlist);
            var bytes = File.ReadAllBytes(modlist);
            if (bytes.Length > 1024 * 1024)
                throw new InvalidDataException("The plugin modlist file is larger than expected.");
            var text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
            if (text.Contains('\0'))
                throw new InvalidDataException("The plugin modlist file contains invalid null characters.");
            botEnabled = text.Replace("\r", "").Split('\n')
                .Any(line => string.Equals(line.Trim(), "Tonga-Bots", StringComparison.OrdinalIgnoreCase));
        }

        var plugin = Path.Combine(plugins, "Tonga-Bots");
        if (File.Exists(plugin))
            throw new InvalidDataException("The Tonga-Bots plugin path exists as a file instead of a directory.");
        var pluginExists = Directory.Exists(plugin);
        var manifest = Path.Combine(plugin, "plugin.json");
        var init = Path.Combine(plugin, "Server", "init.lua");
        var bridge = Path.Combine(plugin, "Server", "LauncherBridge.lua");
        var structureValid = false;
        if (pluginExists)
        {
            RejectReparsePoints(plugin);
            if (File.Exists(manifest) && File.Exists(init))
            {
                try
                {
                    using var document = JsonDocument.Parse(File.ReadAllBytes(manifest));
                    structureValid = document.RootElement.ValueKind == JsonValueKind.Object &&
                        document.RootElement.TryGetProperty("Name", out var name) &&
                        string.Equals(name.GetString(), "Tonga-Bots", StringComparison.OrdinalIgnoreCase);
                }
                catch (JsonException) { }
            }
        }

        BotPluginInstallIdentity? identity = null;
        if (pluginExists)
            identity = ReadInstallIdentity(plugin);

        return new(instance, Directory.Exists(plugins), modListExists, botEnabled,
            pluginExists, structureValid, File.Exists(bridge), SupportsCountRemoval(plugin), identity);
    }

    /// <summary>
    /// Detects whether an older game installation is byte-for-byte the
    /// launcher's bundled plugin source. Configuration, data, tests and the
    /// launcher manifest are ignored; text line endings are normalized.
    /// </summary>
    public static bool InstalledSourceMatchesBundle(string instanceDirectory, string bundledPluginDirectory)
    {
        var instance = Path.GetFullPath(instanceDirectory);
        var source = Path.GetFullPath(bundledPluginDirectory);
        var target = Path.Combine(instance, "plugins", "Tonga-Bots");
        if (!Directory.Exists(target) || !Directory.Exists(source))
            return false;
        try
        {
            RejectReparsePoints(target);
            RejectReparsePoints(source);
            var installed = ReadComparableSource(target);
            var bundled = ReadComparableSource(source);
            if (installed.Count == 0 || installed.Count != bundled.Count)
                return false;
            foreach (var pair in bundled)
            {
                if (!installed.TryGetValue(pair.Key, out var installedHash) ||
                    !CryptographicOperations.FixedTimeEquals(installedHash, pair.Value))
                    return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    private static Dictionary<string, byte[]> ReadComparableSource(string pluginDirectory)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;
        foreach (var path in Directory.EnumerateFiles(pluginDirectory, "*", SearchOption.AllDirectories))
        {
            RejectReparsePoints(path);
            var relative = Path.GetRelativePath(pluginDirectory, path).Replace('\\', '/');
            if (!IsComparableSource(relative))
                continue;
            var length = new FileInfo(path).Length;
            if (length > 16L * 1024 * 1024 || files.Count >= 2048 ||
                totalBytes + length > 128L * 1024 * 1024)
                throw new InvalidDataException("The plugin source is unexpectedly large.");
            totalBytes += length;
            files.Add(relative, ComparableHash(relative, File.ReadAllBytes(path)));
        }
        return files;
    }

    private static bool IsComparableSource(string relative) =>
        relative is "plugin.json" or "README.md" ||
        relative.StartsWith("Server/", StringComparison.Ordinal) ||
        relative.StartsWith("Client/", StringComparison.Ordinal) ||
        (relative.StartsWith("Shared/", StringComparison.Ordinal) &&
         !string.Equals(relative, "Shared/Config.lua", StringComparison.OrdinalIgnoreCase));

    private static byte[] ComparableHash(string relative, byte[] bytes)
    {
        if (relative.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) ||
            relative.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
            relative.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
                text = text.Replace("\r\n", "\n", StringComparison.Ordinal)
                    .Replace('\r', '\n');
                return SHA256.HashData(Encoding.UTF8.GetBytes(text));
            }
            catch (DecoderFallbackException)
            {
            }
        }
        return SHA256.HashData(bytes);
    }

    public static BotPluginInstallResult Install(
        string bundledPlugin,
        string instanceDirectory,
        BotPluginInstallIdentity? identity = null)
    {
        var source = Path.GetFullPath(bundledPlugin);
        var instance = Path.GetFullPath(instanceDirectory);
        if (!Directory.Exists(instance) || !File.Exists(Path.Combine(source, "Server", "init.lua")) ||
            !File.Exists(Path.Combine(source, "plugin.json")))
            throw new DirectoryNotFoundException("Bot plugin source or server instance directory is missing.");
        _ = InspectTarget(instance);
        var plugins = Path.Combine(instance, "plugins");
        var target = Path.Combine(plugins, "Tonga-Bots");
        if (source.StartsWith(target + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            source.Equals(target, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Plugin source and target must be separate directories.");
        Directory.CreateDirectory(plugins);
        RejectReparsePoints(plugins);
        var files = GetPluginPayloadFiles(source);
        var operationId = Guid.NewGuid().ToString("N");
        var staging = Path.Combine(plugins, "Tonga-Bots.staging-" + operationId);
        var backupRoot = Path.Combine(instance, ".Tonga-Bots-backups");
        RejectReparsePoints(backupRoot);
        var backup = Path.Combine(backupRoot, "Tonga-Bots.backup-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") +
            "-" + operationId[..8]);
        var backupPlugin = Path.Combine(backup, "Plugin");
        var modlist = Path.Combine(plugins, "modlist.txt");
        RejectReparsePoints(modlist);
        var originalModlist = File.Exists(modlist) ? File.ReadAllBytes(modlist) : null;
        var targetExists = Directory.Exists(target);
        if (targetExists)
            ValidateTreeHasNoReparsePoints(target);
        var newPluginInstalled = false;
        var oldPluginMoved = false;
        try
        {
            Directory.CreateDirectory(staging);
            foreach (var file in files)
            {
                var destination = Path.Combine(staging, file.RelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file.FullPath, destination, overwrite: true);
            }
            Directory.CreateDirectory(Path.Combine(staging, "data"));
            if (identity is not null)
                WriteInstallIdentity(staging, identity);
            // Also validate direct installs from the bundle, before moving the old plugin.
            BotPluginUpdater.ValidateIntegratedPlugin(staging);

            // Keep the administrator's plugin settings and runtime state across source updates.
            var oldConfig = Path.Combine(target, "Shared", "Config.lua");
            if (targetExists && File.Exists(oldConfig))
            {
                var stagedConfig = Path.Combine(staging, "Shared", "Config.lua");
                Directory.CreateDirectory(Path.GetDirectoryName(stagedConfig)!);
                File.Copy(oldConfig, stagedConfig, overwrite: true);
            }
            var oldData = Path.Combine(target, "data");
            if (targetExists && File.Exists(oldData))
                throw new InvalidDataException("The existing Tonga-Bots data path is a file instead of a directory.");
            if (targetExists && Directory.Exists(oldData))
                CopyDirectoryTree(oldData, Path.Combine(staging, "data"));

            var text = originalModlist is { } bytes ? Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF') : "";
            if (!text.Replace("\r", "").Split('\n').Any(x =>
                    string.Equals(x.Trim(), "Tonga-Bots", StringComparison.OrdinalIgnoreCase)))
                text += (text.Length > 0 && !text.EndsWith('\n') ? "\n" : "") + "Tonga-Bots\n";

            if (targetExists || originalModlist is not null)
            {
                Directory.CreateDirectory(backup);
                if (targetExists)
                {
                    Directory.Move(target, backupPlugin);
                    oldPluginMoved = true;
                }
                if (originalModlist is not null)
                    File.WriteAllBytes(Path.Combine(backup, "modlist.txt"), originalModlist);
            }

            Directory.Move(staging, target);
            newPluginInstalled = true;
            BotBehaviorBridge.AtomicWrite(modlist, text);
            var verification = InspectTarget(instance);
            if (!verification.BotEnabled || !verification.PluginStructureValid ||
                (identity?.HasFeature("behaviorSliders") == true && !verification.SupportsCountRemoval))
                throw new InvalidDataException("The installed Tonga-Bots plugin did not pass its post-install integrity check.");
            return new(target, Directory.Exists(backup) ? backup : null);
        }
        catch (Exception installError)
        {
            try
            {
                if (newPluginInstalled && Directory.Exists(target))
                    Directory.Delete(target, recursive: true);
                if (oldPluginMoved && Directory.Exists(backupPlugin) && !Directory.Exists(target))
                    Directory.Move(backupPlugin, target);
                if (originalModlist is null)
                    File.Delete(modlist);
                else
                    File.WriteAllBytes(modlist, originalModlist);
            }
            catch (Exception rollbackError)
            {
                throw new AggregateException("Bot plugin installation failed and rollback also failed.", installError, rollbackError);
            }
            throw;
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    public static BotPluginUninstallResult Uninstall(string instanceDirectory)
    {
        var instance = Path.GetFullPath(instanceDirectory);
        if (!Directory.Exists(instance))
            throw new DirectoryNotFoundException("The selected game or server instance directory does not exist.");
        var inspection = InspectTarget(instance);
        var plugins = Path.Combine(instance, "plugins");
        var target = Path.Combine(plugins, "Tonga-Bots");
        var modlist = Path.Combine(plugins, "modlist.txt");
        var targetExists = Directory.Exists(target);
        if (!targetExists && !inspection.BotEnabled)
            throw new InvalidOperationException("The Tonga-Bots plugin is not installed.");
        if (targetExists)
            ValidateTreeHasNoReparsePoints(target);
        if (File.Exists(modlist))
            RejectReparsePoints(modlist);

        var operationId = Guid.NewGuid().ToString("N");
        var backupRoot = Path.Combine(instance, ".Tonga-Bots-backups");
        RejectReparsePoints(backupRoot);
        var backup = Path.Combine(backupRoot,
            "Tonga-Bots.uninstall-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + operationId[..8]);
        var backupPlugin = Path.Combine(backup, "Plugin");
        var originalModlist = File.Exists(modlist) ? File.ReadAllBytes(modlist) : null;
        var originalText = originalModlist is null
            ? ""
            : new UTF8Encoding(false, true).GetString(originalModlist).TrimStart('\uFEFF');
        var cleanedText = RemoveModListEntries(originalText);
        var modlistChanged = false;
        var oldPluginMoved = false;
        try
        {
            // Uninstall retains a recovery copy just like installation and updates.
            Directory.CreateDirectory(backup);
            if (targetExists)
            {
                Directory.Move(target, backupPlugin);
                oldPluginMoved = true;
            }
            if (originalModlist is not null)
                File.WriteAllBytes(Path.Combine(backup, "modlist.txt"), originalModlist);
            if (originalModlist is not null &&
                !string.Equals(originalText, cleanedText, StringComparison.Ordinal))
            {
                BotBehaviorBridge.AtomicWrite(modlist, cleanedText);
                modlistChanged = true;
            }
            return new(instance, Directory.Exists(backup) ? backup : null, targetExists, modlistChanged);
        }
        catch (Exception uninstallError)
        {
            try
            {
                if (modlistChanged && originalModlist is not null)
                    File.WriteAllBytes(modlist, originalModlist);
                if (oldPluginMoved && Directory.Exists(backupPlugin) && !Directory.Exists(target))
                    Directory.Move(backupPlugin, target);
            }
            catch (Exception rollbackError)
            {
                throw new AggregateException("Bot plugin uninstall failed and rollback also failed.",
                    uninstallError, rollbackError);
            }
            throw;
        }
    }

    private static string RemoveModListEntries(string text)
    {
        var result = new StringBuilder(text.Length);
        var position = 0;
        while (position < text.Length)
        {
            var contentEnd = position;
            while (contentEnd < text.Length && text[contentEnd] is not ('\r' or '\n'))
                contentEnd++;
            var terminatorEnd = contentEnd;
            if (terminatorEnd < text.Length)
                terminatorEnd += text[terminatorEnd] == '\r' && terminatorEnd + 1 < text.Length &&
                                 text[terminatorEnd + 1] == '\n' ? 2 : 1;
            if (!string.Equals(text[position..contentEnd].Trim(), "Tonga-Bots", StringComparison.OrdinalIgnoreCase))
                result.Append(text, position, terminatorEnd - position);
            position = terminatorEnd;
        }
        return result.ToString();
    }

    private static (string RelativePath, string FullPath)[] GetPluginPayloadFiles(string source)
    {
        RejectReparsePoints(source);
        var files = new List<(string RelativePath, string FullPath)>();
        foreach (var name in new[] { "plugin.json", "README.md" })
        {
            var path = Path.Combine(source, name);
            if (File.Exists(path))
                files.Add((name, path));
        }
        foreach (var directoryName in new[] { "Server", "Shared", "Client" })
        {
            var directory = Path.Combine(source, directoryName);
            if (!Directory.Exists(directory)) continue;
            AddTreeFiles(source, directory, files);
        }
        return files.ToArray();
    }

    private static void AddTreeFiles(string source, string directory,
        List<(string RelativePath, string FullPath)> files)
    {
        RejectReparsePoints(directory);
        foreach (var path in Directory.EnumerateFileSystemEntries(directory))
        {
            RejectReparsePoints(path);
            if (Directory.Exists(path))
                AddTreeFiles(source, path, files);
            else if (File.Exists(path))
                files.Add((Path.GetRelativePath(source, path), path));
        }
    }

    private static void ValidateTreeHasNoReparsePoints(string directory)
    {
        RejectReparsePoints(directory);
        foreach (var path in Directory.EnumerateFileSystemEntries(directory))
        {
            RejectReparsePoints(path);
            if (Directory.Exists(path))
                ValidateTreeHasNoReparsePoints(path);
        }
    }

    private static void CopyDirectoryTree(string source, string destination)
    {
        ValidateTreeHasNoReparsePoints(source);
        Directory.CreateDirectory(destination);
        foreach (var path in Directory.EnumerateFileSystemEntries(source))
        {
            var targetPath = Path.Combine(destination, Path.GetFileName(path));
            if (Directory.Exists(path))
                CopyDirectoryTree(path, targetPath);
            else
            {
                Directory.CreateDirectory(destination);
                File.Copy(path, targetPath, overwrite: true);
            }
        }
    }

    private static void WriteInstallIdentity(string pluginDirectory, BotPluginInstallIdentity identity)
    {
        if (identity.UpstreamCommit is not null)
        {
            if (identity.UpstreamCommit.Length != 40 ||
                identity.UpstreamCommit.Any(c => !Uri.IsHexDigit(c)))
                throw new InvalidDataException("The installed upstream commit id is invalid.");
        }
        if (identity.UpstreamSnapshotSha256 is not null)
        {
            if (identity.UpstreamSnapshotSha256.Length != 64 ||
                identity.UpstreamSnapshotSha256.Any(c => !Uri.IsHexDigit(c)))
                throw new InvalidDataException("The installed upstream snapshot hash is invalid.");
        }

        var metadata = new Dictionary<string, object>
        {
            ["schemaVersion"] = 1,
            ["installedAtUtc"] = (identity.InstalledAtUtc ?? DateTimeOffset.UtcNow).ToString("O")
        };
        if (identity.UpstreamCommit is not null)
            metadata["upstreamCommit"] = identity.UpstreamCommit.ToLowerInvariant();
        if (identity.UpstreamSnapshotSha256 is not null)
            metadata["upstreamSnapshotSha256"] = identity.UpstreamSnapshotSha256.ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(identity.Source))
            metadata["source"] = identity.Source;
        if (!string.IsNullOrWhiteSpace(identity.LauncherVersion))
            metadata["launcherVersion"] = identity.LauncherVersion;
        if (identity.Features is { Count: > 0 })
            metadata["features"] = identity.Features.ToArray();

        File.WriteAllText(Path.Combine(pluginDirectory, InstallationMetadataFileName),
            JsonSerializer.Serialize(metadata, JsonHelpers.PrettyOptions) + "\n", new UTF8Encoding(false));
    }

    private static BotPluginInstallIdentity? ReadInstallIdentity(string pluginDirectory)
    {
        var path = Path.Combine(pluginDirectory, InstallationMetadataFileName);
        try
        {
            if (!File.Exists(path))
                return null;
            RejectReparsePoints(path);
            if (new FileInfo(path).Length > 64 * 1024)
                return null;
            using var document = JsonDocument.Parse(
                new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path)).TrimStart('\uFEFF'));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;
            var commit = ReadString(root, "upstreamCommit");
            if (commit is not null && (commit.Length != 40 || commit.Any(c => !Uri.IsHexDigit(c))))
                commit = null;
            var snapshot = ReadString(root, "upstreamSnapshotSha256");
            if (snapshot is not null && (snapshot.Length != 64 || snapshot.Any(c => !Uri.IsHexDigit(c))))
                snapshot = null;
            DateTimeOffset.TryParse(ReadString(root, "installedAtUtc"), out var installedAt);
            var features = root.TryGetProperty("features", out var featureElement) &&
                           featureElement.ValueKind == JsonValueKind.Array
                ? featureElement.EnumerateArray()
                    .Where(x => x.ValueKind == JsonValueKind.String)
                    .Select(x => x.GetString())
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Cast<string>()
                    .ToArray()
                : null;
            return new(commit?.ToLowerInvariant(), snapshot?.ToLowerInvariant(),
                ReadString(root, "source"), ReadString(root, "launcherVersion"),
                installedAt == default ? null : installedAt, features);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            DecoderFallbackException or JsonException or InvalidDataException)
        {
            return null;
        }
    }

    private static string? ReadString(JsonElement root, string name)
    {
        if (root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String)
            return element.GetString();
        return null;
    }

    private static void RejectReparsePoints(string path)
    {
        for (var current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
            if ((File.Exists(current) || Directory.Exists(current)) &&
                (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked plugin paths are not supported.");
    }
}
