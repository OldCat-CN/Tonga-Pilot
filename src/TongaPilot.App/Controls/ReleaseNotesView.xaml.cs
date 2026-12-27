using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using TongaPilot.Core;
using Windows.Foundation;

namespace TongaPilot.Controls;

public sealed class ReleaseNotesLinkRequestedEventArgs : EventArgs
{
    public ReleaseNotesLinkRequestedEventArgs(Uri uri)
    {
        Uri = uri;
    }

    public Uri Uri { get; }
}

/// <summary>
/// Renders the restricted Markdown release-notes model with native WinUI
/// controls. The fixed right-hand feed column, selection and scrolling stay in
/// the existing StartPage shell; this control only owns the log viewport content.
/// </summary>
public sealed partial class ReleaseNotesView : UserControl
{
    private const int MaximumInlineCodeChipCharacters = 44;
    // InlineUIContainer places the host Border on the text baseline; the visual
    // offset matches the chip centre to the surrounding CJK line box.
    private const double InlineCodeVisualOffset = 4;
    private readonly Brush _accentBrush;
    private readonly Brush _bodyBrush;
    private readonly Brush _bulletBrush;
    private readonly Brush _bulletFillBrush;
    private readonly Brush _codeBackgroundBrush;
    private readonly Brush _codeBorderBrush;
    private readonly Brush _codeForegroundBrush;
    private readonly Brush _ruleBrush;
    private readonly Brush _textPrimaryBrush;
    private readonly FontFamily _bodyFont;
    private readonly FontFamily _displayFont;
    private readonly FontFamily _monoFont;
    private bool _resetScrollPending;

    public ReleaseNotesView()
    {
        _accentBrush = Resource<Brush>("TongaAccentBrush");
        _bodyBrush = Resource<Brush>("TongaReleaseNotesTextBrush");
        _bulletBrush = Resource<Brush>("TongaReleaseNotesBulletBrush");
        _bulletFillBrush = Resource<Brush>("TongaReleaseNotesBulletFillBrush");
        _codeBackgroundBrush = Resource<Brush>("TongaReleaseNotesCodeBackgroundBrush");
        _codeBorderBrush = Resource<Brush>("TongaReleaseNotesCodeBorderBrush");
        _codeForegroundBrush = Resource<Brush>("TongaReleaseNotesCodeForegroundBrush");
        _ruleBrush = Resource<Brush>("TongaReleaseNotesRuleBrush");
        _textPrimaryBrush = Resource<Brush>("TongaTextPrimaryBrush");
        _bodyFont = Resource<FontFamily>("TongaBodyFontFamily");
        _displayFont = Resource<FontFamily>("TongaDisplayFontFamily");
        _monoFont = Resource<FontFamily>("TongaMonoFontFamily");

        InitializeComponent();
        Scroller.ViewChanged += (_, _) => UpdateOverflowHint();
        Scroller.SizeChanged += (_, _) => UpdateOverflowHint();
        Loaded += OnLoaded;
        ApplyDocument(Document ?? ReleaseNotesDocument.Empty);
    }

    public static readonly DependencyProperty DocumentProperty = DependencyProperty.Register(
        nameof(Document),
        typeof(ReleaseNotesDocument),
        typeof(ReleaseNotesView),
        new PropertyMetadata(null, OnDocumentChanged));

    public static readonly DependencyProperty PlaceholderTextProperty = DependencyProperty.Register(
        nameof(PlaceholderText),
        typeof(string),
        typeof(ReleaseNotesView),
        new PropertyMetadata(string.Empty, OnPlaceholderTextChanged));

    public ReleaseNotesDocument? Document
    {
        get => (ReleaseNotesDocument?)GetValue(DocumentProperty);
        set => SetValue(DocumentProperty, value);
    }

    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public event EventHandler<ReleaseNotesLinkRequestedEventArgs>? LinkRequested;

    public int RenderedBlockCount { get; private set; }
    public int RenderedSectionCount { get; private set; }
    public int RenderedCodeSpanCount { get; private set; }

    private static T Resource<T>(string key) where T : class =>
        Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(key, out var value) && value is T typed
            ? typed
            : throw new InvalidOperationException("Missing release-notes resource: " + key);

