using TongaPilot.Core;

namespace TongaPilot.Application.Services;

/// <summary>
/// Memory-only record of the MOD manifest actually loaded by the BFV session
/// started through this launcher. An empty known manifest and an unknown state
/// are deliberately different: only a known manifest can be used for a check.
/// </summary>
public sealed class ModLaunchSession
{
    private ModManifest? _current;
    private int _known;

    public event EventHandler? Changed;

    public bool IsKnown => Volatile.Read(ref _known) != 0;
    public ModManifest? Current => Volatile.Read(ref _current);

    public void SetKnown(ModManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        Volatile.Write(ref _current, manifest);
        Volatile.Write(ref _known, 1);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetUnknown()
    {
        if (!IsKnown && Current is null)
            return;
        Volatile.Write(ref _current, null);
        Volatile.Write(ref _known, 0);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        if (!IsKnown && Current is null)
            return;
        Volatile.Write(ref _current, null);
        Volatile.Write(ref _known, 0);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Creates a network-safe manifest from the active build's ordered loaded
    /// MOD list. Display text is clamped; a malformed active record yields null
    /// so the game session is treated as unknown rather than partially matched.
    /// </summary>
    public static ModManifest? TryFromBuiltMods(IReadOnlyList<BuiltModInfo>? mods)
    {
        if (mods is null)
            return null;
        var entries = new List<ModManifestEntry>(mods.Count);
        foreach (var mod in mods)
        {
            if (mod is null)
                return null;
            try
            {
                entries.Add(ModManifestEntry.Create(
                    string.IsNullOrWhiteSpace(mod.Title) ? mod.Name : mod.Title,
                    mod.Author,
                    mod.Version,
                    mod.Sha256));
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        return ModManifest.TryCreate(entries, out var manifest, out _) ? manifest : null;
    }
}
