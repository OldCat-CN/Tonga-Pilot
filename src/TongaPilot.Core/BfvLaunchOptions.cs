using System;

namespace TongaPilot.Core;

public enum BfvLaunchMethod
{
    Steam,
    Ea,
    Custom
}

public enum BfvInstallKind
{
    Unknown,
    Steam,
    Ea,
    Epic
}

/// <summary>
/// Launcher-side launch choices for Battlefield V. Steam and EA use the
/// official protocol handlers; the saved setting defaults to Steam. An EA or
/// Epic installation cannot be started through Steam and both use the EA
/// launch protocol, so the effective method falls back to EA without
/// overwriting the player's saved preference. A custom choice is a
/// player-supplied ASCII URI and is validated before use.
/// </summary>
public static class BfvLaunchOptions
{
    public const string SteamAppId = "1238810";
    public const string SteamUri = "steam://run/" + SteamAppId;
    public const string EaUri = "origin://launchgame/196216";
    private const string EaAppContentId = "196216";
    public const string DefaultSettingValue = "steam";
    public const string CustomSettingValue = "custom";
    public const int MaxCustomUriLength = 2048;

    public static BfvLaunchMethod Normalize(string? settingValue)
    {
        var value = settingValue?.Trim();
        if (string.Equals(value, "ea", StringComparison.OrdinalIgnoreCase))
            return BfvLaunchMethod.Ea;
        if (string.Equals(value, CustomSettingValue, StringComparison.OrdinalIgnoreCase))
            return BfvLaunchMethod.Custom;
        return BfvLaunchMethod.Steam;
    }

    public static string ToSettingValue(BfvLaunchMethod method) =>
        method switch
        {
            BfvLaunchMethod.Ea => "ea",
            BfvLaunchMethod.Custom => CustomSettingValue,
            _ => "steam"
        };

    public static string NormalizeSettingValue(string? settingValue) =>
        ToSettingValue(Normalize(settingValue));

    public static string GetUri(BfvLaunchMethod method, string? customUri = null) =>
        method switch
        {
            BfvLaunchMethod.Ea => EaUri,
            BfvLaunchMethod.Custom => NormalizeCustomUri(customUri),
            _ => SteamUri
        };

    public static string GetUriWithLaunchArguments(
        BfvLaunchMethod method,
        string? customUri,
        string launchArguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(launchArguments);
        var encodedArguments = Uri.EscapeDataString(launchArguments);
        return method switch
        {
            BfvLaunchMethod.Steam => SteamUri + "//" + encodedArguments + "/",
            BfvLaunchMethod.Ea =>
                "origin2://game/launch/?offerIds=" + EaAppContentId +
                "&autoDownload=1&cmdParams=" + encodedArguments,
            BfvLaunchMethod.Custom => AddArgumentsToCustomUri(customUri, encodedArguments),
            _ => throw new ArgumentOutOfRangeException(nameof(method))
        };
    }

    public static bool SupportsLaunchArguments(BfvLaunchMethod method, string? customUri = null)
    {
        if (method != BfvLaunchMethod.Custom)
            return true;
        if (!Uri.TryCreate(NormalizeCustomUri(customUri), UriKind.Absolute, out var parsed))
            return false;

        return (parsed.Scheme.Equals("steam", StringComparison.OrdinalIgnoreCase) &&
                parsed.Host.Equals("run", StringComparison.OrdinalIgnoreCase)) ||
               (parsed.Scheme.Equals("origin2", StringComparison.OrdinalIgnoreCase) &&
                parsed.Host.Equals("game", StringComparison.OrdinalIgnoreCase));
    }

    public static string GetModDataLaunchArguments(string modDataPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modDataPath);
        var fullPath = Path.GetFullPath(modDataPath);
        if (fullPath.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || fullPath.Contains('"'))
            throw new ArgumentException("MOD 数据路径无效。", nameof(modDataPath));
        return "-dataPath \"" + fullPath + "\"";
    }

    public static string GetDisplayName(BfvLaunchMethod method) =>
        method switch
        {
            BfvLaunchMethod.Ea => "EA",
            BfvLaunchMethod.Custom => "Custom",
            _ => "Steam"
        };

    public static bool IsValidCustomUri(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
            return false;

        var value = uri.Trim();
        if (value.Length > MaxCustomUriLength)
            return false;

        foreach (var ch in value)
        {
            if (ch > 0x7F || char.IsControl(ch) || char.IsWhiteSpace(ch))
                return false;
        }

        var separator = value.IndexOf("://", StringComparison.Ordinal);
        if (separator <= 0)
            return false;

        var scheme = value[..separator];
        if (string.Equals(scheme, "file", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!Uri.CheckSchemeName(scheme))
            return false;

        return Uri.TryCreate(value, UriKind.Absolute, out var parsed) &&
               parsed.Scheme.Length > 0;
    }

    public static string NormalizeCustomUri(string? uri) =>
        IsValidCustomUri(uri) ? uri!.Trim() : string.Empty;

    private static string AddArgumentsToCustomUri(string? customUri, string encodedArguments)
    {
        var value = NormalizeCustomUri(customUri);
        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed))
            throw new InvalidOperationException("自定义启动 URI 无效。");

        if (parsed.Scheme.Equals("steam", StringComparison.OrdinalIgnoreCase) &&
            parsed.Host.Equals("run", StringComparison.OrdinalIgnoreCase))
            return value.TrimEnd('/') + "//" + encodedArguments + "/";

        if (parsed.Scheme.Equals("origin2", StringComparison.OrdinalIgnoreCase) &&
            parsed.Host.Equals("game", StringComparison.OrdinalIgnoreCase))
            return value + (value.Contains('?') ? "&" : "?") + "cmdParams=" + encodedArguments;

        throw new InvalidOperationException("带 MOD 启动时，自定义 URI 需使用 Steam 或 EA 游戏启动协议。");
    }

    public static BfvLaunchMethod ResolveForInstall(BfvLaunchMethod configured, BfvInstallKind installKind) =>
        configured == BfvLaunchMethod.Steam && !IsSteamLaunchAvailable(installKind)
            ? BfvLaunchMethod.Ea
            : configured;

    public static BfvLaunchMethod ResolveForSettings(
        BfvLaunchMethod configured,
        BfvInstallKind installKind,
        string? customUri)
    {
        if (configured == BfvLaunchMethod.Custom && !IsValidCustomUri(customUri))
            configured = BfvLaunchMethod.Steam;
        return ResolveForInstall(configured, installKind);
    }

    /// <summary>
    /// Steam can start only a Steam installation. EA and Epic installations share
    /// the EA launch protocol; an unknown installation keeps both choices.
    /// </summary>
    public static bool IsSteamLaunchAvailable(BfvInstallKind installKind) =>
        installKind is not (BfvInstallKind.Ea or BfvInstallKind.Epic);

    public static bool IsSelectable(BfvLaunchMethod method, BfvInstallKind installKind) =>
        method != BfvLaunchMethod.Steam || IsSteamLaunchAvailable(installKind);
}
