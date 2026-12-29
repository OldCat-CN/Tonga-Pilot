using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace TongaPilot.Core;

/// <summary>
/// Outcome of the read-only Windows Firewall preflight for a LAN host.
/// </summary>
public enum LanFirewallStatus
{
    Allowed,
    LikelyBlocked,
    FirewallOff,
    Unknown
}

/// <summary>
/// Windows network category reported for the selected LAN adapter.
/// </summary>
public enum LanFirewallNetworkProfile
{
    Unknown,
    Public,
    Private,
    DomainAuthenticated
}

/// <summary>
/// The subset of a Windows Firewall rule that decides whether an inbound
/// UDP game rule covers bfv.exe on the selected network profile.
/// </summary>
public sealed record LanFirewallRuleInfo(
    bool Enabled,
    int Direction,
    int Action,
    int Protocol,
    string? LocalPorts,
    string? ApplicationName,
    int Profiles,
    string? ServiceName = null,
    string? LocalAddresses = null,
    string? RemoteAddresses = null,
    string? InterfaceTypes = null);

public sealed record LanFirewallSnapshot(
    bool FirewallEnabled,
    int DefaultInboundAction,
    int ProfileBit,
    IReadOnlyList<LanFirewallRuleInfo> Rules,
    bool BlockAllInboundTraffic = false);

public sealed record LanFirewallEvaluation(
    LanFirewallStatus Status,
    bool HasAllowRule,
    bool HasBlockRule);

public sealed record LanFirewallInspection(
    LanFirewallStatus Status,
    LanFirewallNetworkProfile NetworkProfile,
    bool FirewallEnabled,
    bool HasAllowRule,
    bool HasBlockRule,
    string? FailureReason = null)
{
    public static LanFirewallInspection Unknown(string? failureReason = null) =>
        new(LanFirewallStatus.Unknown, LanFirewallNetworkProfile.Unknown, false, false, false, failureReason);
}

/// <summary>
/// Pure Windows Firewall rule evaluation shared by the read-only preflight
/// and the elevated rule helper. All values mirror the NET_FW_* constants
/// exposed by INetFwPolicy2 so the same logic can be tested offline.
/// </summary>
public static class LanFirewallRules
{
    public const int DirectionInbound = 1;
    public const int ActionBlock = 0;
    public const int ActionAllow = 1;
    public const int ProtocolTcp = 6;
    public const int ProtocolUdp = 17;
    public const int ProtocolAny = 256;
    public const int DefaultInboundBlock = 0;
    public const int DefaultInboundAllow = 1;
    public const int ProfileDomain = 1;
    public const int ProfilePrivate = 2;
    public const int ProfilePublic = 4;
    public const int ProfileAll = 0x7FFFFFFF;
    public const int RuleProfiles = ProfilePrivate | ProfilePublic;
    public const string RuleName = "Tonga-Pilot · Battlefield V LAN (UDP 25200)";
    public const string RuleDescription =
        "Allows Battlefield V LAN hosting on inbound UDP 25200 (managed by Tonga-Pilot).";
    public const string ApplyRuleArgument = "--apply-lan-firewall-rule";

