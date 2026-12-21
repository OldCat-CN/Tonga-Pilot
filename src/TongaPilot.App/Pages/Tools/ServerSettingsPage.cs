using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

internal sealed class ServerSettingsPage : AppPage
{
    private UiTextBox _textBox = null!;
    private Label _statusLabel = null!;
    private string _savedText = string.Empty;
    private string _statusSource = "尚未载入服务器设置文件。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private Color _statusColor = UiTheme.TextMuted;

    public ServerSettingsPage(ILauncherHost host)
        : base(PageIds.ServerSettings, "服务器设置", host)
    {
        View.AutoScroll = true;
        BuildUi();
        LoadFromDisk(confirmUnsaved: false);
    }

    public override void RefreshLanguage()
    {
        RefreshStatus();
    }

    private void BuildUi()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = Color.Transparent,
            Padding = new Padding(4)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var row = 0;
        var title = new Label
        {
            Text = "服务器设置（serversettings）",
            AutoSize = true,
            Font = UiTheme.PageTitleFont,
            Margin = new Padding(0, 4, 0, 4)
        };
        layout.Controls.Add(title, 0, row);
        layout.SetColumnSpan(title, 2);
        row++;

        var explanation = new Label
        {
            Text = "编辑 ServerSettings.txt（每行通常为设置键 值），然后发送到运行中的 TONGA。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            MaximumSize = new Size(1100, 5000),
            Margin = new Padding(0, 0, 0, 6)
        };
        layout.Controls.Add(explanation, 0, row);
        layout.SetColumnSpan(explanation, 2);
        row++;

        var pathLabel = new Label
        {
            Text = Host.Paths.ServerSettingsPath,
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            MaximumSize = new Size(1100, 5000),
            Margin = new Padding(0, 0, 0, 6)
        };
        layout.Controls.Add(pathLabel, 0, row);
        layout.SetColumnSpan(pathLabel, 2);
        row++;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 4, 0, 0)
        };
        var reloadButton = UiFactory.MakeSmallButton("重新载入文件");
        reloadButton.Click += (_, _) => LoadFromDisk(confirmUnsaved: true);
        var saveButton = UiFactory.MakeSmallButton("保存到文件");
        saveButton.Click += (_, _) => SaveToDisk();
        var sendButton = UiFactory.MakeSmallButton("发送到运行时");
        sendButton.Click += async (_, _) => await SendAsync();
        buttons.Controls.Add(reloadButton);
        buttons.Controls.Add(saveButton);
        buttons.Controls.Add(sendButton);
        layout.Controls.Add(buttons, 0, row);
        layout.SetColumnSpan(buttons, 2);
        row++;

        var editorPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Height = 420,
            Margin = new Padding(0, 8, 0, 0)
        };
        _textBox = new UiTextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            AcceptsReturn = true,
            AcceptsTab = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = UiTheme.MonoFont
        };
        editorPanel.Controls.Add(_textBox);
        layout.Controls.Add(editorPanel, 0, row);
        layout.SetColumnSpan(editorPanel, 2);
        row++;

        _statusLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 8, 0, 0),
            Text = "尚未载入服务器设置文件。"
        };
        layout.Controls.Add(_statusLabel, 0, row);
        layout.SetColumnSpan(_statusLabel, 2);

        View.Controls.Add(layout);
    }

    private void LoadFromDisk(bool confirmUnsaved)
    {
        if (confirmUnsaved &&
            !string.Equals(_textBox.Text, _savedText, StringComparison.Ordinal) &&
            UiMessageBox.Show(View,
                Loc.T("当前修改尚未保存，继续载入将丢失修改。是否继续？"),
                Loc.T("服务器设置"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        try
        {
            var text = ServerSettingsStore.TryLoad(Host.Paths.ServerSettingsPath);
            if (text is null)
            {
                _textBox.Clear();
                _savedText = string.Empty;
                SetStatus("ServerSettings.txt 不存在；保存编辑框内容时会创建该文件。", UiTheme.TextMuted);
                return;
            }

            _textBox.Text = text;
            _savedText = text;
            SetStatus("{0:HH:mm:ss} 已载入 ServerSettings.txt。", UiTheme.Success, DateTime.Now);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not load ServerSettings.txt: " + ex.Message);
            SetStatus("载入 ServerSettings.txt 失败。", UiTheme.Error);
            UiMessageBox.Show(View, Loc.T("加载服务器设置失败，请稍后重试。"),
                Loc.T("服务器设置"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SaveToDisk()
    {
        var text = _textBox.Text;
        if (UiMessageBox.Show(View, Loc.T("覆盖保存当前设置？"),
                Loc.T("服务器设置"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        try
        {
            ServerSettingsStore.Save(Host.Paths.ServerSettingsPath, text);
            _savedText = text;
            SetStatus("{0:HH:mm:ss} 已保存 ServerSettings.txt。", UiTheme.Success, DateTime.Now);
            Host.Log.Info("ServerSettings.txt saved locally.");
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not save ServerSettings.txt: " + ex.Message);
            SetStatus("保存 ServerSettings.txt 失败。", UiTheme.Error);
            UiMessageBox.Show(View, Loc.T("保存失败，请检查文件权限后重试。"),
                Loc.T("服务器设置"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task SendAsync()
    {
        var text = _textBox.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            UiMessageBox.Show(View, Loc.T("服务器设置为空；请先填写内容。"), Loc.T("服务器设置"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (UiMessageBox.Show(View,
                Loc.T("将更新运行中的服务器。"),
                Loc.T("服务器设置"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        if (!await Host.EnsureRuntimeAsync())
            return;

        try
        {
            var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            await Host.SendRconAsync(RconCommands.ServerSettings(normalized), Host.Lifetime);
            Host.Log.Info($"Server settings sent ({text.Length} characters).");
            SetStatus("{0:HH:mm:ss} 已发送服务器设置。", UiTheme.Success, DateTime.Now);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Server settings send failed: " + ex.Message);
            SetStatus("{0:HH:mm:ss} 服务器设置发送失败。", UiTheme.Error, DateTime.Now);
            UiMessageBox.Show(View, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                Loc.T("服务器设置"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SetStatus(string source, Color color, params object?[] args)
    {
        _statusSource = source;
        _statusArgs = args;
        _statusColor = color;
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        if (_statusLabel is null || _statusLabel.IsDisposed)
            return;
        _statusLabel.Tag = null;
        _statusLabel.Text = _statusArgs.Length == 0
            ? Loc.T(_statusSource)
            : Loc.F(_statusSource, _statusArgs);
        _statusLabel.ForeColor = _statusColor;
    }
}
