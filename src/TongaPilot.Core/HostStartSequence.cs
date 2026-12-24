using System.Text.Json.Nodes;

namespace TongaPilot.Core;

/// <summary>
/// Captures and saves the rules before starting a room. The existing runtime
/// requires server to be sent before serversettings. This sequence cannot
/// guarantee that rules execute before level initialization.
/// </summary>
public static class HostStartSequence
{
    public static async Task<HostStartResult> RunAsync(
        HostSettings host,
        ServerSettingsProfile rules,
        Action<ServerSettingsProfile> saveRules,
        Func<ServerSettingsProfile, CancellationToken, Task> applyRules,
        Func<JsonObject, CancellationToken, Task> send,
        Action? beforeServer = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(saveRules);
        ArgumentNullException.ThrowIfNull(applyRules);
        ArgumentNullException.ThrowIfNull(send);

        // Validate and capture both payloads before the first side effect.
        var command = RconCommands.Server(host);
        var prepared = HostSettingsRuleSync.PrepareForHost(host, rules);
        prepared.Normalize();
        cancellationToken.ThrowIfCancellationRequested();
        saveRules(prepared.Clone());
        cancellationToken.ThrowIfCancellationRequested();
        beforeServer?.Invoke();
        cancellationToken.ThrowIfCancellationRequested();
        await send(command, cancellationToken);
        // A completed send cannot be undone. Preserve this outcome even if
        // rule execution, readback or cancellation subsequently fails, so UI
        // code retains the room controls and LAN announcement.
        try
        {
            await applyRules(prepared, cancellationToken);
            return new HostStartResult(null);
        }
        catch (Exception ex)
        {
            return new HostStartResult(ex);
        }
    }
}

public sealed record HostStartResult(Exception? RulesError)
{
    public bool RulesConfirmed => RulesError is null;
}

/// <summary>
/// Readback only confirms the local runtime values. It does not acknowledge
/// unknown console lines, remote client replication or rendered UI locks.
/// </summary>
public sealed class ServerRulesConfirmationException : Exception
{
    public ServerRulesConfirmationException(
        IReadOnlyList<string> missingKeys,
        IReadOnlyList<string> differentKeys)
        : base($"Server rules readback was not confirmed ({missingKeys.Count} missing, {differentKeys.Count} different).")
    {
        MissingKeys = missingKeys.ToArray();
        DifferentKeys = differentKeys.ToArray();
    }

    public IReadOnlyList<string> MissingKeys { get; }
    public IReadOnlyList<string> DifferentKeys { get; }
}
