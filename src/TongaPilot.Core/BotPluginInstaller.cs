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
    string? UpstreamBranch = null);

public enum BotPluginCapability
{
    ServerRules,
    BotManagement,
    BehaviorControl
}

public sealed record BotPluginCompatibilityReport(
    IReadOnlySet<BotPluginCapability> Supported,
    IReadOnlySet<BotPluginCapability> Missing,
    IReadOnlySet<BotPluginCapability> Unverified,
    bool HasProtocolDescriptor,
    bool ProtocolDescriptorValid,
    string? ProtocolVersion,
    string? DescriptorIssue)
{
    public static BotPluginCompatibilityReport Empty { get; } = new(
        new HashSet<BotPluginCapability>(),
        new HashSet<BotPluginCapability>(),
        new HashSet<BotPluginCapability>(),
        false, false, null, null);

    public bool HasWarnings => Missing.Count > 0 || Unverified.Count > 0 ||
                               (!ProtocolDescriptorValid && HasProtocolDescriptor);

    public bool Supports(BotPluginCapability capability) => Supported.Contains(capability);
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
    BotPluginInstallIdentity? InstallIdentity,
    BotPluginCompatibilityReport Compatibility)
{
    public bool IsInstalled => PluginDirectoryExists && PluginStructureValid && BotEnabled;
}

public static class BotPluginInstaller
{
    public const string InstallationMetadataFileName = "TongaPilot-install.json";
    public const string ProtocolDescriptorFileName = "TongaPilot-protocol.json";
    private static readonly string[] RequiredBehaviorKeys =
    {
        "AttackPressure", "BattleAttraction", "EngagementDistance", "FlankingAbility",
        "DefenseCommitment", "ObjectiveDiscipline", "SquadCohesion", "Awareness",
        "ReactionSpeed", "Marksmanship", "CoverDiscipline", "ReviveWillingness",
        "ResupplyWillingness", "EngineeringWillingness", "AntiVehicleWillingness",
        "VehicleUtilization", "RespawnDelay", "GiveUpSeconds", "SquadSpawnChance",
        "DefaultOrder"
    };

    // Older builds ship the same plugin.json version and a working add command,
    // but only accept "remove <id>". Check both ends of the counted operation.
    public static bool SupportsCountRemoval(string plugin)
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

    public static bool SupportsBehaviorControl(string plugin)
    {
        var behavior = Path.Combine(plugin, "Server", "Behavior.lua");
        var bridge = Path.Combine(plugin, "Server", "LauncherBridge.lua");
        var commands = Path.Combine(plugin, "Server", "Commands.lua");
        var init = Path.Combine(plugin, "Server", "init.lua");
        // Behavior editing and counted Bot removal are independent plugin
        // capabilities. The behavior interface still needs the actual file
        // exchange and mutation path, so an empty placeholder module is not
        // treated as a paired interface.
        return HasBehaviorCatalog(behavior) &&
               HasCodeFragments(behavior, "function Behavior.Key(",
                   "function Behavior.Parse(", "function Behavior.Set(",
                   "function Behavior.Refresh(", "function Behavior.Value(",
                   "function Behavior.Override(") &&
               HasCodeFragments(bridge, "require('Behavior')", "tpv-request.txt",
                   "tpv-response.txt", "function snapshot()", "global.", "team",
                   "respond(", "function Bridge.Update", "Behavior.Set(",
                   "Commands.SaveBehavior()", "Behavior.Refresh()",
                   "Commands.BeginLauncherSession()") &&
               HasCodeFragments(commands, "function Commands.BeginLauncherSession(",
                   "tpv-launch-session.txt") &&
               HasCodeFragments(init, "require('LauncherBridge').Install(BotManager)");
    }

