using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static Task ModManifestComparisonPolicy()
    {
        var hashA = new string('a', 64);
        var hashB = new string('b', 64);
        var hashB2 = new string('c', 64);
        var hashC = new string('d', 64);
        var hashD = new string('e', 64);
        var host = ModManifest.Create(new[]
        {
            ModManifestEntry.Create("Alpha", "Author", "1.0", hashA),
            ModManifestEntry.Create("Beta", "Author", "2.0", hashB),
            ModManifestEntry.Create("Gamma", "Author", "1.0", hashC)
        });
        var unordered = ModManifest.Create(new[]
        {
            host.Entries[2],
            host.Entries[0],
            host.Entries[1]
        });

        var ignored = ModManifestComparer.Compare(host, unordered, ModOrderPolicy.IgnoreOrder);
        Check(ignored.IsMatch, "an unordered comparison rejected the same MOD set in another load order");
        Check(ignored.HasOrderDifference, "the comparison did not retain the load-order difference");
        Check(ignored.Rows.All(row => row.Kind == ModMatchKind.Matched),
            "an unordered match produced a non-matched row");

        var ordered = ModManifestComparer.Compare(host, unordered, ModOrderPolicy.RequireSameOrder);
        Check(!ordered.IsMatch, "the required load-order policy did not reject a changed order");
        Check(ordered.CountOf(ModMatchKind.OrderMismatch) > 0,
            "the required load-order policy did not expose order-mismatch rows");
        Check(ModManifestComparer.Compare(host, host, ModOrderPolicy.RequireSameOrder).IsMatch,
            "an identical ordered manifest was not accepted");
        Check(!ModManifestComparer.Compare(host, unordered).IsMatch,
            "the default comparison policy did not require the same load order");
        Check(LanModWire.DefaultPolicy == ModOrderPolicy.RequireSameOrder,
            "the LAN MOD default policy did not require the same load order");
        var mixed = ModManifest.Create(new[]
        {
            host.Entries[1],
            host.Entries[0],
            ModManifestEntry.Create("Delta", "Author", "1.0", hashD)
        });
        var mixedOrder = ModManifestComparer.Compare(host, mixed);
        Check(!mixedOrder.IsMatch, "a manifest with both content and order differences was accepted");
        Check(mixedOrder.CountOf(ModMatchKind.OrderMismatch) == 1,
            "a mixed manifest did not identify the moved MOD");
        Check(mixedOrder.CountOf(ModMatchKind.Missing) == 1 &&
              mixedOrder.CountOf(ModMatchKind.Extra) == 1,
            "a mixed manifest lost its missing/extra diagnostics when order was required");

        var versionMismatch = ModManifest.Create(new[]
        {
            ModManifestEntry.Create("Alpha", "Author", "1.0", hashA),
            ModManifestEntry.Create("Beta", "Author", "2.1", hashB2),
            ModManifestEntry.Create("Delta", "Author", "1.0", hashD)
        });
        var versionDiff = ModManifestComparer.Compare(host, versionMismatch, ModOrderPolicy.IgnoreOrder);
        Check(!versionDiff.IsMatch, "a changed MOD version was accepted");
        Check(versionDiff.CountOf(ModMatchKind.VersionMismatch) == 1,
            "a same-title MOD with another version was not classified as a version mismatch");
        Check(versionDiff.CountOf(ModMatchKind.Missing) == 1,
            "a host-only MOD was not classified as missing");
        Check(versionDiff.CountOf(ModMatchKind.Extra) == 1,
            "a member-only MOD was not classified as extra");

        var contentMismatch = ModManifest.Create(new[]
        {
            ModManifestEntry.Create("Alpha", "Author", "1.0", hashA),
            ModManifestEntry.Create("Beta", "Author", "2.0", hashB2),
            ModManifestEntry.Create("Gamma", "Author", "1.0", hashC)
        });
        var contentDiff = ModManifestComparer.Compare(host, contentMismatch, ModOrderPolicy.IgnoreOrder);
        Check(contentDiff.CountOf(ModMatchKind.ContentMismatch) == 1,
            "the same version with different content was not classified as a content mismatch");
        Check(!contentDiff.IsMatch, "a changed MOD content hash was accepted because its version matched");
        Check(ModManifestComparer.Compare(ModManifest.Empty, ModManifest.Empty).IsMatch,
            "two known empty MOD manifests were not treated as equal");

        var createdManifest = LanModWire.TryCreateManifestResponse(
            "0123456789ABCDEF", "0123456789AB", ModOrderPolicy.IgnoreOrder, host, out var message);
        LanModResponse? response = null;
        Check(createdManifest && message is not null &&
              LanModWire.TryParseResponse(message, out response) && response is not null &&
              response.Manifest is not null && response.Kind == LanModResponseKind.Manifest,
            "the versioned LAN MOD manifest message did not round-trip");
        Check(response?.Manifest is not null &&
              response.Manifest.Entries.Select(entry => entry.Sha256)
                  .SequenceEqual(host.Entries.Select(entry => entry.Sha256)),
            "the LAN MOD manifest message did not preserve entry order");
        Check(LanModWire.TryCreateJoinRequest(
                "0123456789ABCDEF", "0123456789AB", ModOrderPolicy.RequireSameOrder, unordered, out var join) &&
              join is not null && LanModWire.TryParseRequest(join, out var request) && request is not null &&
              request.Kind == LanModRequestKind.Join && request.Policy == ModOrderPolicy.RequireSameOrder &&
              request.Manifest is not null,
            "the LAN MOD join message did not round-trip with its required order policy");
        Check(!LanModWire.TryParseRequest("LMP1|J|1|0123456789ABCDEF|0123456789AB|unordered|not-base64", out _),
            "a malformed LAN MOD join message was accepted");
        return Task.CompletedTask;
    }

    private static async Task LanModLoopbackExchange()
    {
        var loopback = NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(nic => nic.NetworkInterfaceType == NetworkInterfaceType.Loopback);
        var interfaceIndex = loopback?.GetIPProperties().GetIPv4Properties()?.Index ?? 0;
        Check(interfaceIndex > 0, "no loopback IPv4 interface is available for the LAN MOD test");
        if (interfaceIndex <= 0)
            return;

        LanNetworkAdapter.TryCreate("mod-loopback-host", "MOD loopback host",
            IPAddress.Loopback, IPAddress.Parse("255.0.0.0"), interfaceIndex, out var hostAdapter);
        LanNetworkAdapter.TryCreate("mod-loopback-guest", "MOD loopback guest",
            IPAddress.Parse("127.0.0.2"), IPAddress.Parse("255.0.0.0"), interfaceIndex, out var guestAdapter);
        Check(hostAdapter is not null && guestAdapter is not null, "the MOD loopback adapters could not be constructed");
        if (hostAdapter is null || guestAdapter is null)
            return;

        int port;
        using (var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
        {
            probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            port = ((IPEndPoint)probe.LocalEndPoint!).Port;
        }

        var hostEntries = new[]
        {
            ModManifestEntry.Create("Alpha", "Author", "1.0", new string('1', 64)),
            ModManifestEntry.Create("Beta", "Author", "2.0", new string('2', 64))
        };
        var hostManifest = ModManifest.Create(hostEntries);
        var memberManifest = ModManifest.Create(hostEntries);
        var reorderedMember = ModManifest.Create(new[] { hostEntries[1], hostEntries[0] });
        var memberMissing = ModManifest.Create(new[] { hostEntries[0] });
        using var host = new LanDirectoryHost(
            hostAdapter, "MOD loopback room", LanWire.GamePort, port,
            presenceProvider: null, allowCrossSubnetQueries: true,
            modManifestProvider: () => hostManifest);
        try
        {
            host.Start();
            using var client = new LanModExchangeClient(guestAdapter, IPAddress.Loopback, host.Room.Id, port);
            var fetched = client.RequestManifest();
            Check(fetched.Status == LanModManifestStatus.Manifest && fetched.Manifest is not null,
                $"the loopback MOD manifest request failed: {fetched.Status}");
            if (fetched.Manifest is not null)
            {
                Check(fetched.Policy == ModOrderPolicy.RequireSameOrder,
                    "the loopback host did not advertise the required load-order policy");
                var comparison = ModManifestComparer.Compare(fetched.Manifest, memberManifest);
                Check(comparison.IsMatch, "the host manifest changed content or order during the loopback check");
                var accepted = client.RequestJoin(memberManifest, fetched.Policy);
                Check(accepted.Status == LanModJoinStatus.Accepted,
                    "the host did not accept a member with identical content and load order");
                var reordered = client.RequestJoin(reorderedMember, fetched.Policy);
                Check(reordered.Status == LanModJoinStatus.Rejected,
                    "the host accepted a member with a different load order");
                var rejected = client.RequestJoin(memberMissing, fetched.Policy);
                Check(rejected.Status == LanModJoinStatus.Rejected,
                    "the host accepted a member missing a required MOD");
            }

            hostManifest = null;
            var unavailable = client.RequestManifest();
            Check(unavailable.Status == LanModManifestStatus.Unavailable,
                "a host without a loaded manifest did not report the check as unavailable");
        }
        finally
        {
            host.Dispose();
        }

        await Task.CompletedTask;
    }

    private static Task ModLaunchSessionSnapshot()
    {
        var session = new ModLaunchSession();
        Check(!session.IsKnown && session.Current is null, "a new MOD launch session must be unknown");
        session.SetKnown(ModManifest.Empty);
        Check(session.IsKnown && session.Current is not null && session.Current.Count == 0,
            "a known vanilla launch was not distinguished from an unknown manifest");
        session.SetUnknown();
        Check(!session.IsKnown && session.Current is null, "setting the MOD launch session unknown did not clear it");
        var built = new BuiltModInfo("id", "Alpha.fbmod", "Alpha", "1.0", new string('a', 64),
            "Author", "Category", string.Empty);
        var manifest = ModLaunchSession.TryFromBuiltMods(new[] { built });
        Check(manifest is not null && manifest.Count == 1 && manifest.Entries[0].Title == "Alpha",
            "a valid active MOD build was not converted to a network-safe manifest");
        var invalid = new BuiltModInfo("id", "Broken.fbmod", "Broken", "1.0", "not-a-hash",
            "Author", "Category", string.Empty);
        Check(ModLaunchSession.TryFromBuiltMods(new[] { invalid }) is null,
            "an invalid active MOD record was converted into a partially matched manifest");
        session.SetKnown(manifest!);
        session.Clear();
        Check(!session.IsKnown && session.Current is null, "clearing the MOD launch session did not clear it");
        return Task.CompletedTask;
    }

    private static Task ModLeavePromptState()
    {
        var hashA = new string('a', 64);
        var hashB = new string('b', 64);
        var alpha = new InstalledMod
        {
            Id = "alpha",
            Name = "alpha.fbmod",
            Title = "Alpha",
            Sha256 = hashA,
            Installed = true,
            Enabled = true
        };
        var beta = new InstalledMod
        {
            Id = "beta",
            Name = "beta.fbmod",
            Title = "Beta",
            Sha256 = hashB,
            Installed = true,
            Enabled = true
        };
        var pendingLocal = new InstalledMod
        {
            Id = "pending",
            Name = "pending.fbmod",
            Title = "Pending",
            Sha256 = new string('c', 64),
            Installed = false,
            Enabled = true
        };
        var active = new ModActiveBuildInfo(
            "build-1",
            DateTime.UnixEpoch,
            new[]
            {
                new BuiltModInfo(alpha.Id, alpha.Name, alpha.Title, "1.0", hashA, string.Empty, string.Empty, string.Empty),
                new BuiltModInfo(beta.Id, beta.Name, beta.Title, "1.0", hashB, string.Empty, string.Empty, string.Empty)
            });

        var clean = ModManagementState.EvaluateLeavePrompt(new[] { alpha, beta, pendingLocal }, active);
        Check(!clean.ShouldPrompt && clean.Reason == ModLeavePromptReason.None,
            "MOD management must not prompt to leave for a clean active build or a session-only pending queue");
        Check(ModManagementState.CountManagedChanges(new[] { beta, alpha }, active) == 2 &&
              ModManagementState.CountPendingInstallChanges(2, 1) == 3,
            "pending queue additions must be added to active enable/order changes without dropping either count");

        beta.Enabled = false;
        var unsaved = ModManagementState.EvaluateLeavePrompt(new[] { alpha, beta }, active);
        Check(unsaved.ShouldPrompt && !unsaved.RebuildRequired &&
              unsaved.Reason == ModLeavePromptReason.UnsavedChanges && unsaved.PendingChangeCount == 1,
            "disabling an active plugin without saving must require the unsaved-change leave prompt");

        beta.Installed = false;
        var rebuild = ModManagementState.EvaluateLeavePrompt(new[] { alpha, beta }, null);
        Check(rebuild.ShouldPrompt && rebuild.RebuildRequired &&
              rebuild.Reason == ModLeavePromptReason.RebuildRequired && rebuild.PendingChangeCount == 1,
            "uninstalling a plugin from the active build must require the rebuild prompt for the remaining plugin");

        alpha.Enabled = false;
        var stopped = ModManagementState.EvaluateLeavePrompt(new[] { alpha, beta }, null);
        Check(!stopped.ShouldPrompt && stopped.Reason == ModLeavePromptReason.None,
            "leaving MOD management must not prompt when no enabled installed plugins remain");
        Check(LauncherLocalization.EnglishTranslations.ContainsKey("丢弃修改并返回") &&
              LauncherLocalization.EnglishTranslations.ContainsKey(
                  "有 {0} 项启用或排序修改尚未保存。保存修改会应用这些修改；丢弃修改会恢复当前活动安装配置并清空待安装队列，已生效的卸载或应用更新不会撤销。"),
            "the MOD leave discard action and its explanation must have English translations");
        return Task.CompletedTask;
    }
}
