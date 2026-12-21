using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TongaPilot.Core;

/// <summary>
/// Compatibility view over <c>%APPDATA%\TONGA\Tonga.cfg</c>.
/// Unknown properties and their original JSON types are retained.
/// </summary>
public sealed class TongaConfig
{
    private TongaConfig(JsonObject root)
    {
        Root = root;
    }

    public JsonObject Root { get; }

    public static TongaConfig CreateEmpty() => new(new JsonObject());

    public static TongaConfig Load(AppPaths paths)
    {
        if (!File.Exists(paths.ConfigPath))
            return new TongaConfig(new JsonObject());

        var text = File.ReadAllText(paths.ConfigPath, Encoding.UTF8);
        if (string.IsNullOrWhiteSpace(text))
            return new TongaConfig(new JsonObject());

        var node = JsonNode.Parse(text);
        if (node is not JsonObject obj)
            throw new InvalidDataException($"Tonga.cfg is not a JSON object: {paths.ConfigPath}");

        return new TongaConfig(obj);
    }

    public string ServerName
    {
        get => Get("server_name");
        set => Set("server_name", value);
    }

    public string ServerPassword
    {
        get => Get("server_password");
        set => Set("server_password", value);
    }

    public string RconPassword
    {
        get => Get("rcon_pass");
        set => Set("rcon_pass", value);
    }

    public string RconPort
    {
        get => Get("rcon_port");
        set => Set("rcon_port", value);
    }

    public string Hostname
    {
        get => Root.GetString("hostname") ?? "127.0.0.1";
        set => Set("hostname", value);
    }

    public string LanIp
    {
        get => Get("lanip");
        set => Set("lanip", value);
    }

    public string Language
    {
        get => Get("lang");
        set => Set("lang", value);
    }

    public string LastMap
    {
        get => Get("last_map");
        set => Set("last_map", value);
    }

    public string LastMode
    {
        get => Get("last_mode");
        set => Set("last_mode", value);
    }

    public int MaxPlayers
    {
        get => Root.GetInt32("max_players", 64);
        set => Set("max_players", Math.Clamp(value, 1, 256).ToString());
    }

    public int RoundTime
    {
        get => Root.GetInt32("roundtime", 100);
        set => Set("roundtime", value.ToString());
    }

    public int TicketCount
    {
        get => Root.GetInt32("ticketcount", 199);
        set => Set("ticketcount", value.ToString());
    }

    public int TickRate
    {
        get => Root.GetInt32("tickrate", 1);
        set => Set("tickrate", value.ToString());
    }

    /// <summary>
    /// The original launcher stores the NO_PREROUND flag in the
    /// <c>preround</c> property: "1" disables the preparation period.
    /// </summary>
    public bool DisablePreRound
    {
        get => Root.GetBool("preround", false);
        set => Set("preround", value ? "1" : "0");
    }

    public bool Spectator
    {
        get => Root.GetBool("spectator", false);
        set => Set("spectator", value ? "1" : "0");
    }

    /// <summary>
    /// Reads an IPv4 endpoint from lanip. The remote-control port used by the
    /// current runtime is the last component of this value.
    /// </summary>
    public int? TryGetLanEndpointPort()
    {
        var lanIp = LanIp.Trim();
        var colon = lanIp.LastIndexOf(':');
        if (colon <= 0 || colon == lanIp.Length - 1)
            return null;

        return int.TryParse(lanIp[(colon + 1)..], out var port) && port is > 0 and <= 65535
            ? port
            : null;
    }

    public string Get(string key) => Root.GetString(key) ?? string.Empty;

    public void Set(string key, string value)
    {
        Root[key] = value;
    }

    public string EnsureRconPassword()
    {
        if (!string.IsNullOrEmpty(RconPassword))
            return RconPassword;

        const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        var bytes = RandomNumberGenerator.GetBytes(16);
        var chars = new char[bytes.Length];
        for (var i = 0; i < chars.Length; i++)
            chars[i] = alphabet[bytes[i] % alphabet.Length];
        RconPassword = new string(chars);
        return RconPassword;
    }

    public TongaConfig Clone()
    {
        return new TongaConfig((JsonObject)Root.DeepClone());
    }
}

public static class TongaConfigStore
{
    public static void Save(TongaConfig config, AppPaths paths)
    {
        Directory.CreateDirectory(paths.RoamingDirectory);
        var json = config.Root.ToJsonString(JsonHelpers.PrettyOptions) + Environment.NewLine;
        var temp = paths.ConfigPath + ".launcher.tmp";
        File.WriteAllText(temp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temp, paths.ConfigPath, overwrite: true);
    }
}