    /// <summary>
    /// Detects the launcher-facing capabilities without requiring a plugin to
    /// implement every TPBP feature. A protocol descriptor records the
    /// declared surface when present, while source markers verify the actual
    /// pairing. All checks are performed offline.
    /// </summary>
    public static BotPluginCompatibilityReport InspectCompatibility(string plugin)
    {
        var directory = Path.GetFullPath(plugin);
        if (!Directory.Exists(directory))
            return BotPluginCompatibilityReport.Empty;
        RejectReparsePoints(directory);

        var supported = new HashSet<BotPluginCapability>();
        var missing = new HashSet<BotPluginCapability>();
        var unverified = new HashSet<BotPluginCapability>();
        if (SupportsServerRules(directory))
            supported.Add(BotPluginCapability.ServerRules);
        else
            missing.Add(BotPluginCapability.ServerRules);
        if (SupportsBotManagement(directory))
            supported.Add(BotPluginCapability.BotManagement);
        else
            missing.Add(BotPluginCapability.BotManagement);
        if (SupportsBehaviorControl(directory))
            supported.Add(BotPluginCapability.BehaviorControl);
        else
            missing.Add(BotPluginCapability.BehaviorControl);

        var descriptor = ReadProtocolDescriptor(directory);
        if (!descriptor.HasProtocolDescriptor)
        {
            // The source markers are sufficient for the bundled Tonga-Bots
            // bridge. A descriptor is recommended for plugins that want to
            // make the same capability contract explicit.
        }
        else if (!descriptor.ProtocolDescriptorValid)
        {
            // An invalid descriptor is a compatibility warning, while the
            // source markers remain useful for the capabilities they prove.
            foreach (var capability in supported.ToArray())
            {
                supported.Remove(capability);
                unverified.Add(capability);
            }
        }
        else
        {
            supported.Clear();
            missing.Clear();
            foreach (var capability in Enum.GetValues<BotPluginCapability>())
            {
                if (!descriptor.Capabilities.Contains(capability))
                {
                    missing.Add(capability);
                    continue;
                }

                if ((capability == BotPluginCapability.ServerRules && SupportsServerRules(directory)) ||
                    (capability == BotPluginCapability.BotManagement && SupportsBotManagement(directory)) ||
                    (capability == BotPluginCapability.BehaviorControl && SupportsBehaviorControl(directory)))
                    supported.Add(capability);
                else
                    missing.Add(capability);
            }
        }

        return new(supported, missing, unverified, descriptor.HasProtocolDescriptor,
            descriptor.ProtocolDescriptorValid, descriptor.ProtocolVersion, descriptor.Issue);
    }

    /// <summary>
    /// Detects the basic bot-management bridge used by Tonga-Bots releases
    /// before TPBP descriptors were introduced.
    /// </summary>
    public static bool SupportsBotManagement(string plugin)
    {
        var bridge = Path.Combine(plugin, "Server", "LauncherBridge.lua");
        var manager = Path.Combine(plugin, "Server", "BotManager.lua");
        var init = Path.Combine(plugin, "Server", "init.lua");
        return HasCodeFragments(bridge, "tpv-request.txt", "function Bridge.Update",
                   "function applyBotControl(", "lines[2] == \"list\"",
                   "BotManager.GetBots", "QueueManualAdd", "RemoveById", "RemoveCount",
                   "respond(", "tpv-response.txt") &&
               HasCodeFragments(manager, "function BotManager.GetBots(") &&
               HasAnyCodeFragment(manager, "function BotManager.QueueManualAdd(",
                   "function BotManager.Add(") &&
               HasCodeFragments(manager, "function BotManager.RemoveById(",
                   "function BotManager.RemoveCount(") &&
               HasCodeFragments(init, "require('LauncherBridge').Install(BotManager)");
    }

