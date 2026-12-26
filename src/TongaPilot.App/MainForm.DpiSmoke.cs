using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TongaPilot;

public sealed partial class MainForm
{
    /// <summary>
    /// Offline UI regression for the cross-DPI path: a hidden tab must not be
    /// touched by the deferred shell refresh, but selecting it must apply the
    /// active DPI font set before its first visible frame.
    /// </summary>
    private void VerifyDeferredDpiRefreshKeepsHiddenTabsLazy()
    {
        var staleDpi = UiFonts.ActiveDpi == 96 ? 144 : 96;
        var staleBodyFont = UiFonts.ForDpi(staleDpi)[UiFontKind.Body];
        using var hidden = new LauncherTabPage("dpi-smoke-hidden")
        {
            BackColor = Color.Transparent
        };
        var label = new Label
        {
            AutoSize = true,
            Font = staleBodyFont,
            Text = "DPI smoke"
        };
        hidden.Controls.Add(label);
        _tabs.TabPages.Add(hidden);
        try
        {
            if (hidden.Visible)
                throw new InvalidOperationException("DPI smoke page must start hidden.");

            ApplyDeferredUiDpiRefresh();
            if (!ReferenceEquals(label.Font, staleBodyFont))
            {
                throw new InvalidOperationException(
                    "Deferred DPI refresh must not rewrite fonts in hidden tabs.");
            }

            PreparePageForDisplay(hidden);
            if (!ReferenceEquals(label.Font, UiFonts.Active[UiFontKind.Body]))
            {
                throw new InvalidOperationException(
                    "Selecting a hidden tab after a DPI move must refresh its font set.");
            }
        }
        finally
        {
            _tabs.TabPages.Remove(hidden);
        }
    }

    /// <summary>
    /// Optional manual regression: moves this real window to another monitor
    /// with a different DPI after all feature pages exist, waits for the
    /// coalesced refresh, then moves back. Run with --ui-smoke-test
    /// --ui-smoke-dpi-transition. On a single-DPI desktop it logs a skip.
    /// </summary>
    private async Task RunUiDpiTransitionSmokeAsync()
    {
        var originalScreen = Screen.FromHandle(Handle);
        Screen? otherScreen = null;
        foreach (var screen in Screen.AllScreens)
        {
            if (!string.Equals(screen.DeviceName, originalScreen.DeviceName, StringComparison.Ordinal))
            {
                otherScreen = screen;
                break;
            }
        }
        if (otherScreen is null)
        {
            _log.Warn("UI DPI smoke skipped: no second monitor was found.");
            return;
        }

        var originalDpi = DeviceDpi;
        var originalLocation = Location;
        _log.Info($"UI DPI smoke: all feature pages attached; moving from DeviceDpi={originalDpi}.");
        EnsureFeaturePagesBuilt();
        SetFeatureUi(true);
        // This smoke isolates the cross-DPI path; normal background warm-up
        // would otherwise consume UI turns during the move.
        _prewarmer?.Reset();
        await Task.Delay(150);

        var otherLocation = new Point(
            otherScreen.WorkingArea.Left + 40,
            otherScreen.WorkingArea.Top + 40);
        var outboundDpi = await MoveAndAwaitDpiRefreshAsync(
            otherLocation,
            originalDpi,
            "outbound");
        if (outboundDpi == originalDpi)
        {
            _log.Warn("UI DPI smoke skipped: the second monitor uses the same DPI.");
            return;
        }

        if (_pages.Find(PageIds.Help)?.View is { } helpPage)
        {
            SelectTab(helpPage);
            await Task.Delay(120);
            if (!ReferenceEquals(_tabs.SelectedTab, helpPage) || !helpPage.Visible)
                throw new InvalidOperationException("UI DPI smoke could not show the deferred help page.");
        }
        if (_pages.Find(PageIds.ServerSettings)?.View is { } serverSettingsPage)
        {
            SelectTab(serverSettingsPage);
            await Task.Delay(120);
            if (!ReferenceEquals(_tabs.SelectedTab, serverSettingsPage) ||
                !serverSettingsPage.Visible)
            {
                throw new InvalidOperationException(
                    "UI DPI smoke could not show the deferred server settings page.");
            }
        }
        _tabs.SelectedTab = _mainMenuTab;

        var returnDpi = await MoveAndAwaitDpiRefreshAsync(
            originalLocation,
            outboundDpi,
            "return");
        if (returnDpi != originalDpi)
        {
            throw new InvalidOperationException(
                $"UI DPI smoke did not return to DeviceDpi={originalDpi}; observed {returnDpi}.");
        }

        if (_pages.Find(PageIds.Help)?.View is { } returnedHelpPage)
        {
            SelectTab(returnedHelpPage);
            await Task.Delay(120);
        }
        if (_pages.Find(PageIds.ServerSettings)?.View is { } returnedServerSettingsPage)
        {
            SelectTab(returnedServerSettingsPage);
            await Task.Delay(120);
        }
        if (_mainMenuTab is not null)
            _tabs.SelectedTab = _mainMenuTab;

        _log.Info("UI DPI smoke: mixed-DPI round-trip completed.");
    }

    private async Task<int> MoveAndAwaitDpiRefreshAsync(
        Point location,
        int previousDpi,
        string label)
    {
        var stopwatch = Stopwatch.StartNew();
        var setLocationWatch = Stopwatch.StartNew();
        Location = location;
        _log.Info(
            $"UI DPI smoke {label}: Location setter took {setLocationWatch.ElapsedMilliseconds} ms, " +
            $"DeviceDpi={DeviceDpi}.");
        while (DeviceDpi == previousDpi && stopwatch.ElapsedMilliseconds < 2500)
            await Task.Delay(20);

        if (DeviceDpi == previousDpi)
            return previousDpi;

        var dpi = DeviceDpi;
        while ((_appliedDpiRefreshVersion != _dpiRefreshVersion ||
                UiFonts.ActiveDpi != dpi) &&
               stopwatch.ElapsedMilliseconds < 5000)
        {
            await Task.Delay(20);
        }

        if (_appliedDpiRefreshVersion != _dpiRefreshVersion ||
            UiFonts.ActiveDpi != dpi)
        {
            throw new TimeoutException(
                $"UI DPI smoke {label} did not finish the deferred refresh within 5000 ms.");
        }
        if (stopwatch.ElapsedMilliseconds > 5000)
        {
            throw new TimeoutException(
                $"UI DPI smoke {label} took {stopwatch.ElapsedMilliseconds} ms; " +
                "the UI thread exceeded the responsiveness budget.");
        }

        _log.Info(
            $"UI DPI smoke {label}: DeviceDpi {previousDpi}->{dpi}, " +
            $"settled in {stopwatch.ElapsedMilliseconds} ms, ClientSize={ClientSize}.");
        return dpi;
    }
}
