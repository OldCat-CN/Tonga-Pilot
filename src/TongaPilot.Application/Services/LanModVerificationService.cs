using TongaPilot.Core;

namespace TongaPilot.Application.Services;

public enum LanModCheckStatus
{
    Compatible,
    Incompatible,
    LocalUnknown,
    HostUnavailable,
    HostUnsupported,
    Failed
}

public sealed record LanModCheckResult(
    LanModCheckStatus Status,
    ModManifestComparison? Comparison,
    ModOrderPolicy Policy,
    string? Error = null)
{
    public bool IsCompatible => Status == LanModCheckStatus.Compatible;
}

public enum LanModJoinCheckStatus
{
    Accepted,
    Rejected,
    Incompatible,
    LocalUnknown,
    HostUnavailable,
    HostUnsupported,
    Failed,
    Canceled
}

public sealed record LanModJoinCheckResult(
    LanModJoinCheckStatus Status,
    LanModCheckResult Check);

/// <summary>
/// Application-level LAN MOD consistency flow. The host endpoint is a
/// headless directory service; this service only performs the member-side
/// fetch, comparison and optional host re-check before the existing join.
/// </summary>
public sealed class LanModVerificationService
{
    private readonly ModLaunchSession _launch;

    public LanModVerificationService(ModLaunchSession launch)
    {
        _launch = launch ?? throw new ArgumentNullException(nameof(launch));
    }

    public Task<LanModCheckResult> CheckAsync(
        LanNetworkAdapter adapter,
        LanRoom room,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        ArgumentNullException.ThrowIfNull(room);
        return Task.Run(() => CheckCore(adapter, room, cancellationToken), cancellationToken);
    }

    public Task<LanModJoinCheckResult> VerifyJoinAsync(
        LanNetworkAdapter adapter,
        LanRoom room,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        ArgumentNullException.ThrowIfNull(room);
        return Task.Run(() => VerifyJoinCore(adapter, room, cancellationToken), cancellationToken);
    }

    private LanModCheckResult CheckCore(
        LanNetworkAdapter adapter,
        LanRoom room,
        CancellationToken cancellationToken)
    {
        if (!_launch.IsKnown || _launch.Current is null)
        {
            return new LanModCheckResult(
                LanModCheckStatus.LocalUnknown,
                null,
                LanModWire.DefaultPolicy);
        }

        try
        {
            using var client = new LanModExchangeClient(adapter, room.Host, room.Id);
            var host = client.RequestManifest(cancellationToken);
            return BuildCheck(host, _launch.Current);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new LanModCheckResult(
                LanModCheckStatus.Failed,
                null,
                LanModWire.DefaultPolicy,
                ex.Message);
        }
    }

    private LanModJoinCheckResult VerifyJoinCore(
        LanNetworkAdapter adapter,
        LanRoom room,
        CancellationToken cancellationToken)
    {
        if (!_launch.IsKnown || _launch.Current is null)
        {
            return new LanModJoinCheckResult(
                LanModJoinCheckStatus.LocalUnknown,
                new LanModCheckResult(LanModCheckStatus.LocalUnknown, null, LanModWire.DefaultPolicy));
        }

        try
        {
            using var client = new LanModExchangeClient(adapter, room.Host, room.Id);
            var host = client.RequestManifest(cancellationToken);
            var check = BuildCheck(host, _launch.Current);
            if (!check.IsCompatible)
            {
                return new LanModJoinCheckResult(
                    check.Status switch
                    {
                        LanModCheckStatus.Incompatible => LanModJoinCheckStatus.Incompatible,
                        LanModCheckStatus.LocalUnknown => LanModJoinCheckStatus.LocalUnknown,
                        LanModCheckStatus.HostUnavailable => LanModJoinCheckStatus.HostUnavailable,
                        LanModCheckStatus.HostUnsupported => LanModJoinCheckStatus.HostUnsupported,
                        _ => LanModJoinCheckStatus.Failed
                    },
                    check);
            }

            var join = client.RequestJoin(_launch.Current, host.Policy, cancellationToken);
            var status = join.Status switch
            {
                LanModJoinStatus.Accepted => LanModJoinCheckStatus.Accepted,
                LanModJoinStatus.Rejected => LanModJoinCheckStatus.Rejected,
                LanModJoinStatus.Unavailable => LanModJoinCheckStatus.HostUnavailable,
                LanModJoinStatus.Unsupported => LanModJoinCheckStatus.HostUnsupported,
                LanModJoinStatus.Canceled => LanModJoinCheckStatus.Canceled,
                _ => LanModJoinCheckStatus.Failed
            };
            if (status == LanModJoinCheckStatus.Rejected)
            {
                return new LanModJoinCheckResult(
                    status,
                    new LanModCheckResult(check.Status, check.Comparison, check.Policy, "房主拒绝了本次加入核对。"));
            }

            return new LanModJoinCheckResult(status, check);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new LanModJoinCheckResult(
                LanModJoinCheckStatus.Canceled,
                new LanModCheckResult(LanModCheckStatus.Failed, null, LanModWire.DefaultPolicy));
        }
        catch (Exception ex)
        {
            return new LanModJoinCheckResult(
                LanModJoinCheckStatus.Failed,
                new LanModCheckResult(LanModCheckStatus.Failed, null, LanModWire.DefaultPolicy, ex.Message));
        }
    }

    private static LanModCheckResult BuildCheck(LanModManifestResult host, ModManifest local)
    {
        return host.Status switch
        {
            LanModManifestStatus.Manifest when host.Manifest is not null => BuildComparison(host.Manifest, local, host.Policy),
            LanModManifestStatus.Unavailable => new LanModCheckResult(
                LanModCheckStatus.HostUnavailable, null, host.Policy, host.Error),
            LanModManifestStatus.Unsupported => new LanModCheckResult(
                LanModCheckStatus.HostUnsupported, null, host.Policy, host.Error),
            LanModManifestStatus.Canceled => new LanModCheckResult(
                LanModCheckStatus.Failed, null, host.Policy, host.Error),
            _ => new LanModCheckResult(
                LanModCheckStatus.Failed, null, host.Policy, host.Error)
        };
    }

    private static LanModCheckResult BuildComparison(
        ModManifest host,
        ModManifest local,
        ModOrderPolicy policy)
    {
        var comparison = ModManifestComparer.Compare(host, local, policy);
        return new LanModCheckResult(
            comparison.IsMatch ? LanModCheckStatus.Compatible : LanModCheckStatus.Incompatible,
            comparison,
            policy);
    }
}
