namespace TongaPilot.Core;

/// <summary>
/// Values sent in the TONGA "server" command. Numeric values are kept as
/// integers because that is how the official launcher serializes them.
/// Room defaults live in <see cref="LauncherRoomProfile"/> and shared rule
/// values live in <see cref="ServerSettingsProfile"/>; this type is only the
/// transport/editor model and never writes <c>Tonga.cfg</c>.
/// </summary>
public sealed class HostSettings
{
    public static int DefaultMaxPlayersForMode(string? mode) =>
        string.Equals(mode, "DakarSquad0", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode, "DakarDuo0", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode, "DakarSolo0", StringComparison.OrdinalIgnoreCase)
            ? 60 : 64;

    public string ServerName { get; set; } = string.Empty;
    public string ServerPassword { get; set; } = string.Empty;
    public string Level { get; set; } = string.Empty;
    public string Mode { get; set; } = "Conquest0";
    public int MaxPlayers { get; set; } = 64;
    public int TicketCountScale { get; set; } = 199;
    public int RoundTimeLimit { get; set; } = 100;
    public int TickRate { get; set; } = 60;
    public bool DisablePreRound { get; set; } = true;
    public bool IsSpectator { get; set; }
    public bool UseProxy { get; set; }
}
