namespace TongaPilot.Core;

/// <summary>
/// Converts the TONGA directory refresh-rate value to the Hertz figure shown
/// in the original launcher. Values 0, 1 and 2 are the launcher's legacy
/// 30/60/144 Hz indexes; larger positive values are treated as direct Hz for
/// compatibility with the local host setting and LL1 offer field.
/// </summary>
public static class ServerRefreshRate
{
    public static int? GetDisplayHertz(int tickRate)
    {
        if (tickRate < 0)
            return null;

        return tickRate switch
        {
            0 => 30,
            1 => 60,
            2 => 144,
            _ => tickRate
        };
    }
}
