using Microsoft.UI.Xaml.Controls;
using TongaPilot.Application.Services;
using TongaPilot.Core;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class AppliedModsPage : UserControl
{
    public AppliedModsPage(AppliedModsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ViewModel.Details.Changed += OnDetailsChanged;
    }

    public AppliedModsViewModel ViewModel { get; }

    private void OnDetailsChanged(object? sender, EventArgs e)
    {
        if (ViewModel.Details.Presentation is not { } details)
            return;
        DetailsCard.Show(details, ViewModel.Details.Icon, OpenSource, DetailsNote(details));
    }

    private static void OpenSource(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http") ||
            !string.IsNullOrEmpty(uri.UserInfo))
            return;
        _ = Windows.System.Launcher.LaunchUriAsync(uri);
    }

    private static string DetailsNote(PluginDetailsPresentation details) =>
        details.Badges.Any(badge => string.Equals(
            badge.Text, LauncherLocalization.T("仅基础信息"), StringComparison.Ordinal))
            ? LauncherLocalization.T("仅显示清单中已有的基础信息；该条目没有本机已验证的模组库详情快照，本页不会联网补全。")
            : LauncherLocalization.T("详情来自本机已验证的模组库快照，不会在打开详情时联网更新。");
}
