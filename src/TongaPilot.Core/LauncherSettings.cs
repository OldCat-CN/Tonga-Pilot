using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace TongaPilot.Core;

/// <summary>
/// Launcher-local preferences. Game/runtime settings and room defaults stay
/// in their separate launcher profiles; this file never contains host
/// passwords or RCON credentials.
/// </summary>
public sealed class LauncherSettings
{
    public const int MinRconAuthTimeoutSeconds = 1;
    public const int MaxRconAuthTimeoutSeconds = 60;
    public const int DefaultRoomListPageSize = 20;
    public const string SystemTheme = "system";
    public const string LightTheme = "light";
    public const string DarkTheme = "dark";
    public const string LanDiscoveryAutomatic = "automatic";
    public const string LanDiscoveryManual = "manual";
    public static readonly IReadOnlyList<int> RoomListPageSizes = Array.AsReadOnly(new[] { 10, 20, 50 });

    public string BfvPath { get; set; } = string.Empty;
    public string BotServerInstancePath { get; set; } = string.Empty;
    public string BotPluginRepositoryUrl { get; set; } = BotPluginRepository.DefaultUrl;
    public string BotPluginMirrorUrl { get; set; } = BotPluginRepository.DefaultCnbMirrorUrl;
    public string BotPluginBranch { get; set; } = BotPluginBranchPolicy.DefaultBranch;
    /// <summary>
    /// Records that the 1.4.x default bot repository has been checked by this
    /// version. Kept in settings.json so a later explicit choice of the old
    /// repository is not rewritten again.
    /// </summary>
    public bool BotPluginRepositoryMigrated { get; set; }
    public string LauncherUpdateRepositoryUrl { get; set; } = LauncherUpdateRepository.DefaultUrl;
    public string LauncherUpdateMirrorUrl { get; set; } = LauncherUpdateRepository.DefaultCnbMirrorUrl;
    public string ModCatalogRepositoryUrl { get; set; } = ModCatalogRepository.DefaultGitHubUrl;
    public string ModCatalogMirrorUrl { get; set; } = ModCatalogRepository.DefaultCnbUrl;
    public string ModCatalogBranch { get; set; } = ModCatalogBranchPolicy.DefaultBranch;
    public bool AutoCheckLauncherUpdates { get; set; } = true;
    public string TongaDllPath { get; set; } = string.Empty;
    public bool TongaDllPathExplicit { get; set; }
    public string ControlHost { get; set; } = "127.0.0.1";
    public int ControlPort { get; set; }
    public int RconAuthTimeoutSeconds { get; set; } = RconClient.DefaultAuthenticationTimeoutSeconds;
    public bool AutoRefresh { get; set; }
    public int RoomListPageSize { get; set; } = DefaultRoomListPageSize;
    public Dictionary<string, string> LanDiscoveryModes { get; set; } = new();
    public bool AllowCrossSubnetLanQueries { get; set; }
    public string LaunchMethod { get; set; } = BfvLaunchOptions.DefaultSettingValue;
    public string CustomLaunchUri { get; set; } = string.Empty;
    public string Language { get; set; } = LauncherLocalization.DefaultLanguage;
    public string Theme { get; set; } = SystemTheme;

    public static int NormalizeRoomListPageSize(int pageSize) =>
        pageSize is 10 or 20 or 50 ? pageSize : DefaultRoomListPageSize;

    public static string? NormalizeLanDiscoveryMode(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            LanDiscoveryAutomatic or "auto" => LanDiscoveryAutomatic,
            LanDiscoveryManual => LanDiscoveryManual,
            _ => null
        };

    public static string NormalizeTheme(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            LightTheme => LightTheme,
            DarkTheme => DarkTheme,
            _ => SystemTheme
        };

