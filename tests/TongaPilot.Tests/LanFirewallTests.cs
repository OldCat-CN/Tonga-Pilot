using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static LanFirewallRuleInfo FirewallRule(
        bool enabled = true,
        int direction = LanFirewallRules.DirectionInbound,
        int action = LanFirewallRules.ActionAllow,
        int protocol = LanFirewallRules.ProtocolUdp,
        string? localPorts = "25200",
        string? applicationName = @"C:\Games\Battlefield V\bfv.exe",
        int profiles = LanFirewallRules.RuleProfiles,
        string? serviceName = null,
        string? localAddresses = "*",
        string? remoteAddresses = "*",
        string? interfaceTypes = "All") =>
        new(enabled, direction, action, protocol, localPorts, applicationName, profiles,
            serviceName, localAddresses, remoteAddresses, interfaceTypes);

    private static LanFirewallSnapshot FirewallSnapshot(params LanFirewallRuleInfo[] rules) =>
        new(true, LanFirewallRules.DefaultInboundBlock, LanFirewallRules.ProfilePublic,
            rules, BlockAllInboundTraffic: false);

    private static LanFirewallStatus EvaluateFirewall(
        string? bfvPath,
        params LanFirewallRuleInfo[] rules) =>
        LanFirewallRules.Evaluate(FirewallSnapshot(rules), bfvPath, LanWire.GamePort).Status;

    private static Task LanFirewallRuleEvaluation()
    {
        const string bfvPath = @"C:\Games\Battlefield V\bfv.exe";
        Check(EvaluateFirewall(bfvPath) == LanFirewallStatus.LikelyBlocked,
            "no firewall allow rule must be reported as likely blocked");
        Check(LanFirewallRules.Evaluate(
                  new LanFirewallSnapshot(false, LanFirewallRules.DefaultInboundBlock,
                      LanFirewallRules.ProfilePublic, Array.Empty<LanFirewallRuleInfo>()),
                  bfvPath, LanWire.GamePort).Status == LanFirewallStatus.FirewallOff,
            "disabled firewall must be reported as firewall off");
        Check(EvaluateFirewall(bfvPath, FirewallRule()) == LanFirewallStatus.Allowed,
            "matching bfv.exe UDP 25200 allow rule must be allowed");
        Check(EvaluateFirewall(bfvPath, FirewallRule(profiles: LanFirewallRules.ProfilePrivate)) ==
              LanFirewallStatus.LikelyBlocked,
            "a private-only rule must not cover a public network");
        Check(EvaluateFirewall(bfvPath, FirewallRule(applicationName: @"C:\Other\bfv.exe")) ==
              LanFirewallStatus.LikelyBlocked,
            "an allow rule for another executable must not cover bfv.exe");
        Check(EvaluateFirewall(bfvPath, FirewallRule(applicationName: null)) == LanFirewallStatus.Allowed,
            "an any-program allow rule must cover bfv.exe");
        Check(EvaluateFirewall(bfvPath, FirewallRule(localPorts: "25000-25300")) ==
              LanFirewallStatus.Allowed,
            "a matching UDP port range must be allowed");
        Check(EvaluateFirewall(bfvPath, FirewallRule(localPorts: "25000-25099")) ==
              LanFirewallStatus.LikelyBlocked,
            "a non-matching UDP port range must be reported as likely blocked");
        Check(EvaluateFirewall(bfvPath, FirewallRule(protocol: LanFirewallRules.ProtocolTcp)) ==
              LanFirewallStatus.LikelyBlocked,
            "a TCP-only rule must not cover UDP");
        Check(EvaluateFirewall(bfvPath, FirewallRule(protocol: LanFirewallRules.ProtocolAny)) ==
              LanFirewallStatus.Allowed,
            "an any-protocol wildcard-port rule must cover UDP");
        Check(EvaluateFirewall(bfvPath, FirewallRule(enabled: false)) ==
              LanFirewallStatus.LikelyBlocked,
            "a disabled allow rule must not cover bfv.exe");
        Check(EvaluateFirewall(bfvPath, FirewallRule(action: LanFirewallRules.ActionBlock)) ==
              LanFirewallStatus.LikelyBlocked,
            "a matching block rule must block bfv.exe");
        var blockAndAllow = LanFirewallRules.Evaluate(
            FirewallSnapshot(FirewallRule(), FirewallRule(action: LanFirewallRules.ActionBlock)),
            bfvPath, LanWire.GamePort);
        Check(blockAndAllow.Status == LanFirewallStatus.LikelyBlocked && blockAndAllow.HasBlockRule,
            "a matching block rule must override an allow rule");
        Check(EvaluateFirewall(bfvPath, FirewallRule(serviceName: "SomeService")) ==
              LanFirewallStatus.LikelyBlocked,
            "a service-restricted rule must not cover bfv.exe");
        Check(EvaluateFirewall(bfvPath, FirewallRule(localAddresses: "192.168.1.0/24")) ==
              LanFirewallStatus.LikelyBlocked,
            "an address-scoped rule must not be treated as a conclusive allow");
        Check(LanFirewallRules.Evaluate(
                  new LanFirewallSnapshot(true, LanFirewallRules.DefaultInboundBlock,
                      LanFirewallRules.ProfilePublic, new[] { FirewallRule() }, true),
                  bfvPath, LanWire.GamePort).Status == LanFirewallStatus.LikelyBlocked,
            "block-all-inbound must override a matching allow rule");
        Check(LanFirewallRules.Evaluate(
                  new LanFirewallSnapshot(true, LanFirewallRules.DefaultInboundAllow,
                      LanFirewallRules.ProfilePublic, Array.Empty<LanFirewallRuleInfo>()),
                  bfvPath, LanWire.GamePort).Status == LanFirewallStatus.Allowed,
            "an inbound-allow default must allow the game port");
        Check(LanFirewallRules.Evaluate(
                  new LanFirewallSnapshot(true, LanFirewallRules.DefaultInboundBlock, 0,
                      Array.Empty<LanFirewallRuleInfo>()),
                  bfvPath, LanWire.GamePort).Status == LanFirewallStatus.Unknown,
            "an unknown firewall profile must be reported as unknown");
        Check(LanFirewallRules.IsDesiredGameRule(FirewallRule(), bfvPath) &&
              !LanFirewallRules.IsDesiredGameRule(FirewallRule(localPorts: "45000"), bfvPath),
            "the exact helper rule matcher must reject a different port");
        Check(!LanFirewallRules.IsDesiredGameRule(FirewallRule(applicationName: null), bfvPath),
            "the exact helper rule matcher must reject an any-program rule");

        foreach (var key in new[]
                 {
                     "防火墙可能拦截局域网游戏",
                     "检测到当前网络下没有放行 Battlefield V 的游戏端口。",
                     "允许访问", "打开防火墙设置", "暂不处理",
                     "允许 Battlefield V 通过防火墙", "继续",
                     "防火墙规则已添加", "未能添加防火墙规则"
                 })
        {
            Check(LauncherLocalization.HasSource(key), "English firewall dialog text is missing: " + key);
        }
        return Task.CompletedTask;
    }
}
