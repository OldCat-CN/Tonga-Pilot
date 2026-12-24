using System;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace TongaPilot.Core;

public sealed class RconMessage
{
    public RconMessage(JsonObject payload)
    {
        Payload = payload;
    }

    public JsonObject Payload { get; }
    public string? Command => Payload.GetString("command");

    public string Summary
    {
        get
        {
            var command = Command;
            var keys = string.Join(",", Payload.Select(pair => pair.Key));
            if (!string.IsNullOrEmpty(command))
                return $"command={command}; keys={keys}";
            return keys.Length > 0 ? $"keys={keys}" : "empty JSON object";
        }
    }
}

public sealed class RconConnectionException : Exception
{
    public RconConnectionException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

public sealed class RconAuthenticationException : Exception
{
    public RconAuthenticationException(string message) : base(message)
    {
    }
}

/// <summary>
/// Local launcher/game remote-control client. The user-facing launcher uses
/// this for authentication, status greetings, keepalive, host/join commands
/// and the console.
/// </summary>
public sealed class RconClient : IAsyncDisposable
{
    public const int DefaultAuthenticationTimeoutSeconds = 10;

    private enum AuthState
    {
        None,
        Success,
        Failed
    }

    private readonly TcpClient _tcp;
    private readonly NetworkStream _stream;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly SemaphoreSlim _serverRulesLock = new(1, 1);
    private readonly TaskCompletionSource<AuthState> _authCompletion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TimeSpan _keepAliveInterval;
    private readonly Action<RconMessage>? _messageHandler;

    private Task? _readLoop;
    private Task? _keepAliveLoop;
    private volatile bool _connected = true;
    private volatile bool _authenticated;
    private volatile bool _disposed;
    private string _authFailure = "The server did not authenticate the launcher.";

    private RconClient(
        TcpClient tcp,
        string host,
        int port,
        TimeSpan keepAliveInterval,
        Action<RconMessage>? messageHandler)
    {
        _tcp = tcp;
        _tcp.NoDelay = true;
        Host = host;
        Port = port;
        _stream = tcp.GetStream();
        _keepAliveInterval = keepAliveInterval;
        _messageHandler = messageHandler;
    }

    public string Host { get; }
    public int Port { get; }
    public bool IsConnected => _connected && !_disposed;
    public bool IsAuthenticated => _authenticated && IsConnected;

    public event Action<RconMessage>? MessageReceived;
    public event Action<string>? Notice;
    public event Action<string>? Disconnected;

    public static async Task<RconClient> ConnectAsync(
        string host,
        int port,
        string password,
        CancellationToken cancellationToken = default,
        TimeSpan? keepAliveInterval = null,
        TimeSpan? authTimeout = null,
        Action<RconMessage>? messageHandler = null)
    {
        if (string.IsNullOrWhiteSpace(host))
            throw new ArgumentException("A control host is required.", nameof(host));
        if (port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port));
        if (keepAliveInterval is { } interval && interval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(keepAliveInterval));
        if (authTimeout is { } authTimeoutValue && authTimeoutValue <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(authTimeout));

        var effectiveAuthTimeout = authTimeout ?? TimeSpan.FromSeconds(DefaultAuthenticationTimeoutSeconds);
        var tcp = new TcpClient { NoDelay = true };
        try
        {
            await tcp.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or IOException)
        {
            tcp.Dispose();
            if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
                throw;
            throw new RconConnectionException($"Could not connect to the TONGA control port {host}:{port}.", ex);
        }

