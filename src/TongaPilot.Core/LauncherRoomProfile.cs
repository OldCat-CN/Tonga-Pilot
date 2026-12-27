using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TongaPilot.Core;

/// <summary>
/// Launcher-owned room defaults, including pre-round behavior. Passwords and
/// the two numeric values shared with the rules profile are never stored here.
/// </summary>
public sealed class LauncherRoomProfile
{
    public const int CurrentSchemaVersion = 3;
    public const int DefaultTickRate = 60;
    private const int LegacyDefaultTickRate = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string ServerName { get; set; } = string.Empty;
    public string Level { get; set; } = string.Empty;
    public string Mode { get; set; } = "Conquest0";
    public int MaxPlayers { get; set; } = 64;
    public int TickRate { get; set; } = DefaultTickRate;
    public bool DisablePreRound { get; set; } = true;
    public bool IsSpectator { get; set; }
    public bool UseProxy { get; set; }

    public static LauncherRoomProfile CreateDefault()
    {
        var profile = new LauncherRoomProfile
        {
            ServerName = CreateDefaultServerName()
        };
        profile.Normalize();
        return profile;
    }

    /// <summary>
    /// Generated default for a new/blank room profile: TongaPilot plus four
    /// random decimal digits. The value is persisted with the profile so it
    /// stays stable across launches.
    /// </summary>
    public static string CreateDefaultServerName()
    {
        var suffix = Random.Shared.Next(0, 10000).ToString("D4", CultureInfo.InvariantCulture);
        return "TongaPilot" + suffix;
    }

    public HostSettings ToHostSettings(ServerSettingsProfile rules, string password = "")
    {
        ArgumentNullException.ThrowIfNull(rules);
        var rotation = ResolveDefaultRotation();

        var host = new HostSettings
        {
            ServerName = ServerName ?? string.Empty,
            ServerPassword = password ?? string.Empty,
            Level = rotation.Level,
            Mode = rotation.Mode,
            MaxPlayers = HostSettings.DefaultMaxPlayersForMode(rotation.Mode),
            TickRate = TickRate,
            DisablePreRound = DisablePreRound,
            IsSpectator = IsSpectator,
            UseProxy = UseProxy
        };
        HostSettingsRuleSync.ApplyRulesToHost(rules, host);
        return host;
    }

    public static LauncherRoomProfile FromHostSettings(HostSettings host)
    {
        ArgumentNullException.ThrowIfNull(host);

        var profile = new LauncherRoomProfile();
        profile.UpdateFromHostSettings(host);
        return profile;
    }

    public void UpdateFromHostSettings(HostSettings host)
    {
        ArgumentNullException.ThrowIfNull(host);

        ServerName = host.ServerName ?? string.Empty;
        Level = host.Level ?? string.Empty;
        Mode = string.IsNullOrWhiteSpace(host.Mode) ? "Conquest0" : host.Mode;
        MaxPlayers = HostSettings.DefaultMaxPlayersForMode(host.Mode);
        TickRate = Math.Clamp(host.TickRate, ServerRefreshRate.MinHostRefreshRate, ServerRefreshRate.MaxHostRefreshRate);
        DisablePreRound = host.DisablePreRound;
        IsSpectator = host.IsSpectator;
        UseProxy = host.UseProxy;
    }

    public LauncherRoomProfile Clone()
    {
        return new LauncherRoomProfile
        {
            SchemaVersion = SchemaVersion,
            ServerName = ServerName,
            Level = Level,
            Mode = Mode,
            MaxPlayers = MaxPlayers,
            TickRate = TickRate,
            DisablePreRound = DisablePreRound,
            IsSpectator = IsSpectator,
            UseProxy = UseProxy
        };
    }

    /// <summary>
    /// Resolves the persisted room default into the one mandatory rotation
    /// slot. An empty, removed or incompatible legacy value falls back to the
    /// first compatible map of the current mode, or to Conquest's first map.
    /// </summary>
    public MapRotationEntry ResolveDefaultRotation()
    {
        var mode = BattlefieldModeCatalog.Find(Mode)?.ModeId ?? "Conquest0";
        var level = BattlefieldModeCatalog.ResolveMap(mode, Level);
        if (level is null)
        {
            mode = "Conquest0";
            level = BattlefieldModeCatalog.ResolveMap(mode, null);
        }
        if (level is null)
            throw new InvalidOperationException("The battlefield mode catalog has no selectable map.");
        return new MapRotationEntry(level, mode, 1);
    }

