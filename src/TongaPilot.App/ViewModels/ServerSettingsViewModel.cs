using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;

namespace TongaPilot.ViewModels;

public sealed class ServerSettingsViewModel : LocalizedViewModelBase
{
    public ServerSettingsViewModel(LauncherContext context)
        : base(context, PageIds.ServerSettings, "服务器设置")
    {
        Rules = new ServerRulesViewModel(context, compact: false);
    }

    public ServerRulesViewModel Rules { get; }
    public string Subtitle => T("编辑并保存启动器的 49 项服务器规则。规则在创建房间或开始下一回合时应用；运行时回读仅确认本地设置值。");

    public override void OnActivated()
    {
        base.OnActivated();
        Rules.OnActivated();
    }

    public override void OnDeactivated()
    {
        Rules.OnDeactivated();
        base.OnDeactivated();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (!granted)
            Rules.OnDeactivated();
    }

    public override async Task<bool> ConfirmCloseAsync() =>
        await Rules.ConfirmCloseAsync().ConfigureAwait(true);

    protected override void RefreshLocalization() => Rules.RefreshLanguage();

    public override void Dispose()
    {
        Rules.Dispose();
        base.Dispose();
    }
}
