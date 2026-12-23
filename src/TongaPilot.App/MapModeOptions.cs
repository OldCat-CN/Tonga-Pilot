using System;
using System.Collections.Generic;

namespace TongaPilot;

/// <summary>
/// Neutral suggestion hub between the online directory and any page that wants
/// to offer map/mode choices. Online and LAN pages subscribe independently and
/// never reference each other.
/// </summary>
internal sealed class MapModeOptions
{
    private readonly HashSet<string> _maps = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _modes = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public event Action<string>? MapSuggested;
    public event Action<string>? ModeSuggested;

    public void SuggestMap(string? map)
    {
        if (string.IsNullOrWhiteSpace(map))
            return;

        var value = map.Trim();
        if (!TongaPilot.Core.BattlefieldMapCatalog.IsSelectablePath(value))
            return;
        lock (_gate)
        {
            if (!_maps.Add(value))
                return;
        }

        MapSuggested?.Invoke(value);
    }

    public void SuggestMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode) || string.Equals(mode.Trim(), "0", StringComparison.Ordinal))
            return;

        var value = mode.Trim();
        lock (_gate)
        {
            if (!_modes.Add(value))
                return;
        }

        ModeSuggested?.Invoke(value);
    }
}
