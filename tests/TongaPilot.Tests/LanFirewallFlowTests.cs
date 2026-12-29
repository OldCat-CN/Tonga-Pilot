using System.Net;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static LanFirewallInspection FirewallInspection(LanFirewallStatus status) =>
        new(status, LanFirewallNetworkProfile.Public, true,
            status == LanFirewallStatus.Allowed, false);

    private static async Task ApplicationLanFirewallFlow()
    {
        await using var app = new TempApplication();
        var gameDirectory = Path.Combine(app.Root, "Battlefield V");
        Directory.CreateDirectory(gameDirectory);
        var bfv = Path.Combine(gameDirectory, "bfv.exe");
        await File.WriteAllBytesAsync(bfv, Array.Empty<byte>());
        app.Context.Settings.BfvPath = bfv;

        Check(LanNetworkAdapter.TryCreate(
                  "Radmin VPN", "Radmin VPN", IPAddress.Parse("26.110.169.185"),
                  IPAddress.Parse("255.0.0.0"), 12, out var adapter) && adapter is not null,
            "test RADMIN adapter could not be created");
        var currentAdapter = adapter!;
        var elevated = 0;

        // Allowed: no dialogs and no elevation.
        var inspectCalls = 0;
        var result = await LanFirewallFlow.EnsureAccessAsync(app.Context, currentAdapter,
            (_, _) =>
            {
                inspectCalls++;
                return FirewallInspection(LanFirewallStatus.Allowed);
            },
            _ =>
            {
                elevated++;
                return Task.FromResult(LanFirewallElevationOutcome.Success);
            });
        Check(result == LanFirewallFlowResult.Continue &&
              app.Dialogs.DetailsCalls.Count == 0 && elevated == 0 && inspectCalls == 1,
            "an allowed firewall must continue without dialogs or elevation");

        // Unknown: no false warning.
        app.Dialogs.DetailsCalls.Clear();
        result = await LanFirewallFlow.EnsureAccessAsync(app.Context, currentAdapter,
            (_, _) => FirewallInspection(LanFirewallStatus.Unknown));
        Check(result == LanFirewallFlowResult.Continue && app.Dialogs.DetailsCalls.Count == 0,
            "an unknown firewall state must continue without a warning");

        // LikelyBlocked + Not now: continue and show the concise warning.
        app.Dialogs.DetailsCalls.Clear();
        app.Dialogs.DetailsChoices.Clear();
        app.Dialogs.DetailsChoices.Enqueue(2);
        elevated = 0;
        result = await LanFirewallFlow.EnsureAccessAsync(app.Context, currentAdapter,
            (_, _) => FirewallInspection(LanFirewallStatus.LikelyBlocked),
            _ =>
            {
                elevated++;
                return Task.FromResult(LanFirewallElevationOutcome.Success);
            });
        Check(result == LanFirewallFlowResult.Continue &&
              app.Dialogs.DetailsCalls.Count == 1 && elevated == 0,
            "choosing Not now must continue without elevation");
        var warning = app.Dialogs.DetailsCalls[0];
        Check(warning.Title == "防火墙可能拦截局域网游戏" &&
              warning.Message == "检测到当前网络下没有放行 Battlefield V 的游戏端口。" &&
              warning.Kind == UserMessageKind.Warning,
            "the firewall warning title, message or severity changed");
        Check(warning.Options.SequenceEqual(new[] { "允许访问", "打开防火墙设置", "暂不处理" }),
            "the firewall warning options changed");
        Check(warning.Details.Any(detail =>
                  detail.Label == "游戏程序" && detail.Value == "bfv.exe" && detail.Monospace) &&
              warning.Details.Any(detail =>
                  detail.Label == "当前网络" &&
                  detail.Value.Contains("26.110.169.185/8") &&
                  detail.Value.Contains("公用网络")) &&
              warning.Details.Any(detail =>
                  detail.Label == "检查结果" && detail.Badge == "可能被拦截" &&
                  detail.BadgeKind == UserMessageKind.Error),
            "the firewall warning details changed");

        // Open firewall settings: no elevation and return the settings result.
        app.Dialogs.DetailsCalls.Clear();
        app.Dialogs.DetailsChoices.Clear();
        app.Dialogs.DetailsChoices.Enqueue(1);
        result = await LanFirewallFlow.EnsureAccessAsync(app.Context, currentAdapter,
            (_, _) => FirewallInspection(LanFirewallStatus.LikelyBlocked),
            _ =>
            {
                elevated++;
                return Task.FromResult(LanFirewallElevationOutcome.Success);
            });
        Check(result == LanFirewallFlowResult.OpenedSettings &&
              app.Dialogs.OpenedPaths.Contains("firewall.cpl") && elevated == 0,
            "Open firewall settings must open firewall.cpl without elevation");

        // Allow access then cancel the rule confirmation.
        app.Dialogs.DetailsCalls.Clear();
        app.Dialogs.DetailsChoices.Clear();
        app.Dialogs.DetailsChoices.Enqueue(0);
        app.Dialogs.DetailsChoices.Enqueue(1);
        elevated = 0;
        result = await LanFirewallFlow.EnsureAccessAsync(app.Context, currentAdapter,
            (_, _) => FirewallInspection(LanFirewallStatus.LikelyBlocked),
            _ =>
            {
                elevated++;
                return Task.FromResult(LanFirewallElevationOutcome.Success);
            });
        Check(result == LanFirewallFlowResult.Cancelled &&
              elevated == 0 && app.Dialogs.DetailsCalls.Count == 2,
            "cancelling the rule confirmation must not elevate");
        var confirm = app.Dialogs.DetailsCalls[1];
        Check(confirm.Title == "允许 Battlefield V 通过防火墙" &&
              confirm.Message == "将添加以下 Windows 防火墙入站规则：" &&
              confirm.Kind == UserMessageKind.Information &&
              confirm.Options.SequenceEqual(new[] { "继续", "取消" }),
            "the firewall confirmation text or options changed");
        Check(confirm.Details.Any(detail => detail.Label == "规则名称" &&
                                            detail.Value == LanFirewallRules.RuleName) &&
              confirm.Details.Any(detail => detail.Label == "程序" && detail.Value == bfv) &&
              confirm.Details.Any(detail => detail.Label == "协议 / 端口" &&
                                            detail.Value == "UDP 25200（入站）"),
            "the firewall confirmation details changed");

        // Allow access -> Continue -> helper success -> post-check allowed.
        app.Dialogs.DetailsCalls.Clear();
        app.Dialogs.DetailsChoices.Clear();
        app.Dialogs.DetailsChoices.Enqueue(0);
        app.Dialogs.DetailsChoices.Enqueue(0);
        app.Dialogs.DetailsChoices.Enqueue(0);
        elevated = 0;
        inspectCalls = 0;
        result = await LanFirewallFlow.EnsureAccessAsync(app.Context, currentAdapter,
            (_, _) =>
            {
                inspectCalls++;
                return FirewallInspection(inspectCalls == 1
                    ? LanFirewallStatus.LikelyBlocked
                    : LanFirewallStatus.Allowed);
            },
            _ =>
            {
                elevated++;
                return Task.FromResult(LanFirewallElevationOutcome.Success);
            });
        Check(result == LanFirewallFlowResult.Continue &&
              elevated == 1 && inspectCalls == 2 && app.Dialogs.DetailsCalls.Count == 3,
            "a successful rule addition must re-check and continue");
        var success = app.Dialogs.DetailsCalls[2];
        Check(success.Title == "防火墙规则已添加" &&
              success.Message == "已允许 bfv.exe 接收 UDP 25200 入站连接。" &&
              success.Kind == UserMessageKind.Success &&
              success.Options.SequenceEqual(new[] { "确定" }) &&
              success.Details.Any(detail => detail.Label == "状态" &&
                                            detail.Badge == "已放行" &&
                                            detail.BadgeKind == UserMessageKind.Success),
            "the firewall success dialog changed");

        // Helper reports success but the post-check is still blocked.
        app.Dialogs.DetailsCalls.Clear();
        app.Dialogs.DetailsChoices.Clear();
        app.Dialogs.DetailsChoices.Enqueue(0);
        app.Dialogs.DetailsChoices.Enqueue(0);
        app.Dialogs.DetailsChoices.Enqueue(1);
        result = await LanFirewallFlow.EnsureAccessAsync(app.Context, currentAdapter,
            (_, _) => FirewallInspection(LanFirewallStatus.LikelyBlocked),
            _ => Task.FromResult(LanFirewallElevationOutcome.Success));
        Check(result == LanFirewallFlowResult.Failed && app.Dialogs.DetailsCalls.Count == 3,
            "a still-blocked post-check must show the failure dialog");
        var failure = app.Dialogs.DetailsCalls[2];
        Check(failure.Title == "未能添加防火墙规则" &&
              failure.Message == "管理员权限请求被取消，或系统策略不允许修改防火墙规则。" &&
              failure.Kind == UserMessageKind.Error &&
              failure.Options.SequenceEqual(new[] { "打开防火墙设置", "关闭" }) &&
              failure.Details.Any(detail => detail.Label == "需要放行" &&
                                            detail.Value == "bfv.exe · UDP 25200（入站）"),
            "the firewall failure dialog changed");

        // Elevation failed then Open firewall settings from the failure dialog.
        app.Dialogs.DetailsCalls.Clear();
        app.Dialogs.DetailsChoices.Clear();
        app.Dialogs.DetailsChoices.Enqueue(0);
        app.Dialogs.DetailsChoices.Enqueue(0);
        app.Dialogs.DetailsChoices.Enqueue(0);
        app.Dialogs.OpenedPaths.Clear();
        result = await LanFirewallFlow.EnsureAccessAsync(app.Context, currentAdapter,
            (_, _) => FirewallInspection(LanFirewallStatus.LikelyBlocked),
            _ => Task.FromResult(LanFirewallElevationOutcome.Failed));
        Check(result == LanFirewallFlowResult.OpenedSettings &&
              app.Dialogs.OpenedPaths.SequenceEqual(new[] { "firewall.cpl" }),
            "the failure dialog must be able to open firewall settings");
    }
}
