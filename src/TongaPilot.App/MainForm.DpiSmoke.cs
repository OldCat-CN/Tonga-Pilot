using System;
using System.Collections.Generic;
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
        var dialog144 = ProbeHudDialogMetrics("before-dpi-moves", originalDpi);
        var messageBox144 = ProbeMessageBoxMetrics("before-dpi-moves", originalDpi);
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
        var dialog96 = ProbeHudDialogMetrics("after-outbound", outboundDpi);
        var messageBox96 = ProbeMessageBoxMetrics("after-outbound", outboundDpi);
        AssertScaledDialogSize("HudDialog", dialog144, dialog96, originalDpi, outboundDpi);
        AssertScaledDialogSize("UiMessageBox", messageBox144, messageBox96, originalDpi, outboundDpi);

        if (_pages.Find(PageIds.Help)?.View is { } helpPage)
        {
            SelectTab(helpPage);
            await Task.Delay(120);
            if (!ReferenceEquals(_tabs.SelectedTab, helpPage) || !helpPage.Visible)
                throw new InvalidOperationException("UI DPI smoke could not show the deferred help page.");
        }
        if (_pages.Find(PageIds.LanSetup)?.View is { } lanHostPage)
        {
            SelectTab(lanHostPage);
            await Task.Delay(150);
            AuditPageFonts("lan-host after outbound DPI", lanHostPage);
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
        var returnedDialog = ProbeHudDialogMetrics("after-return", returnDpi);
        var returnedMessageBox = ProbeMessageBoxMetrics("after-return", returnDpi);
        if (returnedDialog != dialog144 || returnedMessageBox != messageBox144)
        {
            throw new InvalidOperationException(
                "Dialog sizes did not match after the mixed-DPI round-trip.");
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

    private void AuditPageFonts(string label, Control page)
    {
        var activeDpi = UiFonts.ActiveDpi;
        var allowed = new List<Font>();
        foreach (var kind in Enum.GetValues<UiFontKind>())
            allowed.Add(UiFonts.ForDpi(activeDpi)[kind]);
        var expectedBody = UiFonts.ForDpi(activeDpi)[UiFontKind.Body];

        var mismatches = new List<string>();
        Collect(page);
        if (mismatches.Count > 0)
        {
            var message =
                $"UI DPI smoke font audit {label}: {mismatches.Count} mismatch(es); " +
                $"expectedBody={expectedBody.SizeInPoints:0.##}pt/height={expectedBody.Height}, " +
                string.Join("; ", mismatches.GetRange(0, Math.Min(8, mismatches.Count)));
            _log.Warn(message);
            throw new InvalidOperationException(message);
        }
        else
        {
            _log.Info($"UI DPI smoke font audit {label}: all control fonts match DeviceDpi={activeDpi}.");
        }

        void Collect(Control control)
        {
            if (control.IsDisposed)
                return;
            var matched = false;
            foreach (var font in allowed)
            {
                if (string.Equals(control.Font.FontFamily.Name, font.FontFamily.Name, StringComparison.Ordinal) &&
                    control.Font.Style == font.Style &&
                    Math.Abs(control.Font.SizeInPoints - font.SizeInPoints) < 0.05f &&
                    control.Font.Height == font.Height)
                {
                    matched = true;
                    break;
                }
            }
            if (!matched)
            {
                mismatches.Add(
                    $"{control.GetType().Name}'{control.Text}'={control.Font.FontFamily.Name} " +
                    $"{control.Font.SizeInPoints:0.##}pt/{control.Font.Unit}");
            }
            foreach (Control child in control.Controls)
                Collect(child);
        }
    }

    private Size ProbeHudDialogMetrics(string label, int targetDpi)
    {
        using var dialog = new HudDialog(this, "Dialog metrics", new Size(620, 260));
        var probeLabel = new Label
        {
            AutoSize = true,
            Font = UiTheme.BodyFont,
            Text = "Probe 探针",
            Location = new Point(16, 16)
        };
        dialog.Content.Controls.Add(probeLabel);
        _log.Info(
            $"UI DPI smoke dialog {label} constructed: DeviceDpi={dialog.DeviceDpi}, ClientSize={dialog.ClientSize}, " +
            $"AutoScaleDimensions={dialog.AutoScaleDimensions}, CurrentScaleDimensions={dialog.CurrentAutoScaleDimensions}, " +
            $"ActiveDpi={UiFonts.ActiveDpi}, labelFont={probeLabel.Font.Size}, labelSize={probeLabel.Size}.");
        if (UiFonts.ActiveDpi != 96)
            throw new InvalidOperationException("Dialog construction must use the 96-DPI design font set.");
        dialog.Show(this);
        Application.DoEvents();
        _log.Info(
            $"UI DPI smoke dialog {label}: DeviceDpi={dialog.DeviceDpi}, ClientSize={dialog.ClientSize}, " +
            $"AutoScaleDimensions={dialog.AutoScaleDimensions}, CurrentScaleDimensions={dialog.CurrentAutoScaleDimensions}, " +
            $"labelFont={probeLabel.Font.Size}, labelSize={probeLabel.Size}.");
        if (dialog.DeviceDpi != targetDpi ||
            !ReferenceEquals(probeLabel.Font, UiFonts.ForDpi(targetDpi)[UiFontKind.Body]))
        {
            throw new InvalidOperationException(
                $"HudDialog did not apply the target DPI {targetDpi} to its content.");
        }

        var expectedWidth = (int)Math.Round(620f * targetDpi / 96f);
        if (dialog.ClientSize.Width != expectedWidth)
        {
            throw new InvalidOperationException(
                $"HudDialog width {dialog.ClientSize.Width} does not match DPI {targetDpi} (expected {expectedWidth}).");
        }

        var size = dialog.ClientSize;
        dialog.Close();
        return size;
    }

    private Size ProbeMessageBoxMetrics(string label, int targetDpi)
    {
        var observed = Size.Empty;
        string? failure = null;
        using var timer = new System.Windows.Forms.Timer { Interval = 120 };
        timer.Tick += (_, _) =>
        {
            HudDialog? dialog = Form.ActiveForm as HudDialog;
            if (dialog is null)
            {
                foreach (Form open in Application.OpenForms)
                {
                    if (open is HudDialog { Visible: true } candidate)
                    {
                        dialog = candidate;
                        break;
                    }
                }
            }
            if (dialog is null)
                return;
            timer.Stop();
            observed = dialog.ClientSize;
            _log.Info(
                $"UI DPI smoke messagebox {label}: DeviceDpi={dialog.DeviceDpi}, " +
                $"ClientSize={dialog.ClientSize}, AutoScaleDimensions={dialog.AutoScaleDimensions}.");
            if (dialog.DeviceDpi != targetDpi)
            {
                failure =
                    $"UiMessageBox appeared at DeviceDpi={dialog.DeviceDpi}, expected {targetDpi}.";
            }
            dialog.DialogResult = DialogResult.Cancel;
            dialog.Close();
        };
        timer.Start();
        UiMessageBox.Show(
            this,
            "目标游戏目录：F:\\SteamLibrary\\steamapps\\common\\Battlefield V\\" +
            "\n联网更新会检查并按需更新本地上游基线，再生成适配插件并安装；使用随附版会跳过联网检查，直接从本地基线生成适配插件并安装。\n" +
            "配置、数据和其他模组登记会保留；完成后下次启动游戏时生效。",
            "更新人机插件",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question,
            ("联网更新", "使用随附版"));
        if (observed.IsEmpty)
            throw new InvalidOperationException("UiMessageBox smoke probe was not observed.");
        if (failure is not null)
            throw new InvalidOperationException(failure);
        var expectedWidth = (int)Math.Round(620f * targetDpi / 96f);
        if (observed.Width != expectedWidth)
        {
            throw new InvalidOperationException(
                $"UiMessageBox width {observed.Width} does not match DPI {targetDpi} (expected {expectedWidth}).");
        }
        return observed;
    }

    private static void AssertScaledDialogSize(
        string name,
        Size fromDpi,
        Size toDpi,
        int sourceDpi,
        int targetDpi)
    {
        var expectedWidth = fromDpi.Width * targetDpi / (float)sourceDpi;
        var expectedHeight = fromDpi.Height * targetDpi / (float)sourceDpi;
        if (Math.Abs(toDpi.Width - expectedWidth) > 1f ||
            Math.Abs(toDpi.Height - expectedHeight) > 1f)
        {
            throw new InvalidOperationException(
                $"{name} did not scale consistently: {fromDpi} at {sourceDpi} DPI became {toDpi} at {targetDpi} DPI.");
        }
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
               stopwatch.ElapsedMilliseconds < 8000)
        {
            await Task.Delay(20);
        }

        if (_appliedDpiRefreshVersion != _dpiRefreshVersion ||
            UiFonts.ActiveDpi != dpi)
        {
            throw new TimeoutException(
                $"UI DPI smoke {label} did not finish the deferred refresh within 8000 ms.");
        }
        if (stopwatch.ElapsedMilliseconds > 8000)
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