    public static LauncherSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return new LauncherSettings { BotPluginRepositoryMigrated = true };
            var text = File.ReadAllText(path, Encoding.UTF8);
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            var hasBotMirror = root.ValueKind == JsonValueKind.Object &&
                               root.TryGetProperty("botPluginMirrorUrl", out _);
            var hasLauncherMirror = root.ValueKind == JsonValueKind.Object &&
                                    root.TryGetProperty("launcherUpdateMirrorUrl", out _);
            var hasCatalogMirror = root.ValueKind == JsonValueKind.Object &&
                                   root.TryGetProperty("modCatalogMirrorUrl", out _);
            var settings = JsonSerializer.Deserialize<LauncherSettings>(text, JsonHelpers.PrettyOptions) ??
                           new LauncherSettings();
            if (settings.RconAuthTimeoutSeconds is < MinRconAuthTimeoutSeconds or > MaxRconAuthTimeoutSeconds)
                settings.RconAuthTimeoutSeconds = RconClient.DefaultAuthenticationTimeoutSeconds;
            settings.RoomListPageSize = NormalizeRoomListPageSize(settings.RoomListPageSize);
            settings.LanDiscoveryModes = NormalizeLanDiscoveryModes(settings.LanDiscoveryModes);
            settings.Theme = NormalizeTheme(settings.Theme);
            settings.LaunchMethod = BfvLaunchOptions.NormalizeSettingValue(settings.LaunchMethod);
            settings.CustomLaunchUri = BfvLaunchOptions.NormalizeCustomUri(settings.CustomLaunchUri);
            if (settings.LaunchMethod == BfvLaunchOptions.CustomSettingValue &&
                !BfvLaunchOptions.IsValidCustomUri(settings.CustomLaunchUri))
            {
                settings.LaunchMethod = BfvLaunchOptions.DefaultSettingValue;
            }
            var botPluginRepository = BotPluginRepository.Resolve(settings.BotPluginRepositoryUrl);
            if (!settings.BotPluginRepositoryMigrated &&
                string.Equals(botPluginRepository.Url, BotPluginRepository.LegacyDefaultUrl,
                    StringComparison.OrdinalIgnoreCase))
            {
                botPluginRepository = BotPluginRepository.Default;
            }
            settings.BotPluginRepositoryUrl = botPluginRepository.Url;
            settings.BotPluginRepositoryMigrated = true;
            settings.BotPluginBranch = BotPluginBranchPolicy.TryParse(settings.BotPluginBranch, out var botBranch)
                ? botBranch!
                : BotPluginBranchPolicy.DefaultBranch;
            settings.BotPluginMirrorUrl = hasBotMirror
                ? BotPluginRepository.ResolveMirror(settings.BotPluginMirrorUrl)?.Url ?? string.Empty
                : botPluginRepository.IsOfficial
                    ? BotPluginRepository.DefaultCnbMirrorUrl
                    : string.Empty;
            settings.LauncherUpdateRepositoryUrl =
                LauncherUpdateRepository.Resolve(settings.LauncherUpdateRepositoryUrl).Url;
            settings.LauncherUpdateMirrorUrl = hasLauncherMirror
                ? LauncherUpdateRepository.ResolveMirror(settings.LauncherUpdateMirrorUrl)?.Url ?? string.Empty
                : settings.LauncherUpdateRepositoryUrl == LauncherUpdateRepository.DefaultUrl
                    ? LauncherUpdateRepository.DefaultCnbMirrorUrl
                    : string.Empty;
            if (botPluginRepository.IsCnb)
                settings.BotPluginMirrorUrl = string.Empty;
            if (!botPluginRepository.IsOfficial &&
                string.Equals(settings.BotPluginMirrorUrl, BotPluginRepository.DefaultCnbMirrorUrl,
                    StringComparison.OrdinalIgnoreCase))
                settings.BotPluginMirrorUrl = string.Empty;
            if (!string.Equals(settings.LauncherUpdateRepositoryUrl, LauncherUpdateRepository.DefaultUrl,
                    StringComparison.OrdinalIgnoreCase) &&
                string.Equals(settings.LauncherUpdateMirrorUrl, LauncherUpdateRepository.DefaultCnbMirrorUrl,
                    StringComparison.OrdinalIgnoreCase))
                settings.LauncherUpdateMirrorUrl = string.Empty;
            var catalogRepository = ModCatalogRepository.Resolve(settings.ModCatalogRepositoryUrl);
            settings.ModCatalogRepositoryUrl = catalogRepository.Url;
            settings.ModCatalogMirrorUrl = hasCatalogMirror
                ? ModCatalogRepository.ResolveMirror(settings.ModCatalogMirrorUrl)?.Url ?? string.Empty
                : catalogRepository.IsOfficial
                    ? ModCatalogRepository.DefaultCnbUrl
                    : string.Empty;
            settings.ModCatalogBranch = ModCatalogBranchPolicy.TryParse(
                settings.ModCatalogBranch, out var catalogBranch)
                ? catalogBranch!
                : ModCatalogBranchPolicy.DefaultBranch;
            if (!catalogRepository.IsOfficial &&
                string.Equals(settings.ModCatalogMirrorUrl, ModCatalogRepository.DefaultCnbUrl,
                    StringComparison.OrdinalIgnoreCase))
                settings.ModCatalogMirrorUrl = string.Empty;
            return settings;
        }
        catch
        {
            return new LauncherSettings { BotPluginRepositoryMigrated = true };
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonHelpers.PrettyOptions) + Environment.NewLine,
            new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    private static Dictionary<string, string> NormalizeLanDiscoveryModes(
        Dictionary<string, string>? modes)
    {
        var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (modes is null)
            return normalized;
        foreach (var pair in modes)
        {
            if (string.IsNullOrWhiteSpace(pair.Key))
                continue;
            var mode = NormalizeLanDiscoveryMode(pair.Value);
            if (mode is null)
                continue;
            normalized[pair.Key.Trim()] = mode;
        }
        return normalized;
    }
}
