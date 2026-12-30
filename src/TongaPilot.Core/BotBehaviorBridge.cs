using System.Diagnostics;
using System.Text;

namespace TongaPilot.Core;

public sealed class BotBehaviorSnapshot
{
    private readonly Dictionary<string, string> _values;
    public BotBehaviorSnapshot(Dictionary<string, string> values) => _values = values;
    public string Value(string scope, string key) => _values[(scope == "all" ? "global" : scope) + "." + key];
    public bool HasDifferentTeams(string key) => Value("team1", key) != Value("all", key) || Value("team2", key) != Value("all", key);
    public bool TeamsDiffer(string key) =>
        !BotBehaviorCatalog.Get(key).ValuesEquivalent(Value("team1", key), Value("team2", key));
}

public sealed record BotControlBot(int Id, int TeamId, string Name);
public sealed record BotControlRemoval(int Removed, int Team1Removed, int Team2Removed);

public sealed class BotCountRemovalUnsupportedException(string plugin)
    : InvalidOperationException($"The installed Bot plugin lacks counted removal: {plugin}") { }

/// <summary>Local-only bridge to an explicitly selected, loaded plugin instance.</summary>
public sealed class BotBehaviorBridge
{
    public const string RequestFile = "tpv-request.txt";
    public const string ResponseFile = "tpv-response.txt";
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(6);
    private readonly string _data;
    private readonly TimeSpan _timeout;

    public BotBehaviorBridge(string instanceDirectory, TimeSpan? timeout = null)
    {
        _data = Path.Combine(Path.GetFullPath(instanceDirectory), "plugins", "Tonga-Bots", "data");
        _timeout = timeout ?? DefaultTimeout;
    }

    public async Task<IReadOnlyList<BotControlBot>> ListBotsAsync(CancellationToken cancellationToken = default)
    {
        var lines = await ExchangeCommandAsync("list\n", cancellationToken).ConfigureAwait(false);
        var bots = new List<BotControlBot>(lines.Length);
        foreach (var line in lines)
        {
            var parts = line.Split('|');
            if (parts.Length != 4 || parts[0] != "bot" ||
                !int.TryParse(parts[1], out var id) || id < 0 ||
                !int.TryParse(parts[2], out var team) || team is < 1 or > 64 ||
                parts[3].Length % 2 != 0 || parts[3].Any(c => !Uri.IsHexDigit(c)))
                throw new InvalidDataException("The Bot plugin returned an invalid bot list.");
            string name;
            try { name = Encoding.UTF8.GetString(Convert.FromHexString(parts[3])); }
            catch (FormatException) { throw new InvalidDataException("The Bot plugin returned an invalid bot name."); }
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidDataException("The Bot plugin returned an empty bot name.");
            bots.Add(new BotControlBot(id, team, name));
        }
        return bots;
    }

    public async Task<int> AddBotsAsync(int count, int team, CancellationToken cancellationToken = default)
    {
        if (count is < 1 or > 32 || team is < 0 or > 2)
            throw new ArgumentOutOfRangeException(nameof(count), "Bot additions must be 1–32 on team 0, 1, or 2.");
        var lines = await ExchangeCommandAsync($"add {count} {team}\n", cancellationToken).ConfigureAwait(false);
        if (lines.Length != 1 || !lines[0].StartsWith("added=", StringComparison.Ordinal) ||
            !int.TryParse(lines[0].AsSpan("added=".Length), out var added) || added < 0 || added > count)
            throw new InvalidDataException("The Bot plugin returned an invalid add result.");
        return added;
    }

    public async Task RemoveBotAsync(int botId, CancellationToken cancellationToken = default)
    {
        if (botId < 0)
            throw new ArgumentOutOfRangeException(nameof(botId));
        var lines = await ExchangeCommandAsync($"remove {botId}\n", cancellationToken).ConfigureAwait(false);
        if (lines.Length != 1 || lines[0] != "removed=1")
            throw new InvalidOperationException("The selected Bot is no longer available in the running plugin.");
    }

    public async Task<BotControlRemoval> RemoveBotsAsync(int count, int team, CancellationToken cancellationToken = default)
    {
        if (count is < 1 or > 32)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (team is < 0 or > 2)
            throw new ArgumentOutOfRangeException(nameof(team));
        var plugin = Path.GetDirectoryName(_data)!;
        if (File.Exists(Path.Combine(plugin, "Server", "LauncherBridge.lua")) &&
            !BotPluginInstaller.SupportsCountRemoval(plugin))
            throw new BotCountRemovalUnsupportedException(plugin);
        var lines = await ExchangeCommandAsync($"remove {count} {team}\n", cancellationToken).ConfigureAwait(false);
        if (lines.Length != 1)
            throw new InvalidDataException("The Bot plugin returned an invalid remove result.");
        var parts = lines[0].Split('|');
        var other = 0;
        if (parts.Length is not (3 or 4) || !parts[0].StartsWith("removed=", StringComparison.Ordinal) ||
            (parts.Length == 4 && (team != 0 || !int.TryParse(parts[3], out other) || other <= 0)) ||
            !int.TryParse(parts[0].AsSpan("removed=".Length), out var removed) ||
            !int.TryParse(parts[1], out var team1) || !int.TryParse(parts[2], out var team2) ||
            removed < 0 || removed > count || team1 < 0 || team2 < 0 || (long)team1 + team2 + other != removed ||
            (team == 1 && team2 != 0) || (team == 2 && team1 != 0))
        {
            throw new InvalidDataException("The Bot plugin returned an invalid remove result.");
        }
        return new BotControlRemoval(removed, team1, team2);
    }

