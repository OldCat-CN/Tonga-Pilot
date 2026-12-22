namespace TongaPilot.Core;

/// <summary>
/// Optional, user-triggered import of the original TONGA host defaults. Only
/// non-secret server fields are copied; join and RCON passwords are never
/// imported, and Tonga.cfg is never modified here.
/// </summary>
public static class LegacyTongaHostImport
{
    public static HostSettings ReadNonSecretHostDefaults(TongaConfig config)
    {
        return new HostSettings
        {
            ServerName = config.ServerName,
            ServerPassword = string.Empty,
            MaxPlayers = config.MaxPlayers,
            TicketCountScale = config.TicketCount,
            RoundTimeLimit = config.RoundTime,
            TickRate = config.TickRate,
            DisablePreRound = config.DisablePreRound,
            IsSpectator = config.Spectator
        };
    }
}
