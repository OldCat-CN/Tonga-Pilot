namespace TongaPilot.Core;

/// <summary>
/// Converts the TONGA directory refresh-rate value to the Hertz figure shown
/// in the original launcher. Values 0, 1 and 2 are the launcher's legacy
/// 30/60/144 Hz indexes; larger positive values are treated as direct Hz for
/// compatibility with the local host setting and LL1 offer field.
/// </summary>
public static class ServerRefreshRate
{
    public const int MinHostRefreshRate = 0;
    public const int MaxHostRefreshRate = 144;

    /// <summary>Refresh-rate choices offered by the launcher room settings.</summary>
    public static readonly int[] HostRefreshRates = { 30, 60, 144 };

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

    /// <summary>
    /// Maps a host refresh-rate value to one of the fixed room-setting
    /// choices. Legacy 0/1/2 indexes mean 30/60/144 Hz; other unsupported
    /// values select the nearest choice.
    /// </summary>
    public static int NormalizeHostRefreshRate(int tickRate)
    {
        if (tickRate is 30 or 60 or 144)
            return tickRate;
        if (tickRate is 0 or 1 or 2)
            return tickRate switch
            {
                0 => 30,
                1 => 60,
                _ => 144
            };

        var best = HostRefreshRates[0];
        var bestDistance = System.Math.Abs((long)tickRate - best);
        for (var i = 1; i < HostRefreshRates.Length; i++)
        {
            var distance = System.Math.Abs((long)tickRate - HostRefreshRates[i]);
            if (distance < bestDistance)
            {
                best = HostRefreshRates[i];
                bestDistance = distance;
            }
        }

        return best;
    }
}
