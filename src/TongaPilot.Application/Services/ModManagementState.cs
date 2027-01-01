using TongaPilot.Core;

namespace TongaPilot.Application.Services;

public enum ModLeavePromptReason
{
    None,
    UnsavedChanges,
    RebuildRequired
}

public readonly record struct ModLeavePromptState(ModLeavePromptReason Reason, int PendingChangeCount)
{
    public bool ShouldPrompt => Reason != ModLeavePromptReason.None;
    public bool RebuildRequired => Reason == ModLeavePromptReason.RebuildRequired;
}

/// <summary>
/// Describes whether leaving MOD management would leave an actionable state
/// behind: either enable/order drafts differ from the active build, or enabled
/// installed plugins have no valid active build to load.
/// </summary>
public static class ModManagementState
{
    public static int CountPendingInstallChanges(int managedChanges, int pendingLocalCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(managedChanges);
        ArgumentOutOfRangeException.ThrowIfNegative(pendingLocalCount);
        return managedChanges + pendingLocalCount;
    }

    public static ModLeavePromptState EvaluateLeavePrompt(
        IReadOnlyList<InstalledMod> mods,
        ModActiveBuildInfo? activeBuild)
    {
        ArgumentNullException.ThrowIfNull(mods);
        var enabledInstalled = mods.Where(mod => mod.Installed && mod.Enabled).ToArray();
        var pendingChanges = CountManagedChanges(enabledInstalled, activeBuild);
        if (pendingChanges == 0)
            return new ModLeavePromptState(ModLeavePromptReason.None, 0);
        return activeBuild is null
            ? new ModLeavePromptState(ModLeavePromptReason.RebuildRequired, pendingChanges)
            : new ModLeavePromptState(ModLeavePromptReason.UnsavedChanges, pendingChanges);
    }

    public static int CountManagedChanges(
        IReadOnlyList<InstalledMod> enabledInstalled,
        ModActiveBuildInfo? active)
    {
        if (active is null)
            return enabledInstalled.Count;
        var activeById = active.Mods.ToDictionary(mod => mod.Id, StringComparer.Ordinal);
        var desiredById = enabledInstalled.ToDictionary(mod => mod.Id, StringComparer.Ordinal);
        var changed = 0;
        foreach (var mod in enabledInstalled)
        {
            if (!activeById.TryGetValue(mod.Id, out var built) ||
                !string.Equals(built.Sha256, mod.Sha256, StringComparison.OrdinalIgnoreCase))
                changed++;
        }
        foreach (var built in active.Mods)
        {
            if (!desiredById.ContainsKey(built.Id))
                changed++;
        }
        if (changed == 0 && enabledInstalled.Count == active.Mods.Count)
        {
            for (var index = 0; index < enabledInstalled.Count; index++)
            {
                if (!string.Equals(enabledInstalled[index].Id, active.Mods[index].Id, StringComparison.Ordinal))
                    changed++;
            }
        }
        return changed;
    }
}
