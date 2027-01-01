using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;

namespace TongaPilot.ViewModels;

public sealed class MainMenuViewModel : LocalizedViewModelBase
{
    private Func<bool>? _botBehaviorAvailability;
    public MainMenuViewModel(LauncherContext context)
        : base(context, PageIds.MainMenu, "主菜单")
    {
        CreateOnlineCommand = new AsyncRelayCommand(() => NavigateAsync(PageIds.OnlineSetup));
        JoinOnlineCommand = new AsyncRelayCommand(() => NavigateAsync(PageIds.OnlineList));
        CreateLanCommand = new AsyncRelayCommand(() => NavigateAsync(PageIds.LanSetup));
        BrowseLanCommand = new AsyncRelayCommand(() => NavigateAsync(PageIds.LanList));
        BotBehaviorCommand = new AsyncRelayCommand(() => NavigateAsync(PageIds.BotBehavior), () => CanOpenBotBehavior);
        ModListCommand = new AsyncRelayCommand(() => NavigateAsync(PageIds.AppliedMods));
        ConsoleCommand = new AsyncRelayCommand(() => NavigateAsync(PageIds.Console));
        SettingsCommand = new AsyncRelayCommand(() => NavigateAsync(PageIds.Settings));
    }

    public Func<string, Task>? NavigateRequested { get; set; }
    public AsyncRelayCommand CreateOnlineCommand { get; }
    public AsyncRelayCommand JoinOnlineCommand { get; }
    public AsyncRelayCommand CreateLanCommand { get; }
    public AsyncRelayCommand BrowseLanCommand { get; }
    public AsyncRelayCommand BotBehaviorCommand { get; }
    public AsyncRelayCommand ModListCommand { get; }
    public AsyncRelayCommand ConsoleCommand { get; }
    public AsyncRelayCommand SettingsCommand { get; }

    public bool CanOpenBotBehavior => _botBehaviorAvailability?.Invoke() == true;

    public void SetBotBehaviorAvailability(Func<bool> availability)
    {
        _botBehaviorAvailability = availability ?? throw new ArgumentNullException(nameof(availability));
        RefreshBotBehaviorAvailability();
    }

    public void RefreshBotBehaviorAvailability()
    {
        OnPropertyChanged(nameof(CanOpenBotBehavior));
        BotBehaviorCommand.RaiseCanExecuteChanged();
    }

    public string Subtitle => T("选择对战方式。在线模式使用 TONGA 服务，局域网模式通过本地网络发现房间。");
    public string OnlineTheaterTitle => T("在线对战");
    public string OnlineTheaterDescription => T("通过 TONGA 服务创建或加入在线房间。");
    public string LanTheaterTitle => T("局域网对战");
    public string LanTheaterDescription => T("发现、创建或加入局域网房间。");
    public string CreateOnlineTitle => T("创建在线对战");
    public string CreateOnlineDescription => T("使用 TONGA 服务创建一间在线房间。");
    public string JoinOnlineTitle => T("加入在线对战");
    public string JoinOnlineDescription => T("从 TONGA 公共目录选择并加入在线房间。");
    public string CreateLanTitle => T("创建局域网对战");
    public string CreateLanDescription => T("创建并主持局域网房间。");
    public string BrowseLanTitle => T("浏览局域网对战");
    public string BrowseLanDescription => T("通过自动发现或手动查询加入局域网房间。");
    public string ToolsTitle => T("更多工具");
    public string BotBehaviorTitle => T("Bot 行为");
    public string ModListTitle => T("MOD 清单");
    public string ConsoleTitle => T("控制台");
    public string SettingsTitle => T("设置与诊断");

    private async Task NavigateAsync(string pageId)
    {
        if (pageId == PageIds.BotBehavior && !CanOpenBotBehavior)
            return;
        if (NavigateRequested is not null)
            await NavigateRequested(pageId);
    }
}
