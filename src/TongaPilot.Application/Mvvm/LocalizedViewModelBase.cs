using TongaPilot.Application.Launcher;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.Application.Mvvm;

/// <summary>
/// Common view-model lifecycle: subscribes to the single localization service
/// so a language switch raises change notifications for every computed text
/// without recreating pages, sessions or drafts.
/// </summary>
public abstract class LocalizedViewModelBase : ObservableObject, IPageViewModel
{
    private bool _disposed;

    protected LocalizedViewModelBase(LauncherContext context, string pageId, string titleSource, bool isFeaturePage = true)
    {
        Context = context ?? throw new ArgumentNullException(nameof(context));
        PageId = pageId;
        TitleSource = titleSource;
        IsFeaturePage = isFeaturePage;
        Localization = context.Localization;
        Localization.LanguageChanged += OnLanguageChanged;
    }

    protected LauncherContext Context { get; }
    protected LocalizationService Localization { get; }
    public string PageId { get; }
    public string TitleSource { get; }
    public string Title => LauncherLocalization.T(TitleSource);
    /// <summary>Original HUD technical marker shown beside the page title.</summary>
    public string TechMarker => PageId switch
    {
        PageIds.MainMenu => "// COMMAND DECK",
        PageIds.OnlineSetup => "// ONLINE ROOM SETUP",
        PageIds.OnlineRoomDetail => "// ONLINE ROOM DETAIL",
        PageIds.RoomConsole => "// ROOM CONSOLE",
        PageIds.LanSetup => "// LAN ROOM SETUP",
        PageIds.LanRoomDetail => "// LAN ROOM DETAIL",
        PageIds.LanRoom => "// LAN ROOM CONTROL",
        PageIds.Rotation => "// MAP ROTATION",
        PageIds.Help => "// PLAYER GUIDE",
        _ => string.Empty
    };
    public bool IsFeaturePage { get; }

    public virtual void OnActivated()
    {
    }

    public virtual void OnDeactivated()
    {
    }

    public virtual void OnFeatureAccessChanged(bool granted)
    {
    }

    public virtual Task<bool> ConfirmCloseAsync() => Task.FromResult(true);

    protected virtual void RefreshLocalization()
    {
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (_disposed)
            return;
        RefreshLocalization();
        RaiseAllPropertiesChanged();
    }

    protected static string T(string source) => LauncherLocalization.T(source);
    protected static string F(string format, params object?[] args) => LauncherLocalization.F(format, args);

    public virtual void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Localization.LanguageChanged -= OnLanguageChanged;
        GC.SuppressFinalize(this);
    }
}
