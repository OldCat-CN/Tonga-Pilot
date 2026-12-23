using System;

namespace TongaPilot.Core;

public enum BfvLaunchMethod
{
    Steam,
    Ea
}

public enum BfvInstallKind
{
    Unknown,
    Steam,
    Ea
}

/// <summary>
/// Launcher-side launch choices for Battlefield V. Steam and EA use the
/// official protocol handlers; the saved setting defaults to Steam. An EA
/// installation cannot be started through Steam, so the effective method falls
/// back to EA without overwriting the player's saved preference.
/// </summary>
public static class BfvLaunchOptions
{
    public const string SteamAppId = "1238810";
    public const string SteamUri = "steam://run/" + SteamAppId;
    public const string EaUri = "origin://launchgame/196216";
    public const string DefaultSettingValue = "steam";

    public static BfvLaunchMethod Normalize(string? settingValue) =>
        string.Equals(settingValue?.Trim(), "ea", StringComparison.OrdinalIgnoreCase)
            ? BfvLaunchMethod.Ea
            : BfvLaunchMethod.Steam;

    public static string ToSettingValue(BfvLaunchMethod method) =>
        method == BfvLaunchMethod.Ea ? "ea" : "steam";

    public static string NormalizeSettingValue(string? settingValue) =>
        ToSettingValue(Normalize(settingValue));

    public static string GetUri(BfvLaunchMethod method) =>
        method == BfvLaunchMethod.Ea ? EaUri : SteamUri;

    public static string GetDisplayName(BfvLaunchMethod method) =>
        method == BfvLaunchMethod.Ea ? "EA" : "Steam";

    public static BfvLaunchMethod ResolveForInstall(BfvLaunchMethod configured, BfvInstallKind installKind) =>
        configured == BfvLaunchMethod.Steam && installKind == BfvInstallKind.Ea
            ? BfvLaunchMethod.Ea
            : configured;

    public static bool IsSelectable(BfvLaunchMethod method, BfvInstallKind installKind) =>
        method != BfvLaunchMethod.Steam || installKind != BfvInstallKind.Ea;
}
