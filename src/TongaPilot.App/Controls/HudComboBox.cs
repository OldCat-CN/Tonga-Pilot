using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace TongaPilot.Controls;

/// <summary>
/// HUD ComboBox that keeps the stock WinUI interaction/editing behavior but
/// places its popup below the closed field instead of overlaying the selected
/// value like the default Fluent overlay-style dropdown.
/// </summary>
public sealed class HudComboBox : ComboBox
{
    private const double DropDownGap = 2;

    public HudComboBox()
    {
        DropDownOpened += (_, _) => SchedulePlacement();
        SizeChanged += (_, _) =>
        {
            if (IsDropDownOpen)
                SchedulePlacement();
        };
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("LayoutRoot") is not FrameworkElement root)
            return;
        foreach (var group in VisualStateManager.GetVisualStateGroups(root))
        {
            if (group.Name != "DropDownStates")
                continue;
            foreach (var state in group.States)
            {
                if (state.Name is "Opened" or "Closed")
                    state.Storyboard = null;
            }
        }
    }

    private void SchedulePlacement()
    {
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, PlaceBelow);
    }

    private void PlaceBelow()
    {
        if (!IsDropDownOpen || GetTemplateChild("Popup") is not Popup popup)
            return;
        var desired = Math.Max(0, ActualHeight) + DropDownGap;
        if (Math.Abs(popup.VerticalOffset - desired) > 0.01)
            popup.VerticalOffset = desired;
        // The stock overlay dropdown hides the closed selection while the
        // popup is open. Keep it visible now that the popup sits below it.
        if (GetTemplateChild("ContentPresenter") is UIElement selectedContent)
        {
            selectedContent.Opacity = 1;
            selectedContent.Visibility = Visibility.Visible;
        }

        // ComboBox performs one more placement pass when the popup finishes
        // measuring; apply our offset once more on the next dispatcher turn.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (IsDropDownOpen && GetTemplateChild("Popup") is Popup latest)
                latest.VerticalOffset = Math.Max(0, ActualHeight) + DropDownGap;
        });
    }
}
