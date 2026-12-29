using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace TongaPilot.Core;

public enum LanFirewallApplyStatus
{
    Added,
    AlreadyPresent,
    InvalidPath,
    AccessDenied,
    Failed
}

public sealed record LanFirewallApplyResult(LanFirewallApplyStatus Status, string? Detail = null);

/// <summary>
/// Windows-only, read-only firewall preflight and the fixed elevated rule
/// writer. The evaluator itself lives in <see cref="LanFirewallRules"/> and is
/// covered by offline tests; this class contains only the OS bridge.
/// </summary>
public static class LanFirewallInspector
{
    // networkCategory values returned by MSFT_NetConnectionProfile.
    private const int NetworkCategoryPublic = 0;
    private const int NetworkCategoryPrivate = 1;
    private const int NetworkCategoryDomain = 2;

    public static LanFirewallInspection Inspect(LanNetworkAdapter adapter, string? bfvPath)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        try
        {
            if (!TryGetNetworkProfile(adapter, out var profile))
                return LanFirewallInspection.Unknown("network-profile-unavailable");

            var profileBit = profile switch
            {
                LanFirewallNetworkProfile.Public => LanFirewallRules.ProfilePublic,
                LanFirewallNetworkProfile.Private => LanFirewallRules.ProfilePrivate,
                LanFirewallNetworkProfile.DomainAuthenticated => LanFirewallRules.ProfileDomain,
                _ => 0
            };
            if (profileBit == 0)
                return LanFirewallInspection.Unknown("network-profile-unknown");

            var policy = CreateComObject("HNetCfg.FwPolicy2");
            var enabled = Convert.ToBoolean(
                GetComProperty(policy, "FirewallEnabled", profileBit), CultureInfo.InvariantCulture);
            if (!enabled)
                return new LanFirewallInspection(LanFirewallStatus.FirewallOff, profile, false, false, false);

            var defaultInbound = Convert.ToInt32(
                GetComProperty(policy, "DefaultInboundAction", profileBit), CultureInfo.InvariantCulture);
            var blockAll = ReadBlockAllInbound(policy, profileBit);
            var rules = ReadRules(policy);
            var evaluation = LanFirewallRules.Evaluate(
                new LanFirewallSnapshot(enabled, defaultInbound, profileBit, rules, blockAll),
                bfvPath,
                LanWire.GamePort);
            return new LanFirewallInspection(
                evaluation.Status,
                profile,
                enabled,
                evaluation.HasAllowRule,
                evaluation.HasBlockRule);
        }
        catch (Exception ex)
        {
            return LanFirewallInspection.Unknown(ex.GetType().Name);
        }
    }

    public static bool IsCurrentProcessElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Adds exactly the Battlefield V LAN game rule. The caller must already be
    /// elevated; the helper never accepts arbitrary ports or programs.
    /// </summary>
    public static LanFirewallApplyResult TryApplyGameRule(string bfvPath)
    {
        var normalized = BfvLocator.NormalizeGamePath(bfvPath);
        if (normalized is null ||
            !string.Equals(Path.GetFileName(normalized), "bfv.exe", StringComparison.OrdinalIgnoreCase))
        {
            return new LanFirewallApplyResult(LanFirewallApplyStatus.InvalidPath,
                "A valid bfv.exe path is required.");
        }

        if (!IsCurrentProcessElevated())
            return new LanFirewallApplyResult(LanFirewallApplyStatus.AccessDenied,
                "Administrator privileges are required.");

        try
        {
            var policy = CreateComObject("HNetCfg.FwPolicy2");
            var rules = GetComProperty(policy, "Rules") ??
                        throw new InvalidOperationException("Firewall rules are unavailable.");
            var removeNamedRule = false;
            foreach (var ruleObject in (IEnumerable)rules)
            {
                if (ruleObject is null)
                    continue;
                var name = Convert.ToString(GetComProperty(ruleObject, "Name"), CultureInfo.InvariantCulture);
                if (!string.Equals(name, LanFirewallRules.RuleName, StringComparison.Ordinal))
                    continue;
                if (LanFirewallRules.IsDesiredGameRule(ReadRule(ruleObject), normalized))
                    return new LanFirewallApplyResult(LanFirewallApplyStatus.AlreadyPresent);
                removeNamedRule = true;
            }

            if (removeNamedRule)
                InvokeComMethod(rules, "Remove", LanFirewallRules.RuleName);

            var rule = CreateComObject("HNetCfg.FwRule");
            SetComProperty(rule, "Name", LanFirewallRules.RuleName);
            SetComProperty(rule, "Description", LanFirewallRules.RuleDescription);
            SetComProperty(rule, "ApplicationName", normalized);
            SetComProperty(rule, "ServiceName", string.Empty);
            SetComProperty(rule, "Protocol", LanFirewallRules.ProtocolUdp);
            SetComProperty(rule, "LocalPorts", LanWire.GamePort.ToString(CultureInfo.InvariantCulture));
            SetComProperty(rule, "RemotePorts", "*");
            SetComProperty(rule, "LocalAddresses", "*");
            SetComProperty(rule, "RemoteAddresses", "*");
            SetComProperty(rule, "Direction", LanFirewallRules.DirectionInbound);
            SetComProperty(rule, "Action", LanFirewallRules.ActionAllow);
            SetComProperty(rule, "Profiles", LanFirewallRules.RuleProfiles);
            SetComProperty(rule, "InterfaceTypes", "All");
            SetComProperty(rule, "Enabled", true);
            InvokeComMethod(rules, "Add", rule);
            return new LanFirewallApplyResult(LanFirewallApplyStatus.Added);
        }
        catch (UnauthorizedAccessException ex)
        {
            return new LanFirewallApplyResult(LanFirewallApplyStatus.AccessDenied, ex.Message);
        }
        catch (COMException ex) when (ex.HResult == unchecked((int)0x80070005))
        {
            return new LanFirewallApplyResult(LanFirewallApplyStatus.AccessDenied, ex.Message);
        }
        catch (Exception ex)
        {
            return new LanFirewallApplyResult(LanFirewallApplyStatus.Failed, ex.Message);
        }
    }

    private static bool TryGetNetworkProfile(
        LanNetworkAdapter adapter,
        out LanFirewallNetworkProfile profile)
    {
        profile = LanFirewallNetworkProfile.Unknown;
        dynamic locator = CreateComObject("WbemScripting.SWbemLocator");
        dynamic service = locator.ConnectServer(".", "root/StandardCimv2");
        dynamic query = service.ExecQuery(
            "SELECT InterfaceIndex, InstanceID, NetworkCategory FROM MSFT_NetConnectionProfile");
        foreach (dynamic item in query)
        {
            dynamic properties = item.Properties_;
            string indexText = Convert.ToString(properties.Item("InterfaceIndex").Value, CultureInfo.InvariantCulture) ?? string.Empty;
            string idText = Convert.ToString(properties.Item("InstanceID").Value, CultureInfo.InvariantCulture) ?? string.Empty;
            var indexMatches = int.TryParse(indexText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) &&
                               index == adapter.InterfaceIndex;
            var idMatches = !string.IsNullOrWhiteSpace(adapter.InterfaceId) &&
                            !string.IsNullOrWhiteSpace(idText) &&
                            string.Equals(idText.Trim(), adapter.InterfaceId.Trim(), StringComparison.OrdinalIgnoreCase);
            if (!indexMatches && !idMatches)
                continue;

            string categoryText = Convert.ToString(properties.Item("NetworkCategory").Value, CultureInfo.InvariantCulture) ?? string.Empty;
            if (!int.TryParse(categoryText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var category))
                return false;
            profile = category switch
            {
                NetworkCategoryPublic => LanFirewallNetworkProfile.Public,
                NetworkCategoryPrivate => LanFirewallNetworkProfile.Private,
                NetworkCategoryDomain => LanFirewallNetworkProfile.DomainAuthenticated,
                _ => LanFirewallNetworkProfile.Unknown
            };
            return profile != LanFirewallNetworkProfile.Unknown;
        }

        return false;
    }

    private static IReadOnlyList<LanFirewallRuleInfo> ReadRules(object policy)
    {
        if (GetComProperty(policy, "Rules") is not IEnumerable rules)
            throw new InvalidOperationException("Firewall rules are unavailable.");

        var result = new List<LanFirewallRuleInfo>();
        foreach (var ruleObject in rules)
        {
            if (ruleObject is not null)
                result.Add(ReadRule(ruleObject));
        }
        return result;
    }

    private static LanFirewallRuleInfo ReadRule(object rule) => new(
        Convert.ToBoolean(GetComProperty(rule, "Enabled"), CultureInfo.InvariantCulture),
        Convert.ToInt32(GetComProperty(rule, "Direction"), CultureInfo.InvariantCulture),
        Convert.ToInt32(GetComProperty(rule, "Action"), CultureInfo.InvariantCulture),
        Convert.ToInt32(GetComProperty(rule, "Protocol"), CultureInfo.InvariantCulture),
        Convert.ToString(GetComProperty(rule, "LocalPorts"), CultureInfo.InvariantCulture),
        Convert.ToString(GetComProperty(rule, "ApplicationName"), CultureInfo.InvariantCulture),
        Convert.ToInt32(GetComProperty(rule, "Profiles"), CultureInfo.InvariantCulture),
        Convert.ToString(GetComProperty(rule, "ServiceName"), CultureInfo.InvariantCulture),
        Convert.ToString(GetComProperty(rule, "LocalAddresses"), CultureInfo.InvariantCulture),
        Convert.ToString(GetComProperty(rule, "RemoteAddresses"), CultureInfo.InvariantCulture),
        Convert.ToString(GetComProperty(rule, "InterfaceTypes"), CultureInfo.InvariantCulture));

    private static bool ReadBlockAllInbound(object policy, int profileBit)
    {
        try
        {
            return Convert.ToBoolean(
                GetComProperty(policy, "BlockAllInboundTraffic", profileBit), CultureInfo.InvariantCulture);
        }
        catch
        {
            return false;
        }
    }

    private static object CreateComObject(string programId)
    {
        var type = Type.GetTypeFromProgID(programId) ??
                   throw new InvalidOperationException("COM type is unavailable: " + programId);
        return Activator.CreateInstance(type) ??
               throw new InvalidOperationException("COM object could not be created: " + programId);
    }

    private static object? GetComProperty(object target, string name, params object[] args) =>
        target.GetType().InvokeMember(name, BindingFlags.GetProperty, null, target,
            args.Length == 0 ? null : args);

    private static void SetComProperty(object target, string name, object value) =>
        target.GetType().InvokeMember(name, BindingFlags.SetProperty, null, target, new[] { value });

    private static object? InvokeComMethod(object target, string name, params object[] args) =>
        target.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, target, args);
}
