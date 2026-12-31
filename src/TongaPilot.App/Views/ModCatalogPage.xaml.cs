using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class ModCatalogPage : UserControl
{
    public ModCatalogPage(ModCatalogViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ViewModel.PageChanged += OnCatalogPageChanged;
    }

    public ModCatalogViewModel ViewModel { get; }

    private void CategoryButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
            ViewModel.SelectCategory(key);
    }

    private void SelectAllVisible_Click(object sender, RoutedEventArgs e) =>
        ViewModel.ToggleSelectAllVisible();

    private void CatalogSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox box)
            ViewModel.Query = box.Text;
    }

    private void CatalogCard_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ModCatalogItemViewModel item })
            ViewModel.SelectItem(item);
    }

    private void OnCatalogPageChanged(object? sender, EventArgs e)
    {
        if (CatalogListScroll is not null)
            CatalogListScroll.ChangeView(null, 0, null, true);
    }

    private async void OpenSource_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.OpenSourceAsync();

    private void CloseQueuePopup_Click(object sender, RoutedEventArgs e) =>
        ViewModel.CloseQueuePopup();

    private void CatalogWorkspace_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 1050;
        CategoryRailColumn.Width = new GridLength(compact ? 0 : 184);
        CategoryRailCard.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
    }
}