    /// <summary>
    /// Detects the server-rules path used by the adapted Tonga-Bots source.
    /// It requires the rule reader, the loadout validator and the spawn path
    /// to be connected, so a stray ServerRules.lua file is not enough.
    /// </summary>
    public static bool SupportsServerRules(string plugin)
    {
        var rules = Path.Combine(plugin, "Server", "ServerRules.lua");
        var loadout = Path.Combine(plugin, "Server", "Loadout.lua");
        var spawner = Path.Combine(plugin, "Server", "BotSpawner.lua");
        var init = Path.Combine(plugin, "Server", "init.lua");
        return HasCodeFragments(rules, "function ServerRules.Reset(", "function ServerRules.Get(",
                   "function ServerRules.KitAllowed(", "function ServerRules.WeaponAllowed(",
                   "SyncedBFSettings", "ResourceManager:SearchForDataContainer",
                   "CustomGamesWeaponSettingsAsset") &&
               HasAnyCodeFragment(rules, "Settings.Get", "Settings:Get") &&
               HasCodeFragments(loadout, "require('ServerRules')", "ServerRules.WeaponAllowed(") &&
               HasCodeFragments(spawner, "require('ServerRules')", "function BotSpawner.OnLevelLoaded(",
                    "ServerRules.Reset(",
                   "ServerRules.Get(", "ServerRules.KitAllowed(") &&
               HasCodeFragments(init, "Events:Subscribe(\"Level:Loaded\"",
                    "BotSpawner.OnLevelLoaded()", "Events:Subscribe(\"Server:RoundReset\"",
                    "require('ServerRules').Reset()");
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

        var compatibility = pluginExists ? InspectCompatibility(plugin) : BotPluginCompatibilityReport.Empty;
        return new(instance, Directory.Exists(plugins), modListExists, botEnabled,
            pluginExists, structureValid, File.Exists(bridge), SupportsCountRemoval(plugin), identity,
            compatibility);
    }

    public static BotPluginInstallResult Install(
        string sourceDirectory,
        string instanceDirectory,
        BotPluginInstallIdentity? identity = null)
    {
        var source = Path.GetFullPath(sourceDirectory);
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
            if (!File.Exists(Path.Combine(staging, "data")))
                Directory.CreateDirectory(Path.Combine(staging, "data"));
            if (identity is not null)
                WriteInstallIdentity(staging, identity);
            BotPluginUpdater.ValidatePluginShape(staging);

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
            if (!verification.BotEnabled || !verification.PluginStructureValid)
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
            if (!Directory.Exists(directory))
                continue;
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
                File.Copy(path, targetPath, overwrite: true);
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
        string? upstreamBranch = null;
        if (!string.IsNullOrWhiteSpace(identity.UpstreamBranch))
        {
            if (!BotPluginBranchPolicy.TryParse(identity.UpstreamBranch, out upstreamBranch))
                throw new InvalidDataException("The installed upstream branch name is invalid.");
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
        if (upstreamBranch is not null)
            metadata["upstreamBranch"] = upstreamBranch;
        if (!string.IsNullOrWhiteSpace(identity.LauncherVersion))
            metadata["launcherVersion"] = identity.LauncherVersion;
        File.WriteAllText(Path.Combine(pluginDirectory, InstallationMetadataFileName),
            JsonSerializer.Serialize(metadata, JsonHelpers.PrettyOptions) + "\n", new UTF8Encoding(false));
    }

    private static bool HasBehaviorCatalog(string path)
    {
        var fragments = new[] { "Behavior.Keys" }
            .Concat(RequiredBehaviorKeys.Select(key => "\"" + key + "\""))
            .ToArray();
        return HasCodeFragments(path, fragments);
    }

    private static bool HasCodeFragments(string path, params string[] fragments)
    {
        if (!File.Exists(path))
            return false;
        RejectReparsePoints(path);
        if (new FileInfo(path).Length > 16L * 1024 * 1024)
            return false;
        var lines = File.ReadLines(path)
            .Where(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal))
            .ToArray();
        return fragments.All(fragment => lines.Any(line => line.Contains(fragment, StringComparison.Ordinal)));
    }

