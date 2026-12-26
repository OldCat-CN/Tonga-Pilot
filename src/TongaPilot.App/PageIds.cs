namespace TongaPilot;

/// <summary>
/// Stable page identifiers used by the page registry and navigation service.
/// Feature pages never compare against concrete MainForm fields.
/// </summary>
internal static class PageIds
{
    public const string MainMenu = "main-menu";
    public const string OnlineSetup = "online-setup";
    public const string RoomConsole = "room-console";
    public const string OnlineList = "online-list";
    public const string OnlineRoomDetail = "online-room-detail";
    public const string LanSetup = "lan-setup";
    public const string LanRoom = "lan-room";
    public const string LanList = "lan-list";
    public const string LanRoomDetail = "lan-room-detail";
    public const string Rotation = "rotation";
    public const string ServerSettings = "server-settings";
    public const string BotBehavior = "bot-behavior";
    public const string Console = "console";
    public const string Help = "help";

    /// <summary>The settings page is owned by the shell, not the feature page registry.</summary>
    public const string Settings = "settings";
}
