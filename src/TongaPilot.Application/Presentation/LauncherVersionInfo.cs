namespace TongaPilot.Application.Presentation;

public sealed record LauncherVersionInfo(string Number, string? UpdateFlavor)
{
    public string Display => "v" + Number;
    public string UserAgent => "Tonga-Pilot/" + Number;
}
