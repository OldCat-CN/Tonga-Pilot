using System;
using System.Collections.Generic;
using System.Linq;

namespace TongaPilot.Core;

/// <summary>
/// Client-side search over local .fbmod catalog entries. Search only changes
/// which local entries are displayed; it never changes installation state.
/// </summary>
public static class LocalModSearch
{
    public static bool Matches(InstalledMod mod, string? query)
    {
        ArgumentNullException.ThrowIfNull(mod);
        var term = query?.Trim();
        if (string.IsNullOrEmpty(term))
            return true;
        return Contains(mod.Title, term) ||
               Contains(mod.Author, term) ||
               Contains(mod.Category, term) ||
               Contains(mod.Name, term);
    }

    public static IEnumerable<InstalledMod> Filter(IEnumerable<InstalledMod> mods, string? query)
    {
        ArgumentNullException.ThrowIfNull(mods);
        var term = query?.Trim();
        if (string.IsNullOrEmpty(term))
            return mods;
        return mods.Where(mod => Matches(mod, term));
    }

    private static bool Contains(string? value, string query) =>
        !string.IsNullOrEmpty(value) && value.Contains(query, StringComparison.OrdinalIgnoreCase);
}
