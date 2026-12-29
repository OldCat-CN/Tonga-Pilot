using System.Text;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Privileged headless helper dispatched before WinUI/WinRT initialization.
/// It validates a base64-encoded bfv.exe path and writes only the fixed
/// Battlefield V LAN inbound UDP 25200 rule, then exits.
/// </summary>
internal static class LanFirewallApplyHost
{
    public static bool TryGetEncodedPath(string[] args, out string encodedPath)
    {
        encodedPath = string.Empty;
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (!string.Equals(args[i], LanFirewallRules.ApplyRuleArgument, StringComparison.OrdinalIgnoreCase))
                continue;
            var value = args[i + 1]?.Trim();
            if (string.IsNullOrWhiteSpace(value))
                return false;
            encodedPath = value;
            return true;
        }
        return false;
    }

    public static int Run(string encodedPath)
    {
        string bfvPath;
        try
        {
            bfvPath = Encoding.UTF8.GetString(Convert.FromBase64String(encodedPath));
        }
        catch
        {
            return 2;
        }

        LanFirewallApplyResult result;
        try
        {
            result = LanFirewallInspector.TryApplyGameRule(bfvPath);
        }
        catch
        {
            return 4;
        }

        try
        {
            var log = new LauncherLog(AppPaths.Default.LauncherLogPath);
            log.Info($"LAN firewall rule helper completed: {result.Status}.");
        }
        catch
        {
            // Logging is best-effort in the elevated helper.
        }

        return result.Status switch
        {
            LanFirewallApplyStatus.Added or LanFirewallApplyStatus.AlreadyPresent => 0,
            LanFirewallApplyStatus.InvalidPath => 2,
            LanFirewallApplyStatus.AccessDenied => 3,
            _ => 4
        };
    }
}
