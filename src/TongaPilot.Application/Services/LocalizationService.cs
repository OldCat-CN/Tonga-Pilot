using TongaPilot.Core;

namespace TongaPilot.Application.Services;

public sealed class LocalizationService : ILocalizationEvents
{
    public event EventHandler? LanguageChanged;

    public string CurrentLanguage => LauncherLocalization.CurrentLanguage;

    public void SetLanguage(string? code)
    {
        var normalized = LauncherLocalization.NormalizeLanguage(code);
        if (string.Equals(normalized, LauncherLocalization.CurrentLanguage, StringComparison.OrdinalIgnoreCase))
            return;
        LauncherLocalization.SetLanguage(normalized);
        RaiseLanguageChanged();
    }

    public void RaiseLanguageChanged() => LanguageChanged?.Invoke(this, EventArgs.Empty);

    public static string T(string source) => LauncherLocalization.T(source);
    public static string F(string sourceFormat, params object?[] args) => LauncherLocalization.F(sourceFormat, args);
}
