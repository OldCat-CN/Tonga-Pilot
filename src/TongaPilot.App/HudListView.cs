using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// ListView that enables the native <c>LVS_EX_DOUBLEBUFFER</c> style through
/// WinForms' own double-buffer property. The native style must be applied by
/// the control itself because ListView rebuilds its extended styles after the
/// HandleCreated event, which would otherwise drop externally set bits.
/// </summary>
internal sealed class HudListView : ListView
{
    public HudListView()
    {
        DoubleBuffered = true;
    }
}
