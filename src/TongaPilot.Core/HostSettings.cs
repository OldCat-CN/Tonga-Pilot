namespace TongaPilot.Core;

/// <summary>
/// Values sent in the TONGA "server" command. Numeric values are kept as
/// integers because that is how the official launcher serializes them.
/// </summary>
public sealed class HostSettings
{
    public string ServerName { get; set; } = string.Empty;
    public string ServerPassword { get; set; } = string.Empty;
    public string Level { get; set; } = string.Empty;
    public string Mode { get; set; } = "Conquest0";
    public int MaxPlayers { get; set; } = 64;
    public int TicketCountScale { get; set; } = 199;
    public int RoundTimeLimit { get; set; } = 100;
    public int TickRate { get; set; } = 1;
    public bool DisablePreRound { get; set; }
    public bool IsSpectator { get; set; }
    public bool UseProxy { get; set; }

    public static HostSettings FromConfig(TongaConfig config)
    {
        return new HostSettings
        {
            ServerName = config.ServerName,
            ServerPassword = config.ServerPassword,
            MaxPlayers = config.MaxPlayers,
            TicketCountScale = config.TicketCount,
            RoundTimeLimit = config.RoundTime,
            TickRate = config.TickRate,
            DisablePreRound = config.DisablePreRound,
            IsSpectator = config.Spectator
        };
    }

    public void ApplyToConfig(TongaConfig config)
    {
        config.ServerName = ServerName;
        config.ServerPassword = ServerPassword;
        config.MaxPlayers = MaxPlayers;
        config.TicketCount = TicketCountScale;
        config.RoundTime = RoundTimeLimit;
        config.TickRate = TickRate;
        config.DisablePreRound = DisablePreRound;
        config.Spectator = IsSpectator;
    }
}
