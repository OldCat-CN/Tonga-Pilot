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

    private void CatalogListScroll_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (sender is ScrollViewer scroll &&
            scroll.ScrollableHeight > 0 &&
            scroll.ScrollableHeight - scroll.VerticalOffset <= 80 &&
            ViewModel.HasMoreItems &&
            !ViewModel.IsLoadingMore)
        {
            ViewModel.LoadMoreCommand.Execute(null);
        }
    }

    private async void OpenSource_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.OpenSourceAsync();

    private async void OpenLicense_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.OpenLicenseAsync();

    private void CloseQueuePopup_Click(object sender, RoutedEventArgs e) =>
        ViewModel.CloseQueuePopup();

    private void CatalogWorkspace_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 1050;
        CategoryRailColumn.Width = new GridLength(compact ? 0 : 184);
        CategoryRailCard.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
    }
}
