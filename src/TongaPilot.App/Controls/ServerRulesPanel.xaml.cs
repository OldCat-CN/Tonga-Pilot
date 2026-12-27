using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongaPilot.Core;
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
            ScrollToSection(choice.Group);
            break;
        }
    }

    internal void ScrollToSection(ServerSettingGroup group, bool animate = true)
    {
        var section = ViewModel.Sections.FirstOrDefault(item => item.Group == group);
        if (section is null)
            return;
        SectionItems.UpdateLayout();
        if (SectionItems.ContainerFromItem(section) is not FrameworkElement container)
            return;
        var offset = container.TransformToVisual(SectionItems).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
        RulesScroller.ChangeView(null, Math.Max(0, offset), null, disableAnimation: !animate);
    }
}