    private static void OnDocumentChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e) =>
        ((ReleaseNotesView)sender).ApplyDocument(e.NewValue as ReleaseNotesDocument ?? ReleaseNotesDocument.Empty);

    private static void OnPlaceholderTextChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e) =>
        ((ReleaseNotesView)sender).UpdateEmptyState();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_resetScrollPending)
            ResetScrollPosition();
        UpdateOverflowHint();
    }

    private void ApplyDocument(ReleaseNotesDocument document)
    {
        Rebuild(document);
        _resetScrollPending = true;
        if (IsLoaded)
            ResetScrollPosition();
        UpdateEmptyState();
        DispatcherQueue.TryEnqueue(UpdateOverflowHint);
    }

    private void Rebuild(ReleaseNotesDocument document)
    {
        Blocks.Children.Clear();
        RenderedBlockCount = document.Blocks.Count;
        RenderedSectionCount = document.Blocks.Count(block =>
            block.Kind == ReleaseNotesBlockKind.Heading && block.Level == 2);
        RenderedCodeSpanCount = document.Blocks
            .SelectMany(block => block.Inlines)
            .Count(inline => inline.Style.HasFlag(ReleaseNotesInlineStyle.Code));

        ReleaseNotesBlock? previous = null;
        foreach (var block in document.Blocks)
        {
            var top = TopMarginFor(block.Kind, previous);
            FrameworkElement element;
            switch (block.Kind)
            {
                case ReleaseNotesBlockKind.Heading:
                    element = BuildHeading(block, top);
                    break;
                case ReleaseNotesBlockKind.BulletListItem:
                case ReleaseNotesBlockKind.OrderedListItem:
                    element = BuildListItem(block, top);
                    break;
                case ReleaseNotesBlockKind.Quote:
                    element = BuildQuote(block, top);
                    break;
                case ReleaseNotesBlockKind.CodeBlock:
                    element = BuildCodeBlock(block, top);
                    break;
                case ReleaseNotesBlockKind.ThematicBreak:
                    element = BuildThematicBreak(top);
                    break;
                default:
                    element = BuildParagraph(block, top);
                    break;
            }
            Blocks.Children.Add(element);
            previous = block;
        }
    }

    private void UpdateEmptyState()
    {
        var empty = Document is null || Document.IsEmpty;
        Placeholder.Text = PlaceholderText;
        Placeholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        Scroller.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        if (empty)
            BottomFade.Visibility = Visibility.Collapsed;
    }

    private void ResetScrollPosition()
    {
        _resetScrollPending = false;
        Scroller.ChangeView(null, 0, null, disableAnimation: true);
        UpdateOverflowHint();
    }

    private void UpdateOverflowHint()
    {
        if (Document is null || Document.IsEmpty)
        {
            BottomFade.Visibility = Visibility.Collapsed;
            return;
        }
        var hasMore = Scroller.ScrollableHeight > 1 &&
                      Scroller.ScrollableHeight - Scroller.VerticalOffset > 1;
        BottomFade.Visibility = hasMore ? Visibility.Visible : Visibility.Collapsed;
    }

    private static double TopMarginFor(ReleaseNotesBlockKind kind, ReleaseNotesBlock? previous)
    {
        if (previous is null)
            return 0;
        if (kind == ReleaseNotesBlockKind.Heading)
            return 10;
        if (kind is ReleaseNotesBlockKind.BulletListItem or ReleaseNotesBlockKind.OrderedListItem)
        {
            if (previous.Kind == ReleaseNotesBlockKind.Heading)
                return 4;
            return previous.Kind is ReleaseNotesBlockKind.BulletListItem or ReleaseNotesBlockKind.OrderedListItem
                ? 3
                : 7;
        }
        if (kind == ReleaseNotesBlockKind.Paragraph)
        {
            if (previous.Kind == ReleaseNotesBlockKind.Heading)
                return 4;
            return previous.Kind is ReleaseNotesBlockKind.BulletListItem or ReleaseNotesBlockKind.OrderedListItem
                ? 6
                : 8;
        }
        return 8;
    }

    private FrameworkElement BuildHeading(ReleaseNotesBlock block, double top)
    {
        if (block.Level == 2)
        {
            var headingRow = new Grid
            {
                ColumnSpacing = 7,
                Margin = new Thickness(0, top, 0, 0)
            };
            headingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2) });
            headingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headingRow.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star)
            });

            var accent = new Border
            {
                Width = 2,
                Height = 12,
                Background = _accentBrush,
                VerticalAlignment = VerticalAlignment.Center
            };
            headingRow.Children.Add(accent);

            var title = CreateInlineTextBlock(
                block.Inlines,
                fontSize: 15,
                lineHeight: 20,
                fontFamily: _displayFont,
                foreground: _textPrimaryBrush,
                isSelectable: true);
            title.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            Grid.SetColumn(title, 1);
            headingRow.Children.Add(title);
            AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);

            var rule = new Border
            {
                Height = 1,
                Margin = new Thickness(2, 0, 0, 0),
                Background = _ruleBrush,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(rule, 2);
            headingRow.Children.Add(rule);
            return headingRow;
        }

        var heading = CreateInlineTextBlock(
            block.Inlines,
            fontSize: block.Level == 1 ? 16 : 14.5,
            lineHeight: 22,
            fontFamily: _displayFont,
            foreground: _textPrimaryBrush,
            isSelectable: true);
        heading.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        heading.Margin = new Thickness(0, top, 0, 0);
        AutomationProperties.SetHeadingLevel(heading, HeadingLevelFor(block.Level));
        return heading;
    }

    private FrameworkElement BuildListItem(ReleaseNotesBlock block, double top)
    {
        var ordered = block.Kind == ReleaseNotesBlockKind.OrderedListItem;
        var markerWidth = ordered ? 24.0 : 16.0;
        var row = new Grid
        {
            Margin = new Thickness(block.IndentLevel * 12, top, 0, 0)
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(markerWidth) });
        row.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(1, GridUnitType.Star)
        });

        if (ordered)
        {
            var marker = new TextBlock
            {
                Text = block.Marker ?? "1.",
                FontFamily = _monoFont,
                FontSize = 11.5,
                LineHeight = 20,
                Foreground = _accentBrush,
                TextAlignment = TextAlignment.Right,
                Margin = new Thickness(0, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Top,
                IsTextSelectionEnabled = false
            };
            row.Children.Add(marker);
        }
        else
        {
            var bullet = new Border
            {
                Width = 4,
                Height = 4,
                BorderThickness = new Thickness(1),
                BorderBrush = _bulletBrush,
                Background = _bulletFillBrush,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(4, 8, 0, 0),
                RenderTransform = new RotateTransform { Angle = 45 },
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            row.Children.Add(bullet);
        }

        var body = CreateInlineTextBlock(
            block.Inlines,
            fontSize: 14,
            lineHeight: 22,
            fontFamily: _bodyFont,
            foreground: _bodyBrush,
            isSelectable: true);
        Grid.SetColumn(body, 1);
        row.Children.Add(body);
        return row;
    }

    private FrameworkElement BuildParagraph(ReleaseNotesBlock block, double top)
    {
        var paragraph = CreateInlineTextBlock(
            block.Inlines,
            fontSize: 14,
            lineHeight: 22,
            fontFamily: _bodyFont,
            foreground: _bodyBrush,
            isSelectable: true);
        paragraph.Margin = new Thickness(0, top, 0, 0);
        return paragraph;
    }

    private FrameworkElement BuildQuote(ReleaseNotesBlock block, double top)
    {
        var quote = new Grid
        {
            Margin = new Thickness(0, top, 0, 0)
        };
        quote.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2) });
        quote.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(1, GridUnitType.Star)
        });
        quote.Children.Add(new Border
        {
            Width = 2,
            Background = _accentBrush,
            Opacity = 0.55,
            HorizontalAlignment = HorizontalAlignment.Left
        });

        var body = CreateInlineTextBlock(
            block.Inlines,
            fontSize: 13.5,
            lineHeight: 21,
            fontFamily: _bodyFont,
            foreground: _bodyBrush,
            isSelectable: true);
        body.Margin = new Thickness(10, 0, 0, 0);
        Grid.SetColumn(body, 1);
        quote.Children.Add(body);
        return quote;
    }

    private FrameworkElement BuildCodeBlock(ReleaseNotesBlock block, double top)
    {
        var code = new TextBlock
        {
            Text = block.PlainText,
            FontFamily = _monoFont,
            FontSize = 12.5,
            LineHeight = 18,
            Foreground = _codeForegroundBrush,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        };
        return new Border
        {
            Margin = new Thickness(0, top, 0, 0),
            Padding = new Thickness(10, 8, 10, 8),
            BorderThickness = new Thickness(1),
            BorderBrush = _codeBorderBrush,
            Background = _codeBackgroundBrush,
            Child = code
        };
    }

    private FrameworkElement BuildThematicBreak(double top)
    {
        return new Border
        {
            Height = 1,
            Margin = new Thickness(0, top, 0, 0),
            Background = _ruleBrush
        };
    }

    private RichTextBlock CreateInlineTextBlock(
        IReadOnlyList<ReleaseNotesInline> inlines,
        double fontSize,
        double lineHeight,
        FontFamily fontFamily,
        Brush foreground,
        bool isSelectable)
    {
        var textBlock = new RichTextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontFamily = fontFamily,
            FontSize = fontSize,
            LineHeight = lineHeight,
            Foreground = foreground,
            IsTextSelectionEnabled = isSelectable
        };
        var paragraph = new Paragraph();
        textBlock.Blocks.Add(paragraph);

        foreach (var inline in inlines)
        {
            if (inline.Style.HasFlag(ReleaseNotesInlineStyle.Link) &&
                Uri.TryCreate(inline.LinkUrl, UriKind.Absolute, out var linkUri) &&
                (linkUri.Scheme == Uri.UriSchemeHttp || linkUri.Scheme == Uri.UriSchemeHttps))
            {
                var hyperlink = new Hyperlink
                {
                    Foreground = _accentBrush
                };
                hyperlink.Click += (_, _) =>
                    LinkRequested?.Invoke(this, new ReleaseNotesLinkRequestedEventArgs(linkUri));
                hyperlink.Inlines.Add(CreateRun(inline, fontSize, inHyperlink: true));
                paragraph.Inlines.Add(hyperlink);
                continue;
            }

            if (inline.Style.HasFlag(ReleaseNotesInlineStyle.Code) &&
                inline.Text.Length <= MaximumInlineCodeChipCharacters)
            {
                paragraph.Inlines.Add(new InlineUIContainer
                {
                    Child = BuildInlineCodeChip(inline.Text)
                });
                continue;
            }

            paragraph.Inlines.Add(CreateRun(inline, fontSize, inHyperlink: false));
        }
        return textBlock;
    }

    private Run CreateRun(
        ReleaseNotesInline inline,
        double baseFontSize,
        bool inHyperlink)
    {
        var run = new Run
        {
            Text = inline.Text
        };
        if (inline.Style.HasFlag(ReleaseNotesInlineStyle.Bold))
            run.FontWeight = Microsoft.UI.Text.FontWeights.Bold;
        if (inline.Style.HasFlag(ReleaseNotesInlineStyle.Italic))
            run.FontStyle = Windows.UI.Text.FontStyle.Italic;
        if (inline.Style.HasFlag(ReleaseNotesInlineStyle.Code))
        {
            run.FontFamily = _monoFont;
            run.FontSize = Math.Max(11, baseFontSize - 1.5);
            if (!inHyperlink)
                run.Foreground = _codeForegroundBrush;
        }
        return run;
    }

    private FrameworkElement BuildInlineCodeChip(string text)
    {
        var code = new TextBlock
        {
            Text = text,
            FontFamily = _monoFont,
            FontSize = 12.5,
            Foreground = _codeForegroundBrush,
            VerticalAlignment = VerticalAlignment.Center,
            IsTextSelectionEnabled = false
        };
        return new Border
        {
            Margin = new Thickness(1, 0, 1, 0),
            Padding = new Thickness(5, 0, 5, 0),
            BorderThickness = new Thickness(1),
            BorderBrush = _codeBorderBrush,
            Background = _codeBackgroundBrush,
            Child = code,
            RenderTransform = new TranslateTransform { Y = InlineCodeVisualOffset },
            IsHitTestVisible = false
        };
    }

    private static AutomationHeadingLevel HeadingLevelFor(int level) => level switch
    {
        1 => AutomationHeadingLevel.Level1,
        3 => AutomationHeadingLevel.Level3,
        4 => AutomationHeadingLevel.Level4,
        5 => AutomationHeadingLevel.Level5,
        6 => AutomationHeadingLevel.Level6,
        _ => AutomationHeadingLevel.Level2
    };
}
