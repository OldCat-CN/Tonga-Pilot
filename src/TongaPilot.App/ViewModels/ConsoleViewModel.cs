using System.Text;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.ViewModels;

public sealed class ConsoleViewModel : LocalizedViewModelBase
{
    private const int MaxPendingChars = 250_000;
    private const int MaxDisplayChars = 120_000;
    private readonly object _gate = new();
    private readonly StringBuilder _pending = new();
    private readonly StringBuilder _display = new();
    private string _logText = string.Empty;
    private string _input = string.Empty;
    private bool _active;
    private bool _busy;
    private int _flushScheduled;
    private bool _disposed;

    public ConsoleViewModel(LauncherContext context)
        : base(context, PageIds.Console, "控制台")
    {
        SendCommand = new AsyncRelayCommand(SendAsync, () => !_busy, HandleError);
        ClearCommand = new RelayCommand(Clear);
        Context.Log.LineWritten += OnLineWritten;
    }

    public AsyncRelayCommand SendCommand { get; }
    public RelayCommand ClearCommand { get; }
    public string Subtitle => T("启动器日志 / RCON 摘要（不显示原始认证负载或密码）");
    public string ClearLabel => T("清空显示");
    public string InputPlaceholder => T("输入 BFV 控制台命令，Enter 发送");
    public string SendLabel => T("发送");
    public string LogText { get => _logText; private set => SetProperty(ref _logText, value); }
    public string Input { get => _input; set => SetProperty(ref _input, value ?? string.Empty); }

    public override void OnActivated()
    {
        base.OnActivated();
        _active = true;
        ScheduleFlush();
    }

    public override void OnDeactivated()
    {
        _active = false;
        base.OnDeactivated();
    }

    private void OnLineWritten(string line)
    {
        if (_disposed)
            return;
        lock (_gate)
        {
            _pending.Append(line).Append('\n');
            if (_pending.Length > MaxPendingChars)
                _pending.Remove(0, _pending.Length - MaxPendingChars);
        }
        ScheduleFlush();
    }

    private void ScheduleFlush()
    {
        if (_disposed || !_active)
            return;
        if (Interlocked.Exchange(ref _flushScheduled, 1) != 0)
            return;
        Context.Dispatcher.Post(Flush);
    }

    private void Flush()
    {
        Interlocked.Exchange(ref _flushScheduled, 0);
        if (_disposed || !_active)
            return;
        string batch;
        lock (_gate)
        {
            if (_pending.Length == 0)
                return;
            batch = _pending.ToString();
            _pending.Clear();
        }
        _display.Append(batch);
        if (_display.Length > MaxDisplayChars)
            _display.Remove(0, _display.Length - MaxDisplayChars);
        LogText = _display.ToString();
    }

    private void Clear()
    {
        lock (_gate)
            _pending.Clear();
        _display.Clear();
        LogText = string.Empty;
    }

    private async Task SendAsync()
    {
        var command = Input.Trim();
        if (command.Length == 0 || _busy)
            return;
        _busy = true;
        SendCommand.RaiseCanExecuteChanged();
        try
        {
            if (!await Context.Runtime.EnsureRuntimeAsync().ConfigureAwait(true))
                return;
            await Context.Runtime.SendRconAsync(RconCommands.ConsoleCommand(command), Context.Lifetime).ConfigureAwait(true);
            var safe = command.Length > 180 ? command[..180] : command;
            if (safe.Contains("password", StringComparison.OrdinalIgnoreCase) ||
                safe.Contains("rcon", StringComparison.OrdinalIgnoreCase))
                Context.Log.Info("Console command sent (sensitive-looking value hidden).");
            else
                Context.Log.Info("Console command sent: " + safe);
            Input = string.Empty;
        }
        catch (Exception ex)
        {
            Context.Log.Error("Console command failed: " + ex.Message);
        }
        finally
        {
            _busy = false;
            SendCommand.RaiseCanExecuteChanged();
        }
    }

    private void HandleError(Exception ex) => Context.Log.Error("Console command failed: " + ex.Message);

    public override void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Context.Log.LineWritten -= OnLineWritten;
        base.Dispose();
    }
}
