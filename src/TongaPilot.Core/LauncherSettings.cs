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
    public static readonly IReadOnlyList<int> RoomListPageSizes = Array.AsReadOnly(new[] { 10, 20, 50 });

    public string BfvPath { get; set; } = string.Empty;
    public string BotServerInstancePath { get; set; } = string.Empty;
    public string BotPluginRepositoryUrl { get; set; } = BotPluginRepository.DefaultUrl;
    /// <summary>
    /// Records that the 1.4.x default bot repository has been checked by this
    /// version. Kept in settings.json so a later explicit choice of the old
    /// repository is not rewritten again.
    /// </summary>
    public bool BotPluginRepositoryMigrated { get; set; }
    public string LauncherUpdateRepositoryUrl { get; set; } = LauncherUpdateRepository.DefaultUrl;
    public bool AutoCheckLauncherUpdates { get; set; } = true;
    public string TongaDllPath { get; set; } = string.Empty;
    public bool TongaDllPathExplicit { get; set; }
    public string ControlHost { get; set; } = "127.0.0.1";
    public int ControlPort { get; set; }
    public int RconAuthTimeoutSeconds { get; set; } = RconClient.DefaultAuthenticationTimeoutSeconds;
    public bool AutoRefresh { get; set; }
    public int RoomListPageSize { get; set; } = DefaultRoomListPageSize;
    public string LaunchMethod { get; set; } = BfvLaunchOptions.DefaultSettingValue;
    public string CustomLaunchUri { get; set; } = string.Empty;
    public string Language { get; set; } = LauncherLocalization.DefaultLanguage;
    public string Theme { get; set; } = SystemTheme;

    public static int NormalizeRoomListPageSize(int pageSize) =>
        pageSize is 10 or 20 or 50 ? pageSize : DefaultRoomListPageSize;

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
            var json = JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(path, Encoding.UTF8), JsonHelpers.PrettyOptions);
            var settings = json ?? new LauncherSettings();
            if (settings.RconAuthTimeoutSeconds is < MinRconAuthTimeoutSeconds or > MaxRconAuthTimeoutSeconds)
                settings.RconAuthTimeoutSeconds = RconClient.DefaultAuthenticationTimeoutSeconds;
            settings.RoomListPageSize = NormalizeRoomListPageSize(settings.RoomListPageSize);
            settings.Theme = NormalizeTheme(settings.Theme);
            settings.LaunchMethod = BfvLaunchOptions.NormalizeSettingValue(settings.LaunchMethod);
            settings.CustomLaunchUri = BfvLaunchOptions.NormalizeCustomUri(settings.CustomLaunchUri);
            if (settings.LaunchMethod == BfvLaunchOptions.CustomSettingValue &&
                !BfvLaunchOptions.IsValidCustomUri(settings.CustomLaunchUri))
            {
                settings.LaunchMethod = BfvLaunchOptions.DefaultSettingValue;
            }
            var botPluginRepositoryUrl = settings.BotPluginRepositoryUrl;
            if (string.IsNullOrWhiteSpace(botPluginRepositoryUrl))
            {
                settings.BotPluginRepositoryUrl = BotPluginRepository.DefaultUrl;
            }
            else if (BotPluginRepository.TryParse(botPluginRepositoryUrl, out var botPluginRepository) &&
                     botPluginRepository is not null)
            {
                if (!settings.BotPluginRepositoryMigrated &&
                    string.Equals(botPluginRepository.Url, BotPluginRepository.LegacyDefaultUrl,
                        StringComparison.OrdinalIgnoreCase))
                {
                    botPluginRepository = BotPluginRepository.Default;
                }
                settings.BotPluginRepositoryUrl = botPluginRepository.Url;
            }
            else
            {
                // Keep an invalid user value visible so the update flow can report it instead of
                // silently querying the official repository.
                settings.BotPluginRepositoryUrl = botPluginRepositoryUrl.Trim();
            }
            settings.BotPluginRepositoryMigrated = true;
            settings.LauncherUpdateRepositoryUrl =
                LauncherUpdateRepository.Resolve(settings.LauncherUpdateRepositoryUrl).Url;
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
}
