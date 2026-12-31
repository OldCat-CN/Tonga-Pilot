using TongaPilot.Application.Launcher;

namespace TongaPilot.ViewModels;

/// <summary>Display-only projection of one row in the LAN MOD comparison.</summary>
public sealed record LanModDiffRowViewModel(
    string StatusText,
    string Subtitle,
    RuntimeStatusSeverity Severity,
    string ModTitle,
    string ModMeta,
    string HostVersion,
    string LocalVersion,
    string HostHash,
    string LocalHash,
    string HostHashTip,
    string LocalHashTip);
