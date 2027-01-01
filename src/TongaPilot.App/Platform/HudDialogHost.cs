using Microsoft.UI;
using Microsoft.UI.Dispatching;
using System.Globalization;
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

    public async Task ShowPluginDetailsAsync(
        PluginDetailsPresentation details,
        ImageSource? icon,
        Action<string> openUrl)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(openUrl);
        var card = new PluginDetailsCard();
        card.Show(details, icon, openUrl);
        await PresentAsync(
            LauncherLocalization.T("插件详情"),
            string.Empty,
            1000,
            new[]
            {
                new ButtonSpec(
                    LauncherLocalization.T("关闭"),
                    HudDialogChoice.Close,
                    Accent: true,
                    Danger: false)
            },
            defaultIndex: 0,
            accentKey: "TongaAccentBrush",
            allowClose: true,
            contentOverride: card,
            maxMessageHeight: 600);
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

    public async Task<T> RunStepProgressAsync<T>(
        string title,
        string message,
        IReadOnlyList<OperationStepDefinition> steps,
        Func<IProgress<OperationProgressUpdate>, CancellationToken, Task<T>> work)
    {
        _progressMessage = null;
        _progressBar = null;
        using var cancellation = new CancellationTokenSource();
        var content = new StepProgressUi(steps, message, cancellation);
        var showTask = PresentAsync(title, message, 620, Array.Empty<ButtonSpec>(), defaultIndex: -1,
            "TongaAccentBrush", allowClose: false, centered: false, progress: false,
            contentOverride: content.Root);
        var reporter = new Progress<OperationProgressUpdate>(update =>
            DispatcherQueue.TryEnqueue(() => content.Apply(update)));
        try
        {
            await Task.Yield();
            return await work(reporter, cancellation.Token);
        }
        finally
        {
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
        bool selectAllInput = false, UIElement? contentOverride = null)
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
        var hostWidth = ActualWidth > 0 ? ActualWidth - Padding.Left - Padding.Right : width;
        var hostHeight = ActualHeight > 0 ? ActualHeight - Padding.Top - Padding.Bottom : 720;
        var frame = new HudFrame
        {
            Width = Math.Min(width, Math.Max(320, hostWidth)),
            MaxHeight = Math.Min(720, Math.Max(360, hostHeight)),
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
        if (contentOverride is not null)
        {
            body.Spacing = 0;
            body.Margin = new Thickness(4, 8, 4, 4);
            body.Children.Add(contentOverride);
        }
        else if (progress)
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

    private sealed class StepProgressUi
    {
        private const double RowHeight = 42;
        private enum StepState
        {
            Pending,
            Current,
            Done,
            Skipped
        }

        private readonly IReadOnlyList<OperationStepDefinition> _steps;
        private readonly StepState[] _states;
        private readonly Border[] _rows;
        private readonly TextBlock[] _markers;
        private readonly TextBlock[] _numbers;
        private readonly TextBlock[] _labels;
        private readonly TextBlock[] _sideLabels;
        private readonly TextBlock _counter;
        private readonly TextBlock _title;
        private readonly TextBlock _percent;
        private readonly TextBlock _detail;
        private readonly ProgressBar _bar;
        private readonly ScrollViewer _scroll;
        private readonly Button _cancel;
        private readonly CancellationTokenSource _cancellation;
        private readonly Brush _transparent;
        private readonly Brush _currentBackground;
        private bool _cancelRequested;
        private int _currentIndex = -1;

        public StepProgressUi(
            IReadOnlyList<OperationStepDefinition> steps,
            string message,
            CancellationTokenSource cancellation)
        {
            _steps = steps;
            _cancellation = cancellation;
            _states = new StepState[steps.Count];
            _rows = new Border[steps.Count];
            _markers = new TextBlock[steps.Count];
            _numbers = new TextBlock[steps.Count];
            _labels = new TextBlock[steps.Count];
            _sideLabels = new TextBlock[steps.Count];
            _transparent = new SolidColorBrush(Colors.Transparent);
            _currentBackground = new SolidColorBrush(Color.FromArgb(42, 0, 166, 191));
            var accent = Brush("TongaAccentBrush");
            var muted = Brush("TongaTextMutedBrush");
            var secondary = Brush("TongaTextSecondaryBrush");
            var success = Brush("TongaSuccessBrush");

            var root = new StackPanel { Spacing = 10, Margin = new Thickness(8, 10, 8, 10) };
            var summary = new Grid { ColumnSpacing = 14 };
            summary.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            summary.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var heading = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            _counter = new TextBlock
            {
                FontFamily = new FontFamily("Bahnschrift"),
                FontSize = 12.5,
                Foreground = accent,
                Text = LauncherLocalization.F("步骤 {0} / {1}", 0, steps.Count)
            };
            _title = new TextBlock
            {
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontSize = 19,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = Brush("TongaTextPrimaryBrush"),
                TextWrapping = TextWrapping.Wrap,
                Text = steps.Count > 0 ? LauncherLocalization.T(steps[0].Label) : message
            };
            heading.Children.Add(_counter);
            heading.Children.Add(_title);
            summary.Children.Add(heading);

            var percentBlock = new StackPanel
            {
                Spacing = 0,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            _percent = new TextBlock
            {
                Text = "—",
                FontFamily = new FontFamily("Bahnschrift"),
                FontSize = 38,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = accent,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            percentBlock.Children.Add(_percent);
            percentBlock.Children.Add(new TextBlock
            {
                Text = LauncherLocalization.T("当前步骤百分比"),
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontSize = 11,
                Foreground = muted,
                HorizontalAlignment = HorizontalAlignment.Right
            });
            Grid.SetColumn(percentBlock, 1);
            summary.Children.Add(percentBlock);
            root.Children.Add(summary);

            _bar = new ProgressBar
            {
                IsIndeterminate = true,
                Height = 5,
                Foreground = accent,
                Background = new SolidColorBrush(Colors.Transparent),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            root.Children.Add(_bar);

            _detail = new TextBlock
            {
                Text = message,
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontSize = 12.3,
                Foreground = secondary,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 18
            };
            root.Children.Add(_detail);

            var rows = new StackPanel();
            for (var index = 0; index < steps.Count; index++)
            {
                var row = new Border
                {
                    Height = RowHeight,
                    Padding = new Thickness(8, 0, 8, 0),
                    Background = _transparent,
                    BorderThickness = new Thickness(0)
                };
                AutomationProperties.SetName(row, LauncherLocalization.T(steps[index].Label));
                var rowGrid = new Grid { ColumnSpacing = 8 };
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var marker = new TextBlock
                {
                    FontFamily = new FontFamily("Segoe UI Symbol"),
                    FontSize = 14,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                var number = new TextBlock
                {
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var label = new TextBlock
                {
                    FontFamily = new FontFamily("Microsoft YaHei UI"),
                    FontSize = 13.2,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Text = LauncherLocalization.T(steps[index].Label)
                };
                var side = new TextBlock
                {
                    FontFamily = new FontFamily("Microsoft YaHei UI"),
                    FontSize = 11.2,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(marker, 0);
                Grid.SetColumn(number, 1);
                Grid.SetColumn(label, 2);
                Grid.SetColumn(side, 3);
                rowGrid.Children.Add(marker);
                rowGrid.Children.Add(number);
                rowGrid.Children.Add(label);
                rowGrid.Children.Add(side);
                row.Child = rowGrid;
                rows.Children.Add(row);
                _rows[index] = row;
                _markers[index] = marker;
                _numbers[index] = number;
                _labels[index] = label;
                _sideLabels[index] = side;
                UpdateRow(index, accent, muted, secondary, success);
            }
            _scroll = new ScrollViewer
            {
                Height = RowHeight * 5,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollMode = ScrollMode.Enabled,
                Content = rows
            };
            root.Children.Add(_scroll);

            var footer = new Grid { ColumnSpacing = 12 };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _cancel = new Button
            {
                Content = LauncherLocalization.T("取消安装"),
                MinWidth = 112,
                Height = 32,
                Padding = new Thickness(16, 4, 16, 4),
                Style = StyleOf("TongaDangerButton")
            };
            _cancel.Click += (_, _) => RequestCancel();
            Grid.SetColumn(_cancel, 1);
            footer.Children.Add(_cancel);
            var note = new TextBlock
            {
                Text = LauncherLocalization.T("取消会清理本次未完成的安装数据，保留已有安装结果。"),
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontSize = 12,
                Foreground = muted,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            footer.Children.Add(note);
            root.Children.Add(footer);
            Root = root;
        }

        public UIElement Root { get; }
        public Button CancelButton => _cancel;

        public void Apply(OperationProgressUpdate update)
        {
            if (_cancelRequested)
                return;

            var stepIndex = ModBuildSteps.IndexOf(update.StepId);
            if (stepIndex >= 0)
                SetStep(stepIndex);
            if (!string.IsNullOrWhiteSpace(update.Message))
                _detail.Text = update.Message;
            if (update.AllowCancel is bool allowCancel)
                _cancel.IsEnabled = allowCancel;
            if (update.Percent is double percent)
            {
                _bar.IsIndeterminate = false;
                _bar.Value = Math.Clamp(percent, 0, 100);
                _percent.Text = Math.Round(Math.Clamp(percent, 0, 100), MidpointRounding.AwayFromZero)
                    .ToString("0", CultureInfo.InvariantCulture) + "%";
            }
            else
            {
                _bar.IsIndeterminate = true;
                _percent.Text = "—";
            }
        }

        private void SetStep(int index)
        {
            if (index == _currentIndex)
                return;
            if (index > _currentIndex)
            {
                if (_currentIndex >= 0 && _states[_currentIndex] == StepState.Current)
                    _states[_currentIndex] = StepState.Done;
                for (var skipped = _currentIndex + 1; skipped < index; skipped++)
                    _states[skipped] = StepState.Skipped;
            }
            else
            {
                for (var reset = index + 1; reset < _states.Length; reset++)
                    _states[reset] = StepState.Pending;
            }
            _states[index] = StepState.Current;
            _currentIndex = index;
            var accent = Brush("TongaAccentBrush");
            var muted = Brush("TongaTextMutedBrush");
            var secondary = Brush("TongaTextSecondaryBrush");
            var success = Brush("TongaSuccessBrush");
            for (var row = 0; row < _rows.Length; row++)
                UpdateRow(row, accent, muted, secondary, success);
            _counter.Text = LauncherLocalization.F("步骤 {0} / {1}", index + 1, _steps.Count);
            _title.Text = LauncherLocalization.T(_steps[index].Label);
            var offset = Math.Max(0, index * RowHeight - (RowHeight * 5 - RowHeight) / 2);
            _scroll.DispatcherQueue.TryEnqueue(() =>
                _scroll.ChangeView(null, offset, null, disableAnimation: false));
        }

        private void UpdateRow(int index, Brush accent, Brush muted, Brush secondary, Brush success)
        {
            var state = _states[index];
            var current = state == StepState.Current;
            _rows[index].Background = current ? _currentBackground : _transparent;
            _rows[index].BorderThickness = current ? new Thickness(2, 0, 0, 0) : new Thickness(0);
            _rows[index].BorderBrush = accent;
            _markers[index].Text = state switch
            {
                StepState.Done => "✓",
                StepState.Current => "●",
                StepState.Skipped => "–",
                _ => "○"
            };
            _markers[index].Foreground = state switch
            {
                StepState.Done => success,
                StepState.Current => accent,
                _ => muted
            };
            _numbers[index].Foreground = current ? accent : muted;
            _labels[index].Foreground = state switch
            {
                StepState.Current => accent,
                StepState.Done => secondary,
                StepState.Skipped => muted,
                _ => muted
            };
            _labels[index].FontWeight = current
                ? Microsoft.UI.Text.FontWeights.SemiBold
                : Microsoft.UI.Text.FontWeights.Normal;
            _sideLabels[index].Text = state switch
            {
                StepState.Current => LauncherLocalization.T("进行中"),
                StepState.Skipped => LauncherLocalization.T("已跳过"),
                _ => string.Empty
            };
            _sideLabels[index].Foreground = current ? accent : muted;
        }

        private void RequestCancel()
        {
            if (_cancelRequested)
                return;
            _cancelRequested = true;
            _cancel.IsEnabled = false;
            _cancel.Content = LauncherLocalization.T("正在取消…");
            _detail.Text = LauncherLocalization.T("正在取消安装并清理未完成的数据…");
            try
            {
                _cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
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
