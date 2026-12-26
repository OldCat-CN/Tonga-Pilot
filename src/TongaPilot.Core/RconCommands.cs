using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace TongaPilot.Core;

/// <summary>
/// JSON command builders for the local TONGA/remote-control protocol.
/// The wire protocol is length-prefixed compact JSON and uses the fixed
/// TONGA password salt "w1@f._KDSFXV".
/// </summary>
public static class RconCommands
{
    public const string PasswordSalt = "w1@f._KDSFXV";

    public static string HashRconPassword(string password, bool uppercase = false)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes((password ?? string.Empty) + PasswordSalt));
        var text = Convert.ToHexString(digest);
        return uppercase ? text : text.ToLowerInvariant();
    }

    public static JsonObject Authentication(string password)
    {
        return new JsonObject
        {
            ["command"] = "authenticate",
            ["m_Password"] = HashRconPassword(password)
        };
    }

    public static JsonObject KeepAlive() => new() { ["command"] = "keepalive" };

    // The TONGA launcher serializes every scalar in these objects as a JSON
    // string. In particular, port numbers and 0/1 flags are decimal strings;
    // the runtime's JSON reader compares the flag strings against "1".
    private static string Flag(bool value) => value ? "1" : "0";
    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static bool IsFirestormMode(string mode) =>
        string.Equals(mode.Trim(), "DakarSquad0", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode.Trim(), "DakarDuo0", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode.Trim(), "DakarSolo0", StringComparison.OrdinalIgnoreCase);

    public static JsonObject Client(string ipAddress, int port, bool spectator, string? password)
    {
        if (string.IsNullOrWhiteSpace(ipAddress))
            throw new ArgumentException("A server address is required.", nameof(ipAddress));
        if (port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port));

        return new JsonObject
        {
            ["command"] = "client",
            ["m_Ip"] = ipAddress,
            ["m_Port"] = Number(port),
            ["m_IsSpectator"] = Flag(spectator),
            ["m_Password"] = password ?? string.Empty
        };
    }

    public static JsonObject Server(HostSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.ServerName))
            throw new ArgumentException("A server name is required.");
        if (string.IsNullOrWhiteSpace(settings.Level))
            throw new ArgumentException("A level is required.");
        if (string.IsNullOrWhiteSpace(settings.Mode))
            throw new ArgumentException("A game mode is required.");
        if (!BattlefieldModeCatalog.IsCompatible(settings.Level, settings.Mode))
            throw new ArgumentException("The level and game mode are incompatible.", nameof(settings));

        var isFirestorm = IsFirestormMode(settings.Mode);

        return new JsonObject
        {
            ["command"] = "server",
            ["m_ServerName"] = settings.ServerName,
            ["m_Level"] = BattlefieldMapCatalog.ResolveSelection(settings.Level),
            ["m_Mode"] = BattlefieldModeCatalog.Find(settings.Mode)!.ModeId,
            ["m_MaxClientCount"] = Number(isFirestorm ? 60 : settings.MaxPlayers),
            ["m_TicketCountScale"] = Number(settings.TicketCountScale),
            ["m_RoundTimeLimit"] = Number(settings.RoundTimeLimit),
            ["m_IsSpectator"] = Flag(settings.IsSpectator),
            ["m_UseProxy"] = Flag(settings.UseProxy),
            ["m_Tickrate"] = Number(settings.TickRate),
            ["m_DisablePreRound"] = Flag(settings.DisablePreRound),
            ["m_Password"] = settings.ServerPassword ?? string.Empty
        };
    }

    public static JsonObject UpdateServer(HostSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.ServerName))
            throw new ArgumentException("A server name is required.");

        var maxPlayers = IsFirestormMode(settings.Mode) ? 60 : settings.MaxPlayers;
        return new JsonObject
        {
            ["command"] = "updateserver",
            ["m_ServerName"] = settings.ServerName,
            ["m_MaxClientCount"] = Number(maxPlayers),
            ["m_TicketCountScale"] = Number(settings.TicketCountScale),
            ["m_RoundTimeLimit"] = Number(settings.RoundTimeLimit),
            ["m_DisablePreRound"] = Flag(settings.DisablePreRound),
            ["m_Password"] = settings.ServerPassword ?? string.Empty
        };
    }

    public static JsonObject RestartRound() => new() { ["command"] = "restartround" };

    public static JsonObject SwitchTeam(string player)
    {
        if (string.IsNullOrWhiteSpace(player))
            throw new ArgumentException("A player name is required.", nameof(player));
        return new JsonObject
        {
            ["command"] = "switchteam",
            ["m_Player"] = player
        };
    }

    public static JsonObject BanPlayer(string player)
    {
        if (string.IsNullOrWhiteSpace(player))
            throw new ArgumentException("A player name is required.", nameof(player));
        return new JsonObject
        {
            ["command"] = "banplayer",
            ["m_Player"] = player
        };
    }

    public static JsonObject KickPlayer(string player, string? reason = null)
    {
        if (string.IsNullOrWhiteSpace(player))
            throw new ArgumentException("A player name is required.", nameof(player));

        var command = new JsonObject
        {
            ["command"] = "kickplayer",
            ["m_Player"] = player
        };
        if (!string.IsNullOrWhiteSpace(reason))
            command["m_ReasonText"] = reason;
        return command;
    }

    public static JsonObject ConsoleCommand(string command)
    {
        return new JsonObject
        {
            ["command"] = "consolecmd",
            ["m_Value"] = command ?? string.Empty
        };
    }

    /// <summary>
    /// BFV's client console command for leaving the current hosted match and
    /// returning to the frontend. The launcher still treats this as a console
    /// command because the runtime has no dedicated leave-room request.
    /// </summary>
    public static JsonObject ReturnToLobby() => ConsoleCommand("disconnect");

    /// <summary>
    /// Fallback for TONGA runtimes that parse <c>consolecmd</c> values as
    /// <c>Key Value</c> pairs. BFV ignores the extra disconnect argument.
    /// </summary>
    public static JsonObject ReturnToLobbyKeyValue() => ConsoleCommand("disconnect 1");

    public static JsonObject MapRotation(string value)
    {
        if (!RotationText.TryNormalize(value, out var normalized, out _))
            throw new ArgumentException("Invalid map rotation.", nameof(value));

        return new JsonObject
        {
            ["command"] = "maprotation",
            ["m_Value"] = normalized
        };
    }

    public static JsonObject ServerSettings(string value)
    {
        return new JsonObject
        {
            ["command"] = "serversettings",
            ["m_Value"] = value ?? string.Empty
        };
    }
}
