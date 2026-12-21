using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace TongaPilot.Core;

/// <summary>
/// Launcher-local preferences. Game/runtime settings stay in Tonga.cfg.
/// </summary>
public sealed class LauncherSettings
{
    public const int MinRconAuthTimeoutSeconds = 1;
    public const int MaxRconAuthTimeoutSeconds = 60;

    public string BfvPath { get; set; } = string.Empty;
    public string TongaDllPath { get; set; } = string.Empty;
    public bool TongaDllPathExplicit { get; set; }
    public string ControlHost { get; set; } = "127.0.0.1";
    public int ControlPort { get; set; }
    public int RconAuthTimeoutSeconds { get; set; } = RconClient.DefaultAuthenticationTimeoutSeconds;
    public int MaxPages { get; set; } = TongaApiClient.DefaultMaxPages;
    public string HostLevel { get; set; } = string.Empty;
    public string HostMode { get; set; } = "Conquest0";
    public bool HostUseProxy { get; set; }
    public bool AutoRefresh { get; set; }
    public string Language { get; set; } = LauncherLocalization.DefaultLanguage;

    public static LauncherSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return new LauncherSettings();
            var json = JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(path, Encoding.UTF8), JsonHelpers.PrettyOptions);
            var settings = json ?? new LauncherSettings();
            if (settings.RconAuthTimeoutSeconds is < MinRconAuthTimeoutSeconds or > MaxRconAuthTimeoutSeconds)
                settings.RconAuthTimeoutSeconds = RconClient.DefaultAuthenticationTimeoutSeconds;
            return settings;
        }
        catch
        {
            return new LauncherSettings();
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
