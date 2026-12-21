using System.Threading.Tasks;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Implemented by the online directory page. The shell can route links and
/// the top-bar refresh button without knowing the page's concrete type.
/// </summary>
internal interface ITongaLinkHandler
{
    Task HandleLinkAsync(TongaLink link);
    Task OpenLinkPromptAsync();
}

/// <summary>
/// Implemented by the online directory page for the shell's "refresh" entry.
/// </summary>
internal interface IOnlineDirectoryController
{
    Task RefreshAsync(bool userInitiated);
    bool IsBusy { get; }
    event System.EventHandler? BusyChanged;
}

/// <summary>
/// Language-independent identity of a map/mode selection. Internal values are
/// preserved across language switches without page-to-page access.
/// </summary>
internal readonly record struct MapModeSelection(string Map, string Mode);
