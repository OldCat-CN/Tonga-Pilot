using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TongaPilot.Application.Services;
using TongaPilot.Core;
using Windows.UI;

namespace TongaPilot.Controls;

/// <summary>
/// Read-only catalog details rendered inside the shared HUD modal host. The
/// control only displays the presentation passed to it and can open the
/// declared project source page; it never changes MOD management state.
/// </summary>
public sealed partial class PluginDetailsCard : UserControl
{
    private Action<string>? _openSource;
    private string _sourceUrl = string.Empty;
    private bool _technicalExpanded = true;

    public PluginDetailsCard()
    {
        InitializeComponent();
        ApplyStaticText();
    }

    public void Show(
        PluginDetailsPresentation details,
        ImageSource? icon,
        Action<string> openSource,
        string? sourceNote = null)
    {
        ArgumentNullException.ThrowIfNull(details);
        _openSource = openSource;
        _sourceUrl = details.SourceUrl;
        TitleText.Text = details.Title;
        MetaText.Text = details.MetaText;
        StateText.Text = details.StateText;
        StateDot.Fill = BrushFor(details.StateKind);
        StateText.Foreground = BrushFor(details.StateKind);
        SummaryText.Text = details.Summary;
        DescriptionText.Text = details.Description;
        var hasDescription = !string.IsNullOrWhiteSpace(details.Description);
        DescriptionLabel.Visibility = hasDescription ? Visibility.Visible : Visibility.Collapsed;
        DescriptionText.Visibility = hasDescription ? Visibility.Visible : Visibility.Collapsed;
        DependencyNote.Text = details.DependencyNote;
        SourceNameText.Text = details.SourceName;
        SourceVersionText.Text = details.SourceVersion;
        SourceMatchText.Text = details.SourceMatchText;
        SourceNote.Text = string.IsNullOrWhiteSpace(sourceNote)
            ? LauncherLocalization.T("详情来自已验证的目录快照，不会在打开弹窗时联网更新。")
            : sourceNote;

        IconImage.Source = icon;
        IconImage.Visibility = icon is null ? Visibility.Collapsed : Visibility.Visible;
        IconFallback.Visibility = icon is null ? Visibility.Visible : Visibility.Collapsed;

        VersionTileValue.Text = details.TechnicalFacts.Count > 0
            ? details.TechnicalFacts[0].Value
            : details.VersionText;
        SizeTileValue.Text = details.TechnicalFacts.Count > 1
            ? details.TechnicalFacts[1].Value
            : string.Empty;
        UpdatedTileValue.Text = details.UpdatedText;
        StateTileValue.Text = details.StateText;
        StateTileValue.Foreground = BrushFor(details.StateKind);

        BadgesHost.Children.Clear();
        foreach (var badge in details.Badges)
            BadgesHost.Children.Add(BuildBadge(badge));
        BadgesHost.Children.Add(new TextBlock
        {
            Text = details.VersionText,
            Style = TryStyle("TongaCaption"),
            Foreground = BrushFor(UserMessageKind.Information),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(3, 0, 0, 0)
        });

        TagsHost.Children.Clear();
        foreach (var tag in details.Tags)
        {
            TagsHost.Children.Add(new Border
            {
                Background = Solid(0x16, 0x02, 0x0B, 0x13),
                BorderBrush = Solid(0x4A, 0x69, 0xB5, 0xC8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 1, 7, 1),
                CornerRadius = new CornerRadius(2),
                Child = new TextBlock
                {
                    Text = tag,
                    FontSize = 10.5,
                    Foreground = ResourceBrush("TongaTextSecondaryBrush")
                }
            });
        }
        TagsHost.Visibility = details.Tags.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        var dependencies = details.Dependencies;
        var dependencyCount = dependencies.Count;
        var incompatibleLabel = LauncherLocalization.T("不兼容");
        var allIncompatible = dependencyCount > 0 &&
                              dependencies.All(dependency =>
                                  string.Equals(dependency.Label, incompatibleLabel, StringComparison.Ordinal));
        DependencyCountBadge.Visibility = dependencyCount == 0 ? Visibility.Collapsed : Visibility.Visible;
        DependencyStats.Visibility = dependencyCount == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (dependencyCount > 0)
        {
            DependencyCountText.Text = dependencyCount.ToString();
            DependencyCountCaption.Text = LauncherLocalization.T(allIncompatible ? "项不兼容" : "项依赖提示");
            DependencyCountBadgeText.Text = LauncherLocalization.F(
                allIncompatible ? "{0} 项不兼容" : "{0} 项依赖提示", dependencyCount);
        }

        DependenciesHost.Children.Clear();
        if (dependencyCount == 0)
        {
            DependenciesHost.Children.Add(new TextBlock
            {
                Text = LauncherLocalization.T("无"),
                FontSize = 12,
                Foreground = ResourceBrush("TongaTextSecondaryBrush")
            });
        }
        else
        {
            for (var index = 0; index < dependencyCount; index++)
            {
                var dependency = dependencies[index];
                if (index > 0)
                {
                    DependenciesHost.Children.Add(new Border
                    {
                        Height = 1,
                        Background = ResourceBrush("TongaSeparatorBrush"),
                        Opacity = 0.5,
                        Margin = new Thickness(0, 3, 0, 3)
                    });
                }

                var row = new StackPanel { Spacing = 3 };
                var header = new Grid { ColumnSpacing = 8 };
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                header.Children.Add(BuildDependencyChip(dependency.Label));
                var value = new TextBlock
                {
                    Text = dependency.Value,
                    FontSize = 12.5,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = ResourceBrush("TongaTextPrimaryBrush"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(value, 1);
                header.Children.Add(value);
                row.Children.Add(header);
                if (!string.IsNullOrWhiteSpace(dependency.Note))
                {
                    row.Children.Add(new TextBlock
                    {
                        Text = dependency.Note,
                        Style = TryStyle("TongaCaption"),
                        TextWrapping = TextWrapping.Wrap
                    });
                }
                DependenciesHost.Children.Add(row);
            }
        }

        FactsHost.Children.Clear();
        foreach (var fact in details.TechnicalFacts)
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var label = new TextBlock
            {
                Text = fact.Label,
                Style = TryStyle("TongaCaption")
            };
            var value = new TextBlock
            {
                Text = fact.Value,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Foreground = ResourceBrush("TongaTextSecondaryBrush")
            };
            if (fact.Monospace)
                value.FontFamily = new FontFamily("Consolas");
            Grid.SetColumn(value, 1);
            row.Children.Add(label);
            row.Children.Add(value);
            FactsHost.Children.Add(row);
        }

        var canOpenSource = Uri.TryCreate(details.SourceUrl, UriKind.Absolute, out var source) &&
                            source.Scheme is "https" or "http" &&
                            string.IsNullOrEmpty(source.UserInfo);
        SourceButton.Visibility = canOpenSource ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(
            SourceButton, LauncherLocalization.T("打开来源页"));
    }

    private void ApplyStaticText()
    {
        SummaryLabel.Text = LauncherLocalization.T("简介");
        DescriptionLabel.Text = LauncherLocalization.T("说明");
        TechnicalLabel.Text = LauncherLocalization.T("技术信息");
        TechnicalHint.Text = LauncherLocalization.T("文件 · 大小 · SHA-256");
        DependencyTitle.Text = LauncherLocalization.T("依赖与兼容");
        SourceTitle.Text = LauncherLocalization.T("来源与版本");
        SourceNameLabel.Text = LauncherLocalization.T("来源目录");
        SourceVersionLabel.Text = LauncherLocalization.T("目录版本");
        SourceMatchLabel.Text = LauncherLocalization.T("版本匹配");
        SourceNote.Text = LauncherLocalization.T("详情来自已验证的目录快照，不会在打开弹窗时联网更新。");
        SourceButton.Content = LauncherLocalization.T("打开来源页");
        AutomationProperties.SetName(SourceButton, LauncherLocalization.T("打开来源页"));
        VersionTileLabel.Text = LauncherLocalization.T("版本");
        SizeTileLabel.Text = LauncherLocalization.T("大小");
        UpdatedTileLabel.Text = LauncherLocalization.T("更新日期");
        StateTileLabel.Text = LauncherLocalization.T("状态");
    }

    private void TechnicalButton_Click(object sender, RoutedEventArgs e)
    {
        _technicalExpanded = !_technicalExpanded;
        TechnicalPanel.Visibility = _technicalExpanded ? Visibility.Visible : Visibility.Collapsed;
        TechnicalChevron.Glyph = _technicalExpanded ? "\uE70D" : "\uE76C";
    }

    private void SourceButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_sourceUrl))
            _openSource?.Invoke(_sourceUrl);
    }

    private Border BuildBadge(PluginDetailBadge badge)
    {
        var (background, border) = badge.Kind switch
        {
            UserMessageKind.Warning => (Solid(0x24, 0xFF, 0xCB, 0x7D), Solid(0x8A, 0xFF, 0xCB, 0x7D)),
            UserMessageKind.Success => (Solid(0x14, 0x5C, 0xF2, 0xC3), Solid(0x6B, 0x5C, 0xF2, 0xC3)),
            UserMessageKind.Error => (Solid(0x22, 0xFF, 0x63, 0x77), Solid(0x8A, 0xFF, 0x63, 0x77)),
            _ => (Solid(0x1A, 0x00, 0xCE, 0xE8), Solid(0x6A, 0x69, 0xDF, 0xEF))
        };
        return new Border
        {
            Background = background,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 1, 6, 1),
            CornerRadius = new CornerRadius(2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = badge.Text,
                FontSize = 10.5,
                Foreground = BrushFor(badge.Kind)
            }
        };
    }

    private Border BuildDependencyChip(string label)
    {
        var incompatible = string.Equals(label, LauncherLocalization.T("不兼容"), StringComparison.Ordinal);
        var recommended = string.Equals(label, LauncherLocalization.T("建议搭配"), StringComparison.Ordinal);
        var (background, border, foreground) = incompatible
            ? (Solid(0x24, 0xFF, 0xCB, 0x7D), Solid(0x8A, 0xFF, 0xCB, 0x7D), BrushFor(UserMessageKind.Warning))
            : recommended
                ? (Solid(0x14, 0x5C, 0xF2, 0xC3), Solid(0x6B, 0x5C, 0xF2, 0xC3), BrushFor(UserMessageKind.Success))
                : (Solid(0x1A, 0x00, 0xCE, 0xE8), Solid(0x6A, 0x69, 0xDF, 0xEF), BrushFor(UserMessageKind.Information));
        return new Border
        {
            Background = background,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(7, 1, 7, 1),
            CornerRadius = new CornerRadius(3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = label,
                FontSize = 10.5,
                Foreground = foreground
            }
        };
    }

    private static Brush BrushFor(UserMessageKind kind) => kind switch
    {
        UserMessageKind.Warning => ResourceBrush("TongaWarningBrush"),
        UserMessageKind.Success => ResourceBrush("TongaSuccessBrush"),
        UserMessageKind.Error => ResourceBrush("TongaErrorBrush"),
        _ => ResourceBrush("TongaAccentBrush")
    };

    private static Brush ResourceBrush(string key) =>
        Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush
            ? brush
            : new SolidColorBrush(Color.FromArgb(255, 176, 220, 233));

    private static Style? TryStyle(string key) =>
        Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(key, out var value) ? value as Style : null;

    private static SolidColorBrush Solid(byte a, byte r, byte g, byte b) =>
        new(Color.FromArgb(a, r, g, b));
}
