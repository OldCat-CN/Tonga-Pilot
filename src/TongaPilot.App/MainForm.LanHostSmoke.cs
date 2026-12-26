using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

public sealed partial class MainForm
{
    /// <summary>
    /// Offline probe for the LAN host page: with a deterministic adapter list,
    /// finishing enumeration must replace the loading caption with the status
    /// that was shown before the reload.
    /// </summary>
    private async Task VerifyLanHostAdapterStatusAsync()
    {
        var originalLanguage = LauncherLocalization.CurrentLanguage;
        try
        {
            if (!LanNetworkAdapter.TryCreate("lan-host-status-probe", "LAN host status probe",
                    IPAddress.Parse("192.168.10.10"), IPAddress.Parse("255.255.255.0"), 1, out var adapter) ||
                adapter is null)
            {
                throw new InvalidOperationException("The LAN host smoke adapter could not be created.");
            }

            var adapters = new[] { adapter };
            foreach (var language in new[] { LauncherLocalization.SimplifiedChinese, LauncherLocalization.English })
            {
                LauncherLocalization.SetLanguage(language);
                using var page = new LanHostPage(this, () => adapters);
                using var view = page.View;
                UiLocalization.Apply(view);

                var initialStatus = Loc.T("尚未创建局域网房间。");
                var loadingStatus = Loc.T("正在读取局域网网卡...");
                var statusLabel = RoomControlDescendants(view).OfType<Label>()
                    .Single(label => label.Text == initialStatus);

                page.OnActivated();
                var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
                while (statusLabel.Text == loadingStatus && DateTime.UtcNow < deadline)
                    await Task.Delay(20);

                if (statusLabel.Text == loadingStatus)
                    throw new InvalidOperationException(
                        "The LAN host page kept showing the adapter loading status after enumeration finished.");
                if (statusLabel.Text != initialStatus)
                    throw new InvalidOperationException(
                        "The LAN host page did not restore its previous status after loading adapters.");
            }
        }
        finally
        {
            LauncherLocalization.SetLanguage(originalLanguage);
        }
    }
}
