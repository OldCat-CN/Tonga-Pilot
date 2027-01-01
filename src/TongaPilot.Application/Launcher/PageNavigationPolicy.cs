namespace TongaPilot.Application.Launcher;

/// <summary>
/// Pure navigation rules for transitions that preserve the current page.
/// Opening the MOD catalog from MOD Management keeps the management page and
/// its session draft for the return trip, so it must not trigger the leave
/// confirmation. Every other transition retains the normal confirmation.
/// </summary>
public static class PageNavigationPolicy
{
    public static bool RequiresLeaveConfirmation(string currentPageId, string targetPageId) =>
        !(string.Equals(currentPageId, PageIds.Mods, StringComparison.Ordinal) &&
          string.Equals(targetPageId, PageIds.ModCatalog, StringComparison.Ordinal));
}
