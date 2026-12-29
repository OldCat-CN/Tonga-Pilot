namespace TongaPilot.Core;

/// <summary>
/// Resolves and validates the upstream branch used for Tonga-Bots. Debug
/// builds may select a branch; Release builds always resolve the default
/// main branch regardless of a stored selection.
/// </summary>
public static class BotPluginBranchPolicy
{
    public const string DefaultBranch = "main";
    public const int MaxLength = 200;

#if DEBUG
    private const bool DefaultAllowSelection = true;
#else
    private const bool DefaultAllowSelection = false;
#endif

    public static bool AllowSelection => DefaultAllowSelection;

    public static string Resolve(string? requested, bool allowSelection = DefaultAllowSelection)
    {
        if (!allowSelection)
            return DefaultBranch;
        return TryParse(requested, out var branch) ? branch! : DefaultBranch;
    }

    /// <summary>
    /// Validates a Git branch name and removes an optional refs/heads/ prefix.
    /// </summary>
    public static bool TryParse(string? value, out string? branch)
    {
        branch = null;
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > MaxLength)
            return false;
        const string headPrefix = "refs/heads/";
        if (text.StartsWith(headPrefix, StringComparison.Ordinal))
            text = text[headPrefix.Length..];
        if (text.Length == 0 || text.Length > MaxLength || text == "@")
            return false;
        if (text.StartsWith('/') || text.EndsWith('/') || text.StartsWith('.') || text.EndsWith('.'))
            return false;
        if (text.Contains("//", StringComparison.Ordinal) ||
            text.Contains("..", StringComparison.Ordinal) ||
            text.Contains("@{", StringComparison.Ordinal) ||
            text.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
            return false;
        foreach (var c in text)
        {
            if (c <= '\u0020' || c == '\u007f' || "~^:?*[\\".Contains(c))
                return false;
        }
        foreach (var component in text.Split('/'))
        {
            if (component.Length == 0 ||
                component.StartsWith('.') ||
                component.EndsWith(".lock", StringComparison.OrdinalIgnoreCase) ||
                component.EndsWith('.'))
                return false;
        }
        branch = text;
        return true;
    }
}
