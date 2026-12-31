using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using TongaPilot.Application.Services;
using TongaPilot.Controls;
using TongaPilot.Core;
using Windows.System;
using Windows.UI;
using Windows.UI.Text;

namespace TongaPilot.Platform;

internal enum HudDialogChoice
{
    Close,
    Primary,
    Secondary,
    Tertiary
}

/// <summary>
/// Modal HUD dialogs replacing the standard ContentDialog look. The overlay is
/// a full-window Grid; the frame, title, close glyph, message area and buttons
/// use the original dark HUD styling and the old right-to-left button layout.
/// </summary>
internal sealed class HudDialogHost : Grid
{
    private readonly record struct ButtonSpec(string Text, HudDialogChoice Choice, bool Accent, bool Danger);

    private TaskCompletionSource<HudDialogChoice>? _pending;
    private bool _allowClose;
    private bool _showing;
    private Control? _previousFocus;
    private TextBlock? _progressMessage;
    private ProgressBar? _progressBar;

    public HudDialogHost()
    {
        Visibility = Visibility.Collapsed;
        Background = new SolidColorBrush(Color.FromArgb(165, 1, 6, 11));
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        IsTabStop = false;
        Padding = new Thickness(24);
        KeyDown += OnHostKeyDown;
    }

    public bool IsShowing => _showing;

    public async Task ShowMessageAsync(string title, string message, UserMessageKind kind)
    {
        var accent = kind switch
        {
            UserMessageKind.Error => "TongaErrorBrush",
            UserMessageKind.Warning => "TongaWarningBrush",
            UserMessageKind.Success => "TongaSuccessBrush",
            _ => "TongaAccentBrush"
        };
        await PresentAsync(title, message, 500, new[]
        {
            new ButtonSpec(LauncherLocalization.T("确定"), HudDialogChoice.Close, true, false)
        }, 0, accent, allowClose: true);
    }