    public Task<BotBehaviorSnapshot> ApplyAsync(string scope, IReadOnlyDictionary<string, string> values,
        CancellationToken cancellationToken = default)
    {
        BotBehaviorCatalog.ScopeTitle(scope);
        if (values.Count is < 1 or > 20)
            throw new ArgumentException("Invalid bot behavior batch.", nameof(values));
        foreach (var item in values)
            if (!BotBehaviorCatalog.Get(item.Key).IsValid(item.Value))
                throw new ArgumentException("Invalid bot behavior value.", nameof(values));
        var body = string.Join("\n", values.Select(x => scope + "." + x.Key + "=" + x.Value)) + "\n";
        return ExchangeAsync(body, cancellationToken);
    }

    public Task<BotBehaviorSnapshot> ReadAsync(CancellationToken cancellationToken = default) =>
        ExchangeAsync(cancellationToken);

    private async Task<BotBehaviorSnapshot> ExchangeAsync(string body, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(_data))
            throw new DirectoryNotFoundException("Bot plugin data directory is missing.");
        // An OS file lock also serializes requests from multiple launcher processes.
        using var locked = new FileStream(Path.Combine(_data, "tpv-client.lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var probe = Guid.NewGuid().ToString("N");
        _ = await RequestAsync(probe, "probe", "", cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return await RequestAsync(Guid.NewGuid().ToString("N"), "apply " + probe, body, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<BotBehaviorSnapshot> ExchangeAsync(CancellationToken cancellationToken)
    {
        if (!Directory.Exists(_data))
            throw new DirectoryNotFoundException("Bot plugin data directory is missing.");
        // An OS file lock also serializes requests from multiple launcher processes.
        using var locked = new FileStream(Path.Combine(_data, "tpv-client.lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var probe = Guid.NewGuid().ToString("N");
        return await RequestAsync(probe, "probe", "", cancellationToken).ConfigureAwait(false);
    }

    private async Task<string[]> ExchangeCommandAsync(string body, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(_data))
            throw new DirectoryNotFoundException("Bot plugin data directory is missing.");
        using var locked = new FileStream(Path.Combine(_data, "tpv-client.lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var probe = Guid.NewGuid().ToString("N");
        // Bot management is a required capability that remains independent of
        // the optional behavior-control snapshot. The probe only leases the
        // next request and therefore must not require 60 behavior values.
        _ = await RequestLinesAsync(probe, "probe", "", cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return await RequestLinesAsync(Guid.NewGuid().ToString("N"), "bots " + probe, body, cancellationToken,
                expectCount: body != "list\n")
            .ConfigureAwait(false);
    }

    private async Task<BotBehaviorSnapshot> RequestAsync(string id, string operation, string body, CancellationToken token)
    {
        var lines = await RequestLinesAsync(id, operation, body, token, expectSnapshot: true).ConfigureAwait(false);
        return ParseSnapshot(lines);
    }

    private async Task<string[]> RequestLinesAsync(string id, string operation, string body, CancellationToken token,
        bool expectSnapshot = false, bool expectCount = false)
    {
        var request = Path.Combine(_data, RequestFile);
        AtomicWrite(request, "TPV1 " + id + " " + operation + "\n" + body);
        try
        {
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < _timeout)
            {
                token.ThrowIfCancellationRequested();
                var response = TryRead(Path.Combine(_data, ResponseFile));
                if (response is not null && response.EndsWith('\n'))
                {
                    var lines = response.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
                    if (lines.Length > 0 && lines[0].StartsWith("TPV1 " + id + " ", StringComparison.Ordinal))
                    {
                        if (lines[0] != "TPV1 " + id + " ok")
                            throw new InvalidOperationException("Bot plugin rejected the request.");
                        var payload = lines.Skip(1).ToArray();
                        if (expectCount && payload.Length == 0)
                        {
                            // The writer may have published only the header. Never re-send a mutation.
                            await Task.Delay(75, token).ConfigureAwait(false);
                            continue;
                        }
                        if (expectSnapshot)
                        {
                            try { _ = ParseSnapshot(payload); }
                            catch (InvalidDataException)
                            {
                                // The TONGA file writer can publish the matching header before its snapshot.
                                // Keep the polling interval so this does not spin on a partial response.
                                await Task.Delay(75, token).ConfigureAwait(false);
                                continue;
                            }
                        }
                        return payload;
                    }
                }
                await Task.Delay(75, token).ConfigureAwait(false);
            }
            throw new TimeoutException("Bot plugin did not acknowledge the request.");
        }
        finally
        {
            // Cancel only our own outstanding file. A request already being executed may
            // still complete, so the UI must report an unknown outcome and offer a readback.
            try
            {
                if (TryRead(request)?.StartsWith("TPV1 " + id + " ", StringComparison.Ordinal) == true)
                    File.Delete(request);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static BotBehaviorSnapshot ParseSnapshot(IEnumerable<string> lines)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var split = line.IndexOf('=');
            if (split < 1)
                throw new InvalidDataException("Malformed bot behavior response.");
            var name = line[..split];
            var dot = name.IndexOf('.');
            if (dot < 1 || name[..dot] is not ("global" or "team1" or "team2"))
                throw new InvalidDataException("Invalid bot behavior scope.");
            var definition = BotBehaviorCatalog.All.FirstOrDefault(x => x.Key == name[(dot + 1)..]);
            var value = line[(split + 1)..];
            if (definition is null || !definition.IsValid(value) || !values.TryAdd(name, value))
                throw new InvalidDataException("Invalid bot behavior response.");
        }
        if (values.Count != 60)
            throw new InvalidDataException("Incomplete bot behavior response.");
        return new BotBehaviorSnapshot(values);
    }

    internal static string? TryRead(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null; }
        catch (IOException) { return null; }
    }

    public static void AtomicWrite(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
