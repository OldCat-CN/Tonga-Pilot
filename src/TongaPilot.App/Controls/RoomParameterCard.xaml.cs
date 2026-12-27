using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Controls;

public sealed partial class RoomParameterCard : UserControl
{
    public RoomParameterCard(RoomControlParameterViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public RoomControlParameterViewModel ViewModel { get; }
    public UIElement? Footer => FooterHost.Content as UIElement;

    public void SetFooter(UIElement? footer)
    {
        FooterHost.Content = footer;
        FooterHost.Visibility = footer is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
