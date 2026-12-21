using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TongaPilot.Core;

/// <summary>
/// One UI instance per interactive session. Additional invocations forward
/// their command line (notably tonga:// links) to the primary window.
/// </summary>
public sealed class SingleInstanceGuard : IAsyncDisposable
{
    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _cts = new();
    private readonly string _pipeName;
    private Task? _serverLoop;
    private bool _disposed;

    private SingleInstanceGuard(Mutex mutex, string pipeName)
    {
        _mutex = mutex;
        _pipeName = pipeName;
    }

    public event Action<string[]>? ArgumentsReceived;

    public static SingleInstanceGuard? TryCreatePrimary(string[] initialArguments)
    {
        var key = InstanceKey();
        var mutexName = @"Local\TongaPilotLauncher-" + key;
        var pipeName = "TongaPilotLauncher-" + key;

        var mutex = new Mutex(false, mutexName, out var createdNew);
        if (!createdNew)
        {
            mutex.Dispose();
            if (SendArguments(pipeName, initialArguments))
                return null;
            throw new InvalidOperationException("Another launcher instance is running but did not accept the request.");
        }

        var guard = new SingleInstanceGuard(mutex, pipeName);
        guard._serverLoop = Task.Run(guard.ServerLoopAsync);
        return guard;
    }

    private static string InstanceKey()
    {
        var sid = "unknown";
        try { sid = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName; }
        catch { sid = Environment.UserName; }

        var raw = $"{sid}|{Process.GetCurrentProcess().SessionId}|{Environment.UserName}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash.AsSpan(0, 12)).ToLowerInvariant();
    }

    private static bool SendArguments(string pipeName, string[] arguments)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.None);
            client.Connect(1500);
            using var writer = new StreamWriter(client, new UTF8Encoding(false), 4096, leaveOpen: false)
            {
                AutoFlush = true
            };
            writer.WriteLine(JsonSerializer.Serialize(arguments ?? Array.Empty<string>()));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task ServerLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.In,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await server.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);
                using var reader = new StreamReader(server, Encoding.UTF8, false, 4096, leaveOpen: true);
                var line = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                var args = JsonSerializer.Deserialize<string[]>(line) ?? Array.Empty<string>();
                try { ArgumentsReceived?.Invoke(args); } catch { }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // One failed secondary must not stop the primary's listener.
                await Task.Delay(50, _cts.Token).ConfigureAwait(false);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        _cts.Cancel();
        if (_serverLoop is not null)
            await Task.WhenAny(_serverLoop, Task.Delay(1000)).ConfigureAwait(false);
        _mutex.Dispose();
        _cts.Dispose();
    }
}
