using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Services;
using TongaPilot.Core;
using TongaPilot.ViewModels;
using TongaPilot.Views;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace TongaPilot;

public sealed partial class MainWindow
{
    /// <summary>
    /// Smoke-only visual review: renders the real LAN room detail XAML in the
    /// smoke host with synthetic MOD data. It never grants feature access,
    /// negotiates RCON or changes the production navigation/gate.
    /// </summary>
    private async Task CaptureModReviewAsync(string directory)
    {
        var output = Path.GetFullPath(directory);
        Directory.CreateDirectory(output);
        var loopback = NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(nic => nic.NetworkInterfaceType == NetworkInterfaceType.Loopback);
        var interfaceIndex = loopback?.GetIPProperties().GetIPv4Properties()?.Index ?? 0;
        if (interfaceIndex <= 0)
            throw new InvalidOperationException("The MOD review requires a loopback IPv4 interface.");
        if (!LanNetworkAdapter.TryCreate("mod-review-host", "MOD review host", IPAddress.Loopback,
                IPAddress.Parse("255.0.0.0"), interfaceIndex, out var hostAdapter) ||
            !LanNetworkAdapter.TryCreate("mod-review-guest", "MOD review guest", IPAddress.Parse("127.0.0.2"),
                IPAddress.Parse("255.0.0.0"), interfaceIndex, out var guestAdapter) ||
            hostAdapter is null || guestAdapter is null)
        {
            throw new InvalidOperationException("The MOD review loopback adapters could not be created.");
        }

        var hostEntries = new[]
        {
            ModManifestEntry.Create("夜战扩展", "社区作者", "1.4.0", HashFor("review-host-night")),
            ModManifestEntry.Create("高清贴图", "社区作者", "1.3.0", HashFor("review-host-texture")),
            ModManifestEntry.Create("真实天气", "社区作者", "2.0.0", HashFor("review-host-weather")),
            ModManifestEntry.Create("班加西夜战", "社区作者", "1.2.0", HashFor("review-host-bengazi"))
        };
        var localEntries = new[]
        {
            ModManifestEntry.Create("班加西夜战", "社区作者", "1.2.0", HashFor("review-host-bengazi")),
            ModManifestEntry.Create("高清贴图", "社区作者", "1.4.0", HashFor("review-local-texture")),
            ModManifestEntry.Create("旧版音效包", "社区作者", "1.0.2", HashFor("review-local-sound")),
            ModManifestEntry.Create("真实天气", "社区作者", "2.0.0", HashFor("review-host-weather"))
        };
        var hostManifest = ModManifest.Create(hostEntries);
        var localManifest = ModManifest.Create(localEntries);
        var rules = LanRoomRuleCodec.Encode(ServerSettingsProfile.CreateDefault());
        var presence = new LanRoomPresence(
            "Levels/MP/MP_Bunker/MP_Bunker",
            "Breakthrough0",
            4,
            64,
            60,
            PasswordRequired: false,
            PlayersKnown: true,
            SpectatorAllowed: true,
            RulesToken: rules);
        using var host = new LanDirectoryHost(
            hostAdapter, "TongaPilot3463", LanWire.GamePort, LanWire.DirectoryPort,
            presenceProvider: () => presence, allowCrossSubnetQueries: true,
            modManifestProvider: () => hostManifest);
        var previousLanguage = _context.Settings.Language;
        var pageHostStates = PageHost.Children.OfType<FrameworkElement>()
            .Select(child => (Child: child, Visibility: child.Visibility))
            .ToArray();
        if (ViewModel.FindPage(PageIds.LanRoomDetail) is not LanRoomDetailViewModel detailViewModel)
            throw new InvalidOperationException("The MOD review could not find the LAN room detail view.");
        if (ViewModel.FindPage(PageIds.LanModList) is not LanModListViewModel listViewModel)
            throw new InvalidOperationException("The MOD review could not find the LAN MOD list view.");
        var detailView = CreateView(detailViewModel) as LanRoomDetailPage
                         ?? throw new InvalidOperationException("The MOD review could not create the LAN room detail view.");
        var listView = CreateView(listViewModel) as LanModListPage
                       ?? throw new InvalidOperationException("The MOD review could not create the LAN MOD list view.");

        try
        {
            _context.SetLanguage("zh-CN");
            host.Start();
            var room = new LanRoom(
                IPAddress.Loopback, host.Room.Id, "TongaPilot3463", LanWire.GamePort, presence);
            var discovered = new LanDiscoveredRoom(room, DateTimeOffset.UtcNow) { LatencyMs = 18 };
            _context.LanDetail.Select(guestAdapter, discovered);
            _context.ModLaunch.SetKnown(localManifest);
            foreach (var child in PageHost.Children.OfType<FrameworkElement>())
                child.Visibility = Visibility.Collapsed;
            if (!PageHost.Children.Contains(detailView))
                PageHost.Children.Add(detailView);
            detailView.Visibility = Visibility.Visible;
            detailView.Opacity = 1;
            detailView.IsHitTestVisible = false;
            detailViewModel.OnActivated();
            if (!await WaitForModReviewConditionAsync(
                    () => string.Equals(detailViewModel.ModCheckStatusText,
                        LauncherLocalization.T("与房主不一致"), StringComparison.Ordinal),
                    TimeSpan.FromSeconds(7)))
            {
                throw new InvalidOperationException(
                    $"The MOD review page did not produce the expected mismatch ({detailViewModel.ModCheckStatusText}).");
            }

            await Task.Delay(450);
            await CaptureSmokeElementAsync(Root, Path.Combine(output, "lan-room-detail-mod-strip.png"));

            foreach (var child in PageHost.Children.OfType<FrameworkElement>())
                child.Visibility = Visibility.Collapsed;
            if (!PageHost.Children.Contains(listView))
                PageHost.Children.Add(listView);
            listView.Visibility = Visibility.Visible;
            listView.Opacity = 1;
            listView.IsHitTestVisible = false;
            listViewModel.OnActivated();
            if (!await WaitForModReviewConditionAsync(() => listViewModel.HasRows, TimeSpan.FromSeconds(3)))
                throw new InvalidOperationException("The LAN MOD list page did not populate its comparison rows.");
            await Task.Delay(450);
            await CaptureSmokeElementAsync(Root, Path.Combine(output, "lan-mod-list-page.png"));

            listViewModel.Rows[0].ShowHostDetailsCommand.Execute(null);
            if (!await WaitForModReviewConditionAsync(() => listViewModel.Details.IsOpen, TimeSpan.FromSeconds(3)))
                throw new InvalidOperationException("The LAN MOD list read-only details did not open.");
            await Task.Delay(450);
            await CaptureSmokeElementAsync(Root, Path.Combine(output, "lan-mod-list-details.png"));
        }
        finally
        {
            listViewModel.Details.Close();
            listViewModel.OnDeactivated();
            detailViewModel.OnDeactivated();
            _context.LanDetail.Clear();
            _context.ModLaunch.Clear();
            host.Dispose();
            foreach (var state in pageHostStates)
                state.Child.Visibility = state.Visibility;
            PageHost.Children.Remove(detailView);
            PageHost.Children.Remove(listView);
            detailView.Opacity = 0;
            detailView.IsHitTestVisible = false;
            listView.Opacity = 0;
            listView.IsHitTestVisible = false;

            _context.SetLanguage(previousLanguage);
        }
    }

    private async Task<bool> WaitForModReviewConditionAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
                return true;
            await Task.Delay(50);
        }

        return condition();
    }

    private static string HashFor(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static async Task CaptureSmokeElementAsync(UIElement element, string path)
    {
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(element);
        var pixels = await bitmap.GetPixelsAsync();
        var width = (uint)bitmap.PixelWidth;
        var height = (uint)bitmap.PixelHeight;
        if (width == 0 || height == 0)
            throw new InvalidOperationException("The MOD review screenshot has no pixels.");

        var bytes = new byte[pixels.Length];
        using (var reader = DataReader.FromBuffer(pixels))
            reader.ReadBytes(bytes);

        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            width, height, 96, 96, bytes);
        await encoder.FlushAsync();
        using (var streamReader = new DataReader(stream.GetInputStreamAt(0)))
        {
            await streamReader.LoadAsync((uint)stream.Size);
            var png = new byte[stream.Size];
            streamReader.ReadBytes(png);
            await File.WriteAllBytesAsync(path, png);
        }
    }
}
