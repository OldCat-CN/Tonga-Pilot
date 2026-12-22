using System;
using System.Drawing;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// A HudListView whose rows are painted by a page-supplied presenter. The
/// overrides suppress the generic theme row handlers, which would otherwise
/// draw text and backgrounds over the rich layout. Column headers, native
/// selection, keyboard navigation and scrollbars are still provided by the
/// native ListView.
/// </summary>
internal sealed class HudRichListView : HudListView
{
    public Action<DrawListViewItemEventArgs>? PaintItem { get; set; }
    public Action<DrawListViewSubItemEventArgs>? PaintSubItem { get; set; }

    public HudRichListView()
    {
        OwnerDraw = true;
    }

    /// <summary>
    /// Details rows derive their height from the small image list. A one-pixel
    /// transparent image at the requested height is the standard way to give
    /// an owner-drawn ListView taller rows without adding child controls.
    /// </summary>
    public void ApplyRowHeight(int height)
    {
        height = Math.Max(1, height);
        if (SmallImageList is { } existing && existing.ImageSize.Height == height)
            return;

        var images = new ImageList
        {
            ImageSize = new Size(height, height),
            ColorDepth = ColorDepth.Depth32Bit
        };
        images.Images.Add(new Bitmap(height, height));

        var old = SmallImageList;
        SmallImageList = images;
        old?.Dispose();
        foreach (ListViewItem item in Items)
            item.ImageIndex = 0;
    }

    protected override void OnDrawItem(DrawListViewItemEventArgs e)
    {
        e.DrawDefault = false;
        PaintItem?.Invoke(e);
    }

    protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
    {
        e.DrawDefault = false;
        PaintSubItem?.Invoke(e);
    }
}
