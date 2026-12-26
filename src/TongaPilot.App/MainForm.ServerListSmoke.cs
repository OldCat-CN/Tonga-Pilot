using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace TongaPilot;

public sealed partial class MainForm
{
    /// <summary>
    /// The LAN list has five data columns while the online list has six. Both
    /// use the shared layout, which must ignore the theme-owned empty header
    /// filler column; otherwise the LAN list reserves a blank trailing column
    /// and takes that width away from its room column.
    /// </summary>
    private static void VerifyServerListColumnLayout()
    {
        VerifyServerListColumnLayout("LAN", 5);
        VerifyServerListColumnLayout("online", 6);
    }

    private static void VerifyServerListColumnLayout(string name, int dataColumnCount)
    {
        using var host = new Panel();
        using var list = new HudRichListView
        {
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            GridLines = false,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            BorderStyle = BorderStyle.FixedSingle,
            UseCompatibleStateImageBehavior = false
        };
        for (var i = 0; i < dataColumnCount; i++)
            list.Columns.Add("C" + i, 120, HorizontalAlignment.Left);
        host.Controls.Add(list);

        UiTheme.ApplyToPage(host);

        var scale = Math.Max(1.0, list.DeviceDpi / 96.0);
        int Scale(int logical) => (int)Math.Round(logical * scale);

        // Wide enough that the room column receives all remaining width
        // instead of its minimum, which would hide the extra-column defect.
        list.ClientSize = new Size(Scale(1200), Scale(260));
        ServerListPainter.ApplyListLayout(list);

        var expected = new List<int>
        {
            0,
            Scale(ServerListPainter.MapColumnLogicalWidth),
            Scale(ServerListPainter.StatusColumnLogicalWidth),
            Scale(ServerListPainter.PlayersColumnLogicalWidth),
            Scale(ServerListPainter.LatencyColumnLogicalWidth)
        };
        if (dataColumnCount >= 6)
            expected.Add(Scale(ServerListPainter.NatColumnLogicalWidth));
        var fixedWidth = 0;
        for (var i = 1; i < expected.Count; i++)
            fixedWidth += expected[i];
        expected[0] = list.ClientSize.Width - fixedWidth;
        if (expected[0] <= Scale(ServerListPainter.MinRoomColumnLogicalWidth))
            throw new InvalidOperationException(
                $"The {name} list layout probe must be wider than the minimum room width.");

        if (list.Columns.Count != dataColumnCount + 1 ||
            !UiTheme.IsListViewHeaderFiller(list, dataColumnCount) ||
            UiTheme.GetListViewDataColumnCount(list) != dataColumnCount)
            throw new InvalidOperationException(
                $"The {name} list must keep exactly one theme-owned header filler column.");

        var dataWidths = new int[dataColumnCount];
        for (var i = 0; i < dataColumnCount; i++)
            dataWidths[i] = list.Columns[i].Width;
        for (var i = 0; i < dataColumnCount; i++)
        {
            if (dataWidths[i] != expected[i])
                throw new InvalidOperationException(
                    $"The {name} list column {i} width changed unexpectedly: " +
                    $"expected {expected[i]}, actual {dataWidths[i]}.");
        }
        if (list.Columns[dataColumnCount].Width != 0)
            throw new InvalidOperationException(
                $"The {name} list header filler must not reserve a blank trailing column.");
    }
}
