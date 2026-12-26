using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Controls;

public sealed partial class ServerRulesPanel : UserControl
{
    public ServerRulesPanel(ServerRulesViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public ServerRulesViewModel ViewModel { get; }

    private void OnCategoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ServerCategoryChoice choice })
            return;
        for (var index = 0; index < ViewModel.Categories.Count; index++)
        {
            if (!ReferenceEquals(ViewModel.Categories[index], choice))
                continue;
            ViewModel.SelectedCategoryIndex = index;
            break;
        }
    }
}
