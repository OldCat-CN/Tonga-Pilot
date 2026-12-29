using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using TongaPilot.Application.Launcher;
using TongaPilot.Core;

namespace TongaPilot.Application.Services;

public enum LanFirewallFlowResult
{
    Continue,
    OpenedSettings,
    Cancelled,
    Failed
}

public enum LanFirewallElevationOutcome
{
    Success,
    Cancelled,
    Failed
}

/// <summary>
/// Read-only Windows Firewall preflight and the opt-in UAC flow used before a
/// LAN room starts broadcasting. The detection itself never requires
/// administrator privileges; only the fixed rule addition runs elevated.
/// </summary>
public static class LanFirewallFlow
{
    public static async Task<LanFirewallFlowResult> EnsureAccessAsync(
        LauncherContext context,
        LanNetworkAdapter adapter,
        Func<LanNetworkAdapter, string?, LanFirewallInspection>? inspect = null,
        Func<string, Task<LanFirewallElevationOutcome>>? elevate = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(adapter);

        inspect ??= LanFirewallInspector.Inspect;
        var bfvPath = ResolveBfvPath(context);
        if (bfvPath is null)
        {
            context.Log.Info("LAN firewall preflight skipped: the BFV executable path is unavailable.");
            return LanFirewallFlowResult.Continue;
        }

        LanFirewallInspection inspection;
        try
        {
            inspection = await Task.Run(() => inspect(adapter, bfvPath)).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            context.Log.Warn("LAN firewall preflight could not inspect Windows Firewall: " +
                             ex.GetType().Name + ".");
            return LanFirewallFlowResult.Continue;
        }

        context.Log.Info($"LAN firewall preflight: status={inspection.Status}, " +
                         $"profile={inspection.NetworkProfile}, port={LanWire.GamePort}.");
        if (inspection.Status != LanFirewallStatus.LikelyBlocked)
            return LanFirewallFlowResult.Continue;

        var profileLabel = inspection.NetworkProfile switch
        {
            LanFirewallNetworkProfile.Public => T("公用网络"),
            LanFirewallNetworkProfile.Private => T("专用网络"),
            LanFirewallNetworkProfile.DomainAuthenticated => T("域网络"),
            _ => T("未知网络")
        };
        var details = new List<UserDialogDetail>
        {
            new(T("游戏程序"), "bfv.exe", Monospace: true),
            new(T("游戏端口"), T("UDP 25200（入站）"), Monospace: true),
            new(T("当前网络"),
                $"{adapter.Name} · {adapter.Address}/{adapter.PrefixLength} · {profileLabel}",
                Monospace: true),
            new(T("检查结果"), T("未检测到允许规则"), T("可能被拦截"), UserMessageKind.Error)
        };
        var choice = await context.Dialogs.ChooseWithDetailsAsync(
            T("防火墙可能拦截局域网游戏"),
            T("检测到当前网络下没有放行 Battlefield V 的游戏端口。"),
            details,
            new[] { T("允许访问"), T("打开防火墙设置"), T("暂不处理") },
            UserMessageKind.Warning).ConfigureAwait(true);

        if (choice == 1)
        {
            await TryOpenFirewallSettingsAsync(context).ConfigureAwait(true);
            return LanFirewallFlowResult.OpenedSettings;
        }

        // "暂不处理" and closing the warning both continue the normal room flow.
        if (choice != 0)
            return LanFirewallFlowResult.Continue;

        var confirmDetails = new List<UserDialogDetail>
        {
            new(T("规则名称"), LanFirewallRules.RuleName, Monospace: true),
            new(T("程序"), bfvPath, Monospace: true),
            new(T("协议 / 端口"), T("UDP 25200（入站）"), Monospace: true),
            new(T("网络配置"), T("专用网络 + 公用网络")),
            new(T("动作"), T("允许"))
        };
        var confirm = await context.Dialogs.ChooseWithDetailsAsync(
            T("允许 Battlefield V 通过防火墙"),
            T("将添加以下 Windows 防火墙入站规则："),
            confirmDetails,
            new[] { T("继续"), T("取消") },
            UserMessageKind.Information).ConfigureAwait(true);
        if (confirm != 0)
        {
            context.Log.Info("LAN firewall rule confirmation was cancelled.");
            return LanFirewallFlowResult.Cancelled;
        }

        elevate ??= path => ApplyRuleElevatedAsync(context, path);
        LanFirewallElevationOutcome outcome;
        try
        {
            outcome = await elevate(bfvPath).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            context.Log.Warn("LAN firewall elevation failed: " + ex.GetType().Name + ".");
            outcome = LanFirewallElevationOutcome.Failed;
        }

        if (outcome == LanFirewallElevationOutcome.Success)
        {
            LanFirewallInspection postInspection;
            try
            {
                postInspection = await Task.Run(() => inspect(adapter, bfvPath)).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                context.Log.Warn("LAN firewall post-check failed: " + ex.GetType().Name + ".");
                postInspection = LanFirewallInspection.Unknown("post-check-failed");
            }

            context.Log.Info($"LAN firewall rule helper completed; post-check status={postInspection.Status}.");
            if (postInspection.Status != LanFirewallStatus.LikelyBlocked)
            {
                var successDetails = new List<UserDialogDetail>
                {
                    new(T("状态"), T("规则已生效"), T("已放行"), UserMessageKind.Success),
                    new(T("程序"), "bfv.exe", Monospace: true),
                    new(T("协议 / 端口"), T("UDP 25200（入站）"), Monospace: true),
                    new(T("网络配置"), T("专用网络 + 公用网络"))
                };
                await context.Dialogs.ChooseWithDetailsAsync(
                    T("防火墙规则已添加"),
                    T("已允许 bfv.exe 接收 UDP 25200 入站连接。"),
                    successDetails,
                    new[] { T("确定") },
                    UserMessageKind.Success).ConfigureAwait(true);
                return LanFirewallFlowResult.Continue;
            }
        }
        else if (outcome == LanFirewallElevationOutcome.Cancelled)
        {
            context.Log.Info("LAN firewall elevation was cancelled.");
        }
        else
        {
            context.Log.Warn("LAN firewall rule could not be applied.");
        }

        var failureDetails = new List<UserDialogDetail>
        {
            new(T("需要放行"), T("bfv.exe · UDP 25200（入站）"), Monospace: true),
            new(T("网络配置"), T("专用网络 + 公用网络"))
        };
        var retry = await context.Dialogs.ChooseWithDetailsAsync(
            T("未能添加防火墙规则"),
            T("管理员权限请求被取消，或系统策略不允许修改防火墙规则。"),
            failureDetails,
            new[] { T("打开防火墙设置"), T("关闭") },
            UserMessageKind.Error).ConfigureAwait(true);
        if (retry == 0)
        {
            await TryOpenFirewallSettingsAsync(context).ConfigureAwait(true);
            return LanFirewallFlowResult.OpenedSettings;
        }

        context.Log.Info("LAN firewall rule was not added; room creation stopped.");
        return outcome == LanFirewallElevationOutcome.Cancelled
            ? LanFirewallFlowResult.Cancelled
            : LanFirewallFlowResult.Failed;
    }

