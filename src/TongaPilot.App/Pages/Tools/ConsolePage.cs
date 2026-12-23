using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

internal sealed class ConsolePage : AppPage
{
    private const int MaxOutputLength = 250_000;
    private const int KeepOutputLength = 120_000;
    private const int MaxPendingLogChars = 250_000;

    private UiTextBox _output = null!;
    private UiTextBox _input = null!;
    private Button _sendButton = null!;
    private Button _clearButton = null!;
    private readonly object _pendingLogGate = new();
    private readonly Queue<string> _pendingLogLines = new();
    private int _pendingLogChars;
    private int _logFlushScheduled;
    private int _logActive;

    public ConsolePage(ILauncherHost host)
        : base(PageIds.Console, "控制台", host)
    {
        BuildUi();
        Host.Log.LineWritten += OnLogLine;
    }

    public override void OnActivated()
    {
        Volatile.Write(ref _logActive, 1);
        FlushLogLines();
    }

    public override void PrewarmVisuals()
    {
        // Hidden pages keep a bounded backlog; append it while hidden so the
        // first activation does not pay the text-box update cost.
        if (Volatile.Read(ref _logActive) != 0)
            return;
        Volatile.Write(ref _logActive, 1);
        try
        {
            FlushLogLines();
        }
        finally
        {
            Volatile.Write(ref _logActive, 0);
        }
    }

    public override void OnDeactivated()
    {
        Volatile.Write(ref _logActive, 0);
    }

    public override void Dispose()
    {
        Volatile.Write(ref _logActive, 0);
        Host.Log.LineWritten -= OnLogLine;
    }

    private void OnLogLine(string line)
    {
        lock (_pendingLogGate)
        {
            _pendingLogLines.Enqueue(line);
            _pendingLogChars += line.Length + Environment.NewLine.Length;
            while (_pendingLogChars > MaxPendingLogChars && _pendingLogLines.Count > 1)
            {
                var dropped = _pendingLogLines.Dequeue();
                _pendingLogChars -= dropped.Length + Environment.NewLine.Length;
            }
        }

        // Hidden pages keep only a bounded backlog; the visible console appends
        // once per coalesced UI flush instead of one BeginInvoke per log line.
        if (Volatile.Read(ref _logActive) == 0)
            return;
        if (Interlocked.Exchange(ref _logFlushScheduled, 1) == 0)
            RunOnUi(FlushLogLines);
    }

    private void FlushLogLines()
    {
        Interlocked.Exchange(ref _logFlushScheduled, 0);
        if (_output is null || _output.IsDisposed || Volatile.Read(ref _logActive) == 0)
            return;

        var batch = new StringBuilder();
        lock (_pendingLogGate)
        {
            while (_pendingLogLines.Count > 0)
                batch.AppendLine(_pendingLogLines.Dequeue());
            _pendingLogChars = 0;
        }

        if (batch.Length == 0)
            return;

        _output.AppendText(batch.ToString());
        if (_output.TextLength > MaxOutputLength)
            _output.Text = _output.Text[^KeepOutputLength..];
    }

    private void BuildUi()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 4
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var title = new Label
        {
            Text = "控制台",
            AutoSize = true,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.PageTitleFont,
            Margin = new Padding(0, 4, 0, 4)
        };
        layout.Controls.Add(title, 0, 0);
        layout.SetColumnSpan(title, 2);

        var header = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true
        };
        header.Controls.Add(new Label
        {
            Text = "启动器日志 / RCON 摘要（不显示原始认证负载或密码）",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 6, 12, 0)
        });
        _clearButton = UiFactory.MakeSmallButton("清空显示");
        _clearButton.Click += (_, _) => _output.Clear();
        header.Controls.Add(_clearButton);
        UiTheme.CenterFlowChildren(header);
        layout.Controls.Add(header, 0, 1);
        layout.SetColumnSpan(header, 2);

        _output = new UiTextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = false,
            Font = UiTheme.MonoFont
        };
        layout.Controls.Add(_output, 0, 2);
        layout.SetColumnSpan(_output, 2);

        _input = new UiTextBox
        {
            HintText = "输入 BFV 控制台命令，Enter 发送",
            Margin = new Padding(0, 0, 6, 0)
        };
        UiTheme.CenterRowControl(_input, stretchWidth: true);
        _input.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await SendConsoleCommandAsync();
            }
        };

        _sendButton = UiFactory.MakeSmallButton("发送");
        _sendButton.Anchor = AnchorStyles.Left;
        _sendButton.Margin = new Padding(0, 2, 0, 2);
        _sendButton.Click += async (_, _) => await SendConsoleCommandAsync();

        layout.Controls.Add(_input, 0, 3);
        layout.Controls.Add(_sendButton, 1, 3);
        View.Controls.Add(layout);
    }

    private async Task SendConsoleCommandAsync()
    {
        if (View.IsDisposed)
            return;

        var command = _input.Text.Trim();
        if (command.Length == 0)
            return;

        if (!await Host.EnsureRuntimeAsync())
            return;

        try
        {
            await Host.SendRconAsync(RconCommands.ConsoleCommand(command), Host.Lifetime);
            var safe = command.Length > 180 ? command[..180] + "..." : command;
            if (safe.Contains("password", StringComparison.OrdinalIgnoreCase) ||
                safe.Contains("rcon", StringComparison.OrdinalIgnoreCase))
            {
                Host.Log.Info("Console command sent (sensitive-looking value hidden).");
            }
            else
            {
                Host.Log.Info("Console command sent: " + safe);
            }

            _input.Clear();
        }
        catch (Exception ex)
        {
            Host.Log.Error("Console command failed: " + ex.Message);
        }
    }
}