    public static LanFirewallEvaluation Evaluate(LanFirewallSnapshot snapshot, string? bfvPath, int port)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!snapshot.FirewallEnabled)
            return new LanFirewallEvaluation(LanFirewallStatus.FirewallOff, false, false);

        var profile = snapshot.ProfileBit & (ProfileDomain | ProfilePrivate | ProfilePublic);
        if (profile == 0 || (snapshot.ProfileBit & ~(ProfileDomain | ProfilePrivate | ProfilePublic)) != 0)
            return new LanFirewallEvaluation(LanFirewallStatus.Unknown, false, false);

        if (snapshot.BlockAllInboundTraffic)
            return new LanFirewallEvaluation(LanFirewallStatus.LikelyBlocked, false, false);

        var rules = snapshot.Rules ?? Array.Empty<LanFirewallRuleInfo>();
        var hasBlockRule = rules.Any(rule => Matches(rule, ActionBlock, profile, bfvPath, port));
        var hasAllowRule = rules.Any(rule => Matches(rule, ActionAllow, profile, bfvPath, port));

        if (hasBlockRule)
            return new LanFirewallEvaluation(LanFirewallStatus.LikelyBlocked, hasAllowRule, true);

        if (snapshot.DefaultInboundAction == DefaultInboundAllow)
            return new LanFirewallEvaluation(LanFirewallStatus.Allowed, hasAllowRule, false);

        if (snapshot.DefaultInboundAction != DefaultInboundBlock)
            return new LanFirewallEvaluation(LanFirewallStatus.Unknown, hasAllowRule, false);

        return hasAllowRule
            ? new LanFirewallEvaluation(LanFirewallStatus.Allowed, true, false)
            : new LanFirewallEvaluation(LanFirewallStatus.LikelyBlocked, false, false);
    }

    /// <summary>
    /// Whether an existing rule is exactly the rule written by the elevated
    /// helper. Used to avoid replacing an identical rule on repeated clicks.
    /// </summary>
    public static bool IsDesiredGameRule(LanFirewallRuleInfo rule, string bfvPath)
    {
        if (rule is null)
            return false;

        return rule.Enabled &&
               rule.Direction == DirectionInbound &&
               rule.Action == ActionAllow &&
               rule.Protocol == ProtocolUdp &&
               PortsContain(rule.LocalPorts, LanWire.GamePort) &&
               !IsWildcardPath(rule.ApplicationName) &&
               PathEquals(rule.ApplicationName, bfvPath) &&
               (rule.Profiles & RuleProfiles) == RuleProfiles &&
               string.IsNullOrWhiteSpace(rule.ServiceName) &&
               IsWildcardAddress(rule.LocalAddresses) &&
               IsWildcardAddress(rule.RemoteAddresses) &&
               IsInterfaceWildcard(rule.InterfaceTypes);
    }

    private static bool Matches(
        LanFirewallRuleInfo rule,
        int action,
        int profileBit,
        string? bfvPath,
        int port)
    {
        if (!rule.Enabled || rule.Direction != DirectionInbound || rule.Action != action)
            return false;
        if ((rule.Profiles & profileBit) == 0)
            return false;
        if (rule.Protocol != ProtocolUdp && rule.Protocol != ProtocolAny)
            return false;
        if (!PortsContain(rule.LocalPorts, port))
            return false;
        if (!ApplicationMatches(rule.ApplicationName, bfvPath))
            return false;
        if (!string.IsNullOrWhiteSpace(rule.ServiceName))
            return false;
        // Scoped addresses or interface types cannot be proven to include the
        // selected adapter. Treat such a rule as not conclusive instead of
        // suppressing a warning that may be real.
        if (!IsWildcardAddress(rule.LocalAddresses) || !IsWildcardAddress(rule.RemoteAddresses))
            return false;
        if (!IsInterfaceWildcard(rule.InterfaceTypes))
            return false;
        return true;
    }

    private static bool PortsContain(string? ports, int port)
    {
        if (string.IsNullOrWhiteSpace(ports))
            return true;

        foreach (var raw in ports.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var token = raw.Trim();
            if (token.Length == 0)
                continue;
            if (token == "*" || token.Equals("Any", StringComparison.OrdinalIgnoreCase))
                return true;

            var separator = token.IndexOf('-');
            if (separator > 0)
            {
                if (int.TryParse(token[..separator].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var low) &&
                    int.TryParse(token[(separator + 1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var high) &&
                    port >= low && port <= high)
                {
                    return true;
                }
            }
            else if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var value) &&
                     value == port)
            {
                return true;
            }
        }

        return false;
    }

    private static bool ApplicationMatches(string? ruleApplication, string? bfvPath)
    {
        if (IsWildcardPath(ruleApplication))
            return true;
        if (string.IsNullOrWhiteSpace(bfvPath))
            return false;
        return PathEquals(ruleApplication, bfvPath);
    }

    private static bool IsWildcardPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return true;
        var trimmed = value.Trim();
        return trimmed == "*" || trimmed.Equals("Any", StringComparison.OrdinalIgnoreCase);
    }

    private static bool PathEquals(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;
        return string.Equals(NormalizePath(left), NormalizePath(right), StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizePath(string value)
    {
        var trimmed = value.Trim().Trim('"');
        try
        {
            return Path.GetFullPath(trimmed);
        }
        catch
        {
            return trimmed;
        }
    }

    private static bool IsWildcardAddress(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return true;
        var trimmed = value.Trim();
        return trimmed == "*" || trimmed.Equals("Any", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsInterfaceWildcard(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return true;
        var trimmed = value.Trim();
        return trimmed == "*" ||
               trimmed.Equals("All", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("Any", StringComparison.OrdinalIgnoreCase);
    }
}