    private static string? ResolveBfvPath(LauncherContext context)
    {
        var normalized = BfvLocator.NormalizeGamePath(context.Settings.BfvPath);
        if (normalized is not null)
            return normalized;

        foreach (var running in BfvLocator.FindAllRunning())
        {
            normalized = BfvLocator.NormalizeGamePath(running.Path);
            if (normalized is not null)
                return normalized;
        }

        return null;
    }

    private static async Task TryOpenFirewallSettingsAsync(LauncherContext context)
    {
        try
        {
            await context.Dialogs.OpenPathAsync("firewall.cpl").ConfigureAwait(true);
            context.Log.Info("Opened Windows Firewall settings from the LAN preflight.");
        }
        catch (Exception ex)
        {
            context.Log.Warn("Could not open Windows Firewall settings: " + ex.GetType().Name + ".");
        }
    }

    private static async Task<LanFirewallElevationOutcome> ApplyRuleElevatedAsync(
        LauncherContext context,
        string bfvPath)
    {
        var executable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable))
        {
            context.Log.Warn("Could not locate the launcher executable for LAN firewall elevation.");
            return LanFirewallElevationOutcome.Failed;
        }

        var encodedPath = Convert.ToBase64String(Encoding.UTF8.GetBytes(bfvPath));
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = true,
            Verb = "runas",
            Arguments = LanFirewallRules.ApplyRuleArgument + " " + encodedPath
        };

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
                return LanFirewallElevationOutcome.Failed;
            await process.WaitForExitAsync(context.Lifetime).ConfigureAwait(true);
            if (process.ExitCode == 0)
                return LanFirewallElevationOutcome.Success;

            context.Log.Warn($"The LAN firewall helper exited with code {process.ExitCode}.");
            return LanFirewallElevationOutcome.Failed;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return LanFirewallElevationOutcome.Cancelled;
        }
        catch (OperationCanceledException)
        {
            return LanFirewallElevationOutcome.Failed;
        }
        catch (Exception ex)
        {
            context.Log.Warn("Could not start the elevated LAN firewall helper: " +
                             ex.GetType().Name + ".");
            return LanFirewallElevationOutcome.Failed;
        }
    }

    private static string T(string source) => LauncherLocalization.T(source);
}