    public async Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirmText,
        string cancelText,
        bool dangerous,
        bool defaultCancel = false)
    {
        var buttons = new[]
        {
            new ButtonSpec(confirmText, HudDialogChoice.Primary, !dangerous, dangerous),
            new ButtonSpec(cancelText, HudDialogChoice.Close, false, false)
        };
        var result = await PresentAsync(title, message, 500, buttons,
            defaultIndex: dangerous || defaultCancel ? 1 : 0,
            accentKey: dangerous ? "TongaWarningBrush" : "TongaAccentBrush",
            allowClose: true);
        return result == HudDialogChoice.Primary;
    }

    public async Task<int> ChooseAsync(string title, string message, IReadOnlyList<string> options)
    {
        if (options.Count == 0)
            return -1;
        var buttons = new ButtonSpec[options.Count];
        var choices = new[] { HudDialogChoice.Primary, HudDialogChoice.Secondary, HudDialogChoice.Tertiary };
        for (var i = 0; i < options.Count; i++)
            buttons[i] = new ButtonSpec(options[i], choices[i], i == 0, false);
        var defaultIndex = options.Count >= 2 ? options.Count - 1 : 0;
        var result = await PresentAsync(title, message, 500, buttons, defaultIndex,
            "TongaAccentBrush", allowClose: true);
        return result switch
        {
            HudDialogChoice.Primary => 0,
            HudDialogChoice.Secondary => 1,
            HudDialogChoice.Tertiary => 2,
            _ => -1
        };
    }

    public async Task<int> ChooseWithDetailsAsync(string title, string message,
        IReadOnlyList<UserDialogDetail> details, IReadOnlyList<string> options, UserMessageKind kind)
    {
        if (options.Count == 0)
            return -1;
        if (options.Count > 3)
            throw new ArgumentOutOfRangeException(nameof(options),
                "ChooseWithDetailsAsync supports up to three options.");

        var buttons = new ButtonSpec[options.Count];
        var choices = new[] { HudDialogChoice.Primary, HudDialogChoice.Secondary, HudDialogChoice.Tertiary };
        for (var i = 0; i < options.Count; i++)
            buttons[i] = new ButtonSpec(options[i], choices[i], i == 0, false);
        var defaultIndex = options.Count >= 2 ? options.Count - 1 : 0;
        var accentKey = kind switch
        {
            UserMessageKind.Error => "TongaErrorBrush",
            UserMessageKind.Warning => "TongaWarningBrush",
            UserMessageKind.Success => "TongaSuccessBrush",
            _ => "TongaAccentBrush"
        };
        var result = await PresentAsync(title, message, 620, buttons, defaultIndex, accentKey,
            allowClose: true, extra: BuildDetailCard(details, accentKey));
        return result switch
        {
            HudDialogChoice.Primary => 0,
            HudDialogChoice.Secondary => 1,
            HudDialogChoice.Tertiary => 2,
            _ => -1
        };
    }

    public async Task<string?> PromptAsync(string title, string message, string? placeholder,
        bool password, string initialValue)
    {
        Control input;
        if (password)
            input = new PasswordBox { Password = initialValue, PlaceholderText = placeholder ?? string.Empty };
        else
            input = new TextBox { Text = initialValue, PlaceholderText = placeholder ?? string.Empty };
        input.MinWidth = 320;
        input.HorizontalAlignment = HorizontalAlignment.Stretch;
        input.KeyDown += (_, args) =>
        {
            if (args.Key == VirtualKey.Enter && _pending is not null)
            {
                args.Handled = true;
                Complete(HudDialogChoice.Primary);
            }
        };
        var buttons = new[]
        {
            new ButtonSpec(LauncherLocalization.T("确定"), HudDialogChoice.Primary, true, false),
            new ButtonSpec(LauncherLocalization.T("取消"), HudDialogChoice.Close, false, false)
        };
        var dialogInput = input;
        var result = await PresentAsync(title, message, 440, buttons, defaultIndex: 0,
            "TongaAccentBrush", allowClose: true, extra: input, secondaryMessage: true,
            maxMessageHeight: 220, focusControl: dialogInput, selectAllInput: true);
        if (result != HudDialogChoice.Primary)
            return null;
        return input is PasswordBox passwordBox ? passwordBox.Password : ((TextBox)input).Text;
    }

    public async Task<BotActionSelection?> PromptBotActionAsync(string title, string message, string primaryText,
        IReadOnlyList<string> teamOptions, int initialCount, int initialTeam)
    {
        if (teamOptions.Count == 0)
            return null;

        var countBox = new NumberBox
        {
            Minimum = 1,
            Maximum = 32,
            SmallChange = 1,
            Value = Math.Clamp(initialCount, 1, 32),
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
            Width = 190,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        var teamBox = new HudComboBox
        {
            ItemsSource = teamOptions,
            SelectedIndex = Math.Clamp(initialTeam, 0, teamOptions.Count - 1),
            Width = 250,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        var form = new Grid { ColumnSpacing = 12, RowSpacing = 10 };
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        AddBotField(form, LauncherLocalization.T("数量"), countBox, 0);
        AddBotField(form, LauncherLocalization.T("目标队伍"), teamBox, 1);

        var buttons = new[]
        {
            new ButtonSpec(primaryText, HudDialogChoice.Primary, true, false),
            new ButtonSpec(LauncherLocalization.T("取消"), HudDialogChoice.Close, false, false)
        };
        var result = await PresentAsync(title, message, 450, buttons, defaultIndex: 0,
            "TongaAccentBrush", allowClose: true, extra: form, secondaryMessage: true,
            maxMessageHeight: 160, focusControl: countBox);
        if (result != HudDialogChoice.Primary || double.IsNaN(countBox.Value))
            return null;
        var count = (int)Math.Round(Math.Clamp(countBox.Value, 1, 32));
        var team = Math.Clamp(teamBox.SelectedIndex, 0, teamOptions.Count - 1);
        return new BotActionSelection(count, team);
    }

    public async Task<T> RunProgressAsync<T>(string title, string message, Func<Task<T>> work)
    {
        return await RunProgressAsync<T>(title, message, _ => work());
    }

    public async Task<T> RunProgressAsync<T>(
        string title,
        string message,
        Func<IProgress<OperationProgressUpdate>, Task<T>> work)
    {
        _progressMessage = null;
        _progressBar = null;
        var showTask = PresentAsync(title, message, 360, Array.Empty<ButtonSpec>(), defaultIndex: -1,
            "TongaAccentBrush", allowClose: false, centered: true, progress: true);
        var reporter = new Progress<OperationProgressUpdate>(update =>
            DispatcherQueue.TryEnqueue(() => ApplyProgressUpdate(update)));
        try
        {
            await Task.Yield();
            return await work(reporter);
        }
        finally
        {
            _progressMessage = null;
            _progressBar = null;
            if (_pending is not null)
                Complete(HudDialogChoice.Close);
            try { await showTask; } catch { }
        }
    }

    private void ApplyProgressUpdate(OperationProgressUpdate update)
    {
        if (!string.IsNullOrWhiteSpace(update.Message) && _progressMessage is not null)
            _progressMessage.Text = update.Message;
        if (_progressBar is null)
            return;
        if (update.Percent is double percent)
        {
            _progressBar.IsIndeterminate = false;
            _progressBar.Value = Math.Clamp(percent, 0, 100);
        }
        else
        {
            _progressBar.IsIndeterminate = true;
        }
    }

    private async Task<HudDialogChoice> PresentAsync(string title, string message, double width,
        IReadOnlyList<ButtonSpec> buttons, int defaultIndex, string accentKey, bool allowClose,
        bool centered = false, bool progress = false, UIElement? extra = null,
        bool secondaryMessage = false, double maxMessageHeight = 500, Control? focusControl = null,
        bool selectAllInput = false)
    {
        if (_showing)
            throw new InvalidOperationException("A HUD dialog is already open.");
        _showing = true;
        _allowClose = allowClose;
        _pending = new TaskCompletionSource<HudDialogChoice>(TaskCreationOptions.RunContinuationsAsynchronously);
        var current = _pending;
        try
        {
            _previousFocus = FocusManager.GetFocusedElement(XamlRoot) as Control;
        }
        catch
        {
            _previousFocus = null;
        }

        Children.Clear();
        var accent = Brush(accentKey);
        var frame = new HudFrame
        {
            Width = width,
            MaxHeight = 720,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Fill = new SolidColorBrush(Color.FromArgb(250, 2, 9, 16)),
            Stroke = Brush("TongaCardBorderBrush"),
            StrokeThickness = 1,
            Cut = 0,
            ShowDecorations = true,
            Accent = accent,
            Padding = new Thickness(8)
        };
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(38) });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Background = new SolidColorBrush(Colors.Transparent) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleBlock = new TextBlock
        {
            Text = title,
            FontFamily = new FontFamily("Bahnschrift"),
            FontSize = 16.6,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = Brush("TongaTextPrimaryBrush"),
            Margin = new Thickness(2, 8, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Top
        };
        header.Children.Add(titleBlock);
        if (allowClose)
        {
            var closeButton = new Button
            {
                Width = 36,
                Height = 28,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(0),
                Style = StyleOf("TongaPlainButton"),
                Content = new FontIcon { Glyph = "\uE8BB", FontSize = 11 },
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 4, 0, 0)
            };
            AutomationProperties.SetName(closeButton, LauncherLocalization.T("关闭"));
            ToolTipService.SetToolTip(closeButton, LauncherLocalization.T("关闭"));
            closeButton.Click += (_, _) => { if (_allowClose) Complete(HudDialogChoice.Close); };
            Grid.SetColumn(closeButton, 1);
            header.Children.Add(closeButton);
        }
        var headerRule = new Border
        {
            Height = 1,
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = new SolidColorBrush(Color.FromArgb(86, 0, 206, 232))
        };
        Grid.SetColumnSpan(headerRule, 2);
        header.Children.Add(headerRule);
        var headerAccent = new Border
        {
            Width = 72,
            Height = 1,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = new SolidColorBrush(Color.FromArgb(190, 0, 224, 244))
        };
        Grid.SetColumnSpan(headerAccent, 2);
        header.Children.Add(headerAccent);
        layout.Children.Add(header);

        var body = new StackPanel { Spacing = 12, Margin = new Thickness(4, 8, 4, 2) };
        Grid.SetRow(body, 1);
        layout.Children.Add(body);

        var messageBlock = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Microsoft YaHei UI"),
            FontSize = 13.3,
            Foreground = secondaryMessage ? Brush("TongaTextSecondaryBrush") : Brush("TongaTextPrimaryBrush"),
            TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left,
            HorizontalAlignment = centered ? HorizontalAlignment.Center : HorizontalAlignment.Stretch
        };
        var messageHost = new ScrollViewer
        {
            MaxHeight = maxMessageHeight,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = messageBlock,
            HorizontalAlignment = centered ? HorizontalAlignment.Center : HorizontalAlignment.Stretch
        };
        if (progress)
        {
            body.Spacing = 10;
            body.Margin = new Thickness(8, 10, 8, 10);
            var progressRow = new Grid { ColumnSpacing = 14 };
            progressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            progressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            progressRow.Children.Add(new ProgressRing
            {
                IsActive = true,
                Width = 28,
                Height = 28,
                Foreground = accent,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            messageBlock.TextAlignment = TextAlignment.Left;
            messageBlock.HorizontalAlignment = HorizontalAlignment.Stretch;
            messageHost.HorizontalAlignment = HorizontalAlignment.Stretch;
            messageHost.MaxHeight = Math.Min(maxMessageHeight, 160);
            Grid.SetColumn(messageHost, 1);
            progressRow.Children.Add(messageHost);
            body.Children.Add(progressRow);
            var barWidth = Math.Max(200, width - 80);
            var barHost = new Grid
            {
                Width = barWidth,
                Height = 4,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            barHost.Children.Add(new Border
            {
                Height = 4,
                Background = new SolidColorBrush(Color.FromArgb(96, 0, 166, 191))
            });
            var progressBar = new ProgressBar
            {
                IsIndeterminate = true,
                Height = 4,
                Width = barWidth,
                Foreground = accent,
                Background = new SolidColorBrush(Colors.Transparent),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            barHost.Children.Add(progressBar);
            _progressMessage = messageBlock;
            _progressBar = progressBar;
            body.Children.Add(barHost);
        }
        else
        {
            body.Children.Add(messageHost);
            if (extra is not null)
                body.Children.Add(extra);
        }

        Control? defaultFocus = focusControl;
        if (buttons.Count > 0)
        {
            var buttonRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 4, 0, 0)
            };
            for (var i = buttons.Count - 1; i >= 0; i--)
            {
                var spec = buttons[i];
                var button = new Button
                {
                    Content = spec.Text,
                    MinWidth = 86,
                    Height = 32,
                    Padding = new Thickness(16, 4, 16, 4),
                    Style = StyleOf(spec.Danger ? "TongaDangerButton" : spec.Accent ? "AccentButtonStyle" : "TongaButton"),
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                var choice = spec.Choice;
                button.Click += (_, _) => Complete(choice);
                buttonRow.Children.Add(button);
                if (i == defaultIndex)
                    defaultFocus = button;
            }
            body.Children.Add(buttonRow);
        }

        frame.Children.Add(layout);
        Children.Add(frame);
        Visibility = Visibility.Visible;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!ReferenceEquals(_pending, current))
                return;
            try
            {
                defaultFocus?.Focus(FocusState.Programmatic);
                if (selectAllInput)
                {
                    if (defaultFocus is TextBox textBox)
                        textBox.SelectAll();
                    else if (defaultFocus is PasswordBox passwordBox)
                        passwordBox.SelectAll();
                }
            }
            catch
            {
                // Focus is best-effort; modal input remains tabbable.
            }
        });
        return await current.Task;
    }

    private void OnHostKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && _showing && _allowClose)
        {
            e.Handled = true;
            Complete(HudDialogChoice.Close);
        }
    }

    private static UIElement BuildDetailCard(IReadOnlyList<UserDialogDetail> details, string accentKey)
    {
        var rows = new Grid { ColumnSpacing = 14, RowSpacing = 8 };
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(106) });
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < details.Count; i++)
        {
            var detail = details[i];
            rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock
            {
                Text = detail.Label,
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontSize = 12.2,
                Foreground = Brush("TongaTextMutedBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            Grid.SetRow(label, i);
            rows.Children.Add(label);

            var valueRow = new Grid { ColumnSpacing = 8, VerticalAlignment = VerticalAlignment.Center };
            valueRow.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star)
            });
            valueRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var value = new TextBlock
            {
                Text = detail.Value,
                FontFamily = new FontFamily(detail.Monospace ? "Consolas" : "Microsoft YaHei UI"),
                FontSize = detail.Monospace ? 12.4 : 13.0,
                Foreground = Brush("TongaTextPrimaryBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            valueRow.Children.Add(value);
            if (!string.IsNullOrWhiteSpace(detail.Badge))
            {
                var badge = CreateBadge(detail.Badge, detail.BadgeKind);
                Grid.SetColumn(badge, 1);
                valueRow.Children.Add(badge);
            }
            Grid.SetRow(valueRow, i);
            Grid.SetColumn(valueRow, 1);
            rows.Children.Add(valueRow);
        }

        var card = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(13, 0, 224, 244)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(82, 0, 206, 232)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(15, 12, 14, 12),
            Child = rows,
            Margin = new Thickness(0, 2, 0, 0)
        };
        var host = new Grid();
        host.Children.Add(card);
        host.Children.Add(new Border
        {
            Width = 2,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = Brush(accentKey),
            Opacity = 0.9
        });
        return host;
    }

    private static Border CreateBadge(string text, UserMessageKind kind)
    {
        var brushKey = kind switch
        {
            UserMessageKind.Success => "TongaSuccessBrush",
            UserMessageKind.Warning => "TongaWarningBrush",
            UserMessageKind.Error => "TongaErrorBrush",
            _ => "TongaTextSecondaryBrush"
        };
        var foreground = Brush(brushKey);
        var color = foreground is SolidColorBrush solid
            ? solid.Color
            : Color.FromArgb(255, 176, 220, 233);
        return new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromArgb(128, color.R, color.G, color.B)),
            Background = new SolidColorBrush(Color.FromArgb(20, color.R, color.G, color.B)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(7, 1, 7, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                Foreground = foreground,
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontSize = 11.5
            }
        };
    }

    private static void AddBotField(Grid form, string label, Control control, int row)
    {
        var labelBlock = new TextBlock
        {
            Text = label,
            FontFamily = new FontFamily("Microsoft YaHei UI"),
            FontSize = 13.3,
            Foreground = Brush("TongaTextSecondaryBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetRow(labelBlock, row);
        form.Children.Add(labelBlock);
        Grid.SetRow(control, row);
        Grid.SetColumn(control, 1);
        form.Children.Add(control);
    }

    private void Complete(HudDialogChoice choice)
    {
        var pending = _pending;
        if (pending is null)
            return;
        _pending = null;
        _showing = false;
        _allowClose = false;
        Visibility = Visibility.Collapsed;
        Children.Clear();
        pending.TrySetResult(choice);
        try { _previousFocus?.Focus(FocusState.Programmatic); } catch { }
        _previousFocus = null;
    }

    private static Brush Brush(string key) =>
        Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush
            ? brush
            : new SolidColorBrush(Color.FromArgb(255, 176, 220, 233));

    private static Style StyleOf(string key) =>
        Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(key, out var value) && value is Style style
            ? style
            : throw new InvalidOperationException("Missing HUD dialog style: " + key);
}