        var client = new RconClient(
            tcp, host, port, keepAliveInterval ?? TimeSpan.FromSeconds(10), messageHandler);
        client._readLoop = Task.Run(client.ReadLoopAsync, CancellationToken.None);
        try
        {
            var authFrame = RconFraming.Encode(RconCommands.Authentication(password));
            await client.SendFrameAsync(authFrame, cancellationToken).ConfigureAwait(false);

            var timeout = Task.Delay(effectiveAuthTimeout, cancellationToken);
            var winner = await Task.WhenAny(client._authCompletion.Task, timeout).ConfigureAwait(false);
            if (winner != client._authCompletion.Task)
            {
                if (cancellationToken.IsCancellationRequested)
                    throw new OperationCanceledException(cancellationToken);
                var timeoutSeconds = effectiveAuthTimeout.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
                throw new RconConnectionException($"The TONGA control port did not answer the authentication request within {timeoutSeconds} seconds.");
            }

            if (await client._authCompletion.Task.ConfigureAwait(false) != AuthState.Success)
                throw new RconAuthenticationException(client._authFailure);

            client._authenticated = true;
            client._keepAliveLoop = Task.Run(client.KeepAliveLoopAsync, CancellationToken.None);
            return client;
        }
        catch
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async Task SendAsync(JsonObject command, CancellationToken cancellationToken = default)
    {
        if (command is null) throw new ArgumentNullException(nameof(command));
        if (!IsAuthenticated)
            throw new InvalidOperationException("The control connection is not authenticated.");
        await SendFrameAsync(RconFraming.Encode(command), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// TONGA publishes mainsettings after executing serversettings. Wait for a
    /// new complete readback which matches the captured profile. A successful
    /// socket write alone cannot confirm that the settings were applied.
    /// </summary>
    public async Task ApplyServerRulesAsync(
        ServerSettingsProfile profile,
        CancellationToken cancellationToken = default,
        TimeSpan? confirmationTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var timeout = confirmationTimeout ?? TimeSpan.FromSeconds(10);
        if (timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(confirmationTimeout));
        var expected = profile.Clone();
        expected.Normalize();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _cts.Token);
        var lockTaken = false;
        try
        {
            await _serverRulesLock.WaitAsync(linked.Token).ConfigureAwait(false);
            lockTaken = true;
            var confirmed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var last = new ServerRulesConfirmationException(
                ServerSettingsCatalog.Supported.Select(setting => setting.Key).ToArray(), Array.Empty<string>());
            void Observe(RconMessage message)
            {
                if (message.Command != "mainsettings" ||
                    !RuntimeSettingsSnapshot.TryCreateForConfirmation(message, out var snapshot))
                    return;
                var missing = new List<string>();
                var different = new List<string>();
                foreach (var setting in ServerSettingsCatalog.Supported)
                {
                    if (!snapshot.TryGetRaw(setting, out var actual))
                        missing.Add(setting.Key);
                    else if (!ServerRuleValuesMatch(setting, expected.GetRaw(setting), actual))
                        different.Add(setting.Key);
                }
                Volatile.Write(ref last, new ServerRulesConfirmationException(missing, different));
                if (missing.Count == 0 && different.Count == 0)
                    confirmed.TrySetResult(true);
            }

            MessageReceived += Observe;
            try
            {
                var request = RconCommands.ServerSettings(expected.FormatRuntimeText());
                request["m_TPRulesV1"] = expected.CreateHostGameSettings();
                await SendAsync(request, linked.Token).ConfigureAwait(false);
                try
                {
                    await confirmed.Task.WaitAsync(timeout, linked.Token).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    throw Volatile.Read(ref last);
                }
            }
            finally
            {
                MessageReceived -= Observe;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && _cts.IsCancellationRequested)
        {
            throw new RconConnectionException("The control connection closed before server rules were confirmed.");
        }
        finally
        {
            if (lockTaken)
                _serverRulesLock.Release();
        }
    }

    private static bool ServerRuleValuesMatch(ServerSettingDefinition setting, string expected, string actual)
    {
        if (setting.Kind == ServerSettingValueKind.Boolean)
            return ServerSettingsCatalog.TryParseBoolean(setting, expected, out var expectedBoolean) &&
                   ServerSettingsCatalog.TryParseBoolean(setting, actual, out var actualBoolean) &&
                   expectedBoolean == actualBoolean;
        return double.TryParse(expected, NumberStyles.Float, CultureInfo.InvariantCulture, out var expectedNumber) &&
               double.TryParse(actual, NumberStyles.Float, CultureInfo.InvariantCulture, out var actualNumber) &&
               double.IsFinite(expectedNumber) && double.IsFinite(actualNumber) &&
               Math.Abs(expectedNumber - actualNumber) <= Math.Max(0.000001, Math.Abs(expectedNumber) * 0.000001);
    }

    private async Task SendFrameAsync(byte[] frame, CancellationToken cancellationToken)
    {
        if (_disposed || !_connected)
            throw new InvalidOperationException("The control connection is closed.");

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_disposed || !_connected)
                throw new InvalidOperationException("The control connection is closed.");
            await _stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
            await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            var header = new byte[4];
            while (!_cts.IsCancellationRequested)
            {
                var gotHeader = await ReadExactAsync(header, _cts.Token).ConfigureAwait(false);
                if (!gotHeader)
                    break;

                if (!RconFraming.TryDecodeHeader(header, out var length))
                {
                    Notice?.Invoke("Control connection sent an invalid frame length.");
                    break;
                }

                var payload = new byte[length];
                var gotPayload = await ReadExactAsync(payload, _cts.Token).ConfigureAwait(false);
                if (!gotPayload)
                    break;

                var node = RconFraming.TryParse(payload);
                if (node is not JsonObject obj)
                {
                    // Do not put arbitrary frame contents into logs.
                    Notice?.Invoke("Control connection sent a frame that was not a JSON object.");
                    continue;
                }

                HandleMessage(obj);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (IOException)
        {
            if (!_disposed)
                Notice?.Invoke("The TONGA control connection closed.");
        }
        catch (Exception ex)
        {
            if (!_disposed)
                Notice?.Invoke($"Control read failed: {ex.Message}");
        }
        finally
        {
            _connected = false;
            _authenticated = false;
            if (!_disposed)
                _cts.Cancel();
            _authCompletion.TrySetResult(AuthState.Failed);
            if (!_disposed)
            {
                try { Disconnected?.Invoke("Control connection closed."); } catch { }
            }
        }
    }

    private void HandleMessage(JsonObject payload)
    {
        var command = payload.GetString("command");
        var message = new RconMessage(payload);
        var authenticationFailed = string.Equals(command, "autherror", StringComparison.OrdinalIgnoreCase);

        if (authenticationFailed)
            _authFailure = "The TONGA control port rejected the RCON password.";

        // Run the authentication-phase handler before completing the
        // authentication wait so greeting frames cannot be missed by a caller
        // that only subscribes to MessageReceived after ConnectAsync returns.
        if (_messageHandler is not null)
        {
            try
            {
                _messageHandler(message);
            }
            catch (Exception ex)
            {
                Notice?.Invoke($"Message handler failed: {ex.Message}");
            }
        }

        if (authenticationFailed)
        {
            _authCompletion.TrySetResult(AuthState.Failed);
        }
        else
        {
            // The first successful response normally consists of a status
            // object, followed by the map rotation and server settings.
            _authCompletion.TrySetResult(AuthState.Success);
        }

        try
        {
            MessageReceived?.Invoke(message);
        }
        catch (Exception ex)
        {
            Notice?.Invoke($"Message handler failed: {ex.Message}");
        }
    }

    private async Task<bool> ReadExactAsync(byte[] buffer, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await _stream.ReadAsync(buffer.AsMemory(offset), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                return false;
            offset += read;
        }

        return true;
    }

    private async Task KeepAliveLoopAsync()
    {
        using var timer = new PeriodicTimer(_keepAliveInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(_cts.Token).ConfigureAwait(false))
            {
                if (!IsConnected || !IsAuthenticated)
                    break;
                await SendAsync(RconCommands.KeepAlive(), _cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            if (!_disposed)
                Notice?.Invoke($"Control keepalive failed: {ex.Message}");
            _cts.Cancel();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        _disposed = true;
        _authenticated = false;
        try { _cts.Cancel(); } catch { }
        try { _tcp.Close(); } catch { }
        try { _stream.Dispose(); } catch { }
        try { _tcp.Dispose(); } catch { }

        if (_readLoop is not null)
            await Task.WhenAny(_readLoop, Task.Delay(1000)).ConfigureAwait(false);
        if (_keepAliveLoop is not null)
            await Task.WhenAny(_keepAliveLoop, Task.Delay(1000)).ConfigureAwait(false);

        _writeLock.Dispose();
        _cts.Dispose();
    }
}
