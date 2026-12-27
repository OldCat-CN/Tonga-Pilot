using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongaPilot.Application.Presentation;

namespace TongaPilot.Controls;

/// <summary>Read-only two-column board shared by online and LAN room details.</summary>
public sealed partial class RoomRuleBoard : UserControl
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(string), typeof(RoomRuleBoard), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SourceTextProperty = DependencyProperty.Register(
        nameof(SourceText), typeof(string), typeof(RoomRuleBoard), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty LeftGroupsProperty = DependencyProperty.Register(
        nameof(LeftGroups), typeof(IReadOnlyList<RoomRuleGroup>), typeof(RoomRuleBoard),
        new PropertyMetadata(Array.Empty<RoomRuleGroup>()));

    public static readonly DependencyProperty RightGroupsProperty = DependencyProperty.Register(
        nameof(RightGroups), typeof(IReadOnlyList<RoomRuleGroup>), typeof(RoomRuleBoard),
        new PropertyMetadata(Array.Empty<RoomRuleGroup>()));

    public RoomRuleBoard()
    {
        InitializeComponent();
    }

    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public string SourceText
    {
        get => (string)GetValue(SourceTextProperty);
        set => SetValue(SourceTextProperty, value);
    }

    public IReadOnlyList<RoomRuleGroup> LeftGroups
    {
        get => (IReadOnlyList<RoomRuleGroup>)GetValue(LeftGroupsProperty);
        set => SetValue(LeftGroupsProperty, value);
    }

    public IReadOnlyList<RoomRuleGroup> RightGroups
    {
        get => (IReadOnlyList<RoomRuleGroup>)GetValue(RightGroupsProperty);
        set => SetValue(RightGroupsProperty, value);
    }
}
