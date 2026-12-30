using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace TongaPilot.Controls;

/// <summary>
/// Top-rail navigation button with a fixed HUD icon and localizable label.
/// The visual content is rebuilt when either dependency property changes so
/// language switches never recreate the button or its focus state.
/// </summary>
public sealed class TopBarNavButton : Button
{
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(TopBarNavButton),
        new PropertyMetadata(string.Empty, OnPresentationChanged));

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(TopBarNavButton),
        new PropertyMetadata(string.Empty, OnPresentationChanged));

    public TopBarNavButton()
    {
        RefreshPresentation();
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    private static void OnPresentationChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((TopBarNavButton)sender).RefreshPresentation();

    private void RefreshPresentation()
    {
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (!string.IsNullOrWhiteSpace(Glyph))
        {
            content.Children.Add(new FontIcon
            {
                Glyph = Glyph,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 104, 242, 255))
            });
        }
        content.Children.Add(new TextBlock
        {
            Text = Label ?? string.Empty,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        Content = content;
        AutomationProperties.SetName(this, Label ?? string.Empty);
    }
}