    public void Normalize()
    {
        ServerName ??= string.Empty;
        var rotation = ResolveDefaultRotation();
        Level = rotation.Level;
        Mode = rotation.Mode;
        MaxPlayers = HostSettings.DefaultMaxPlayersForMode(rotation.Mode);
        if (SchemaVersion < 2)
        {
            // The old launcher default was 1. Upgrade only that untouched
            // default once; values saved under schema 2 (including 1) are kept.
            if (TickRate == LegacyDefaultTickRate)
                TickRate = DefaultTickRate;
            SchemaVersion = CurrentSchemaVersion;
        }

        SchemaVersion = CurrentSchemaVersion;
        TickRate = Math.Clamp(TickRate, ServerRefreshRate.MinHostRefreshRate, ServerRefreshRate.MaxHostRefreshRate);
    }
}

public static class LauncherRoomProfileStore
{
    public static LauncherRoomProfile? Load(string path, ServerSettingsProfile? legacyRules = null)
    {
        if (!File.Exists(path))
            return null;

        var text = File.ReadAllText(path, Encoding.UTF8);
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var profile = JsonSerializer.Deserialize<LauncherRoomProfile>(text, JsonHelpers.PrettyOptions)
            ?? throw new InvalidDataException($"Launcher room profile is empty: {path}");
        if (profile.SchemaVersion < LauncherRoomProfile.CurrentSchemaVersion &&
            legacyRules?.LegacyDisablePreRound is { } legacyPreRound)
            profile.DisablePreRound = legacyPreRound;
        profile.Normalize();
        return profile;
    }

    public static void Save(string path, LauncherRoomProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temp = path + ".tmp";
        File.WriteAllText(temp,
            JsonSerializer.Serialize(profile, JsonHelpers.PrettyOptions) + Environment.NewLine,
            new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>
    /// One-time import of the launcher's old map/mode/UseProxy fields from the
    /// previous settings.json. It never reads Tonga.cfg or a password.
    /// </summary>
    public static bool MigrateFromLegacySettings(string legacySettingsPath, string profilePath)
    {
        if (File.Exists(profilePath) || !File.Exists(legacySettingsPath))
            return false;

        try
        {
            var node = JsonNode.Parse(File.ReadAllText(legacySettingsPath, Encoding.UTF8));
            if (node is not JsonObject root)
                return false;

            var levelNode = FindProperty(root, "hostLevel");
            var modeNode = FindProperty(root, "hostMode");
            var proxyNode = FindProperty(root, "hostUseProxy");
            if (levelNode is null && modeNode is null && proxyNode is null)
                return false;

            var profile = new LauncherRoomProfile
            {
                Level = ReadString(levelNode, string.Empty),
                Mode = ReadString(modeNode, "Conquest0"),
                UseProxy = ReadBoolean(proxyNode, false)
            };
            Save(profilePath, profile);
            return true;
        }
        catch
        {
            // A malformed legacy file must not block startup or overwrite a
            // new profile.
            return false;
        }
    }

    private static JsonNode? FindProperty(JsonObject root, string name)
    {
        foreach (var pair in root)
        {
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
                return pair.Value;
        }

        return null;
    }

    private static string ReadString(JsonNode? node, string fallback)
    {
        if (node is JsonValue value && value.TryGetValue<string>(out var text))
            return text;
        return node?.ToString() ?? fallback;
    }

    private static bool ReadBoolean(JsonNode? node, bool fallback)
    {
        if (node is not JsonValue value)
            return fallback;
        if (value.TryGetValue<bool>(out var boolean))
            return boolean;
        if (value.TryGetValue<int>(out var integer))
            return integer != 0;
        if (value.TryGetValue<string>(out var text))
            return bool.TryParse(text, out var parsed) ? parsed : fallback;
        return fallback;
    }
}
