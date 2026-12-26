using System.Reflection;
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
        LayoutUpdated += (_, _) => EnsurePopupBelow();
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
                // Keep the Closed storyboard: ComboBox waits for its Completed
                // callback before it actually closes the popup and restores the
                // selected value. Only the split-open animation is unwanted.
                if (state.Name == "Opened")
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
        if (!IsDropDownOpen || GetTemplateChild("Popup") is not Popup)
            return;
        EnsurePopupBelow();
        ShowSelectedValue();

        // ComboBox performs one more placement pass when the popup finishes
        // measuring; apply our offset once more on the next dispatcher turn.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (IsDropDownOpen && GetTemplateChild("Popup") is Popup)
            {
                EnsurePopupBelow();
                ShowSelectedValue();
            }
        });
    }

    private void EnsurePopupBelow()
    {
        if (!IsDropDownOpen || GetTemplateChild("Popup") is not Popup popup)
            return;
        var desired = Math.Max(0, ActualHeight) + DropDownGap;
        if (Math.Abs(popup.VerticalOffset - desired) > 0.01)
            popup.VerticalOffset = desired;
    }

    private void ShowSelectedValue()
    {
        // Stock ComboBox clears the faceplate while the overlay popup is open.
        // Since our popup sits below the field, mirror the selected display text
        // back into the presenter so the field never looks empty.
        if (GetTemplateChild("ContentPresenter") is not ContentPresenter presenter)
            return;
        var selectedText = GetSelectedDisplayText();
        if (presenter.ContentTemplate is not null || !Equals(presenter.Content, selectedText))
        {
            presenter.ContentTemplate = null;
            presenter.Content = selectedText;
        }
        presenter.Opacity = 1;
        presenter.Visibility = Visibility.Visible;
    }

    private string GetSelectedDisplayText()
    {
        var item = SelectedItem;
        if (item is null)
            return string.Empty;
        if (item is ComboBoxItem comboItem)
            return comboItem.Content?.ToString() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(DisplayMemberPath))
        {
            var property = item.GetType().GetProperty(DisplayMemberPath, BindingFlags.Public | BindingFlags.Instance);
            if (property?.GetValue(item) is { } value)
                return value.ToString() ?? string.Empty;
        }
        return item.ToString() ?? string.Empty;
    }
}