    private static bool HasAnyCodeFragment(string path, params string[] fragments)
    {
        if (!File.Exists(path))
            return false;
        RejectReparsePoints(path);
        if (new FileInfo(path).Length > 16L * 1024 * 1024)
            return false;
        return File.ReadLines(path)
            .Where(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal))
            .Any(line => fragments.Any(fragment => line.Contains(fragment, StringComparison.Ordinal)));
    }

    private static ProtocolDescriptorReadResult ReadProtocolDescriptor(string plugin)
    {
        var candidates = new[]
        {
            Path.Combine(plugin, ProtocolDescriptorFileName),
            Path.Combine(plugin, "Server", ProtocolDescriptorFileName),
            Path.Combine(plugin, "TongaPilot.protocol.json"),
            Path.Combine(plugin, "Server", "TongaPilot.protocol.json")
        };
        var path = candidates.FirstOrDefault(File.Exists);
        if (path is null)
            return ProtocolDescriptorReadResult.Missing;
        RejectReparsePoints(path);
        if (new FileInfo(path).Length > 256 * 1024)
            return ProtocolDescriptorReadResult.Invalid("The TPBP descriptor is larger than expected.");

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return ProtocolDescriptorReadResult.Invalid("The TPBP descriptor must contain a JSON object.");

            var protocol = ReadString(document.RootElement, "protocol");
            var version = ReadString(document.RootElement, "version") ??
                          ReadString(document.RootElement, "protocolVersion");
            if (string.Equals(protocol, "TPBP 1.0", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(protocol, "TPBP/1.0", StringComparison.OrdinalIgnoreCase))
            {
                protocol = "TPBP";
                version = "1.0";
            }
            if (!string.Equals(protocol, "TPBP", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(version, "1.0", StringComparison.OrdinalIgnoreCase))
            {
                return ProtocolDescriptorReadResult.Invalid("The TPBP descriptor does not declare TPBP 1.0.");
            }

            if (!document.RootElement.TryGetProperty("capabilities", out var values))
                return ProtocolDescriptorReadResult.Invalid("The TPBP descriptor does not list capabilities.");

            var capabilities = new HashSet<BotPluginCapability>();
            if (values.ValueKind == JsonValueKind.Array)
            {
                foreach (var value in values.EnumerateArray())
                    if (value.ValueKind == JsonValueKind.String &&
                        TryParseCapability(value.GetString(), out var capability))
                        capabilities.Add(capability);
            }
            else if (values.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in values.EnumerateObject())
                {
                    if (!TryParseCapability(property.Name, out var capability))
                        continue;
                    if (property.Value.ValueKind == JsonValueKind.False)
                        continue;
                    capabilities.Add(capability);
                }
            }
            else
            {
                return ProtocolDescriptorReadResult.Invalid("The TPBP capabilities value must be an array or object.");
            }

            return new(true, true, version, capabilities, null);
        }
        catch (JsonException ex)
        {
            return ProtocolDescriptorReadResult.Invalid("The TPBP descriptor is invalid JSON: " + ex.Message);
        }
    }

    private static bool TryParseCapability(string? value, out BotPluginCapability capability)
    {
        var normalized = value?.Trim().ToLowerInvariant();
        capability = normalized switch
        {
            "server-rules" or "server_rules" or "serverrules" => BotPluginCapability.ServerRules,
            "bot-management" or "bot_management" or "botmanagement" => BotPluginCapability.BotManagement,
            "behavior-control" or "behavior_control" or "behaviorcontrol" => BotPluginCapability.BehaviorControl,
            _ => default
        };
        return normalized is "server-rules" or "server_rules" or "serverrules" or
            "bot-management" or "bot_management" or "botmanagement" or
            "behavior-control" or "behavior_control" or "behaviorcontrol";
    }

    private sealed record ProtocolDescriptorReadResult(
        bool HasProtocolDescriptor,
        bool ProtocolDescriptorValid,
        string? ProtocolVersion,
        IReadOnlySet<BotPluginCapability> Capabilities,
        string? Issue)
    {
        public static ProtocolDescriptorReadResult Missing { get; } =
            new(false, false, null, new HashSet<BotPluginCapability>(), null);

        public static ProtocolDescriptorReadResult Invalid(string issue) =>
            new(true, false, null, new HashSet<BotPluginCapability>(), issue);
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
            var branch = ReadString(root, "upstreamBranch");
            if (branch is not null && BotPluginBranchPolicy.TryParse(branch, out var parsedBranch))
                branch = parsedBranch;
            else
                branch = null;
            DateTimeOffset.TryParse(ReadString(root, "installedAtUtc"), out var installedAt);
            return new(commit?.ToLowerInvariant(), snapshot?.ToLowerInvariant(),
                ReadString(root, "source"), ReadString(root, "launcherVersion"),
                installedAt == default ? null : installedAt, branch);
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
