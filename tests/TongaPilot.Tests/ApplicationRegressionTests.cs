using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Presentation;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static Task ApplicationProgressCoalescing()
    {
        var dispatcher = new QueuedUiDispatcher();
        var applied = new List<int>();
        var progress = new CoalescingUiProgress<int>(dispatcher, applied.Add);
        for (var value = 1; value <= 50; value++)
            progress.Report(value);
        var onePending = dispatcher.Pending.Count == 1 && applied.Count == 0;
        dispatcher.Drain();
        var latestOnly = applied.SequenceEqual(new[] { 50 });
        progress.Report(60);
        progress.Report(70);
        var queuedAgain = dispatcher.Pending.Count == 1;
        dispatcher.Drain();
        Check(onePending &&
              latestOnly &&
              queuedAgain &&
              applied.SequenceEqual(new[] { 50, 70 }) &&
              dispatcher.Pending.Count == 0 &&
              UpdateProgressProperties.IsProgressFeedback("ProgressPercent") &&
              UpdateProgressProperties.IsProgressFeedback("StatusText") &&
              !UpdateProgressProperties.IsProgressFeedback("IsBusy") &&
              !UpdateProgressProperties.IsProgressFeedback(string.Empty),
            "progress reports must coalesce into one pending UI callback and deliver only the newest value");
        return Task.CompletedTask;
    }

    private sealed class FakeDialogs : IUserDialogService
    {
        public sealed record ConfirmRequest(string Title, string Message, string ConfirmText, string CancelText, bool Dangerous);
        public sealed record DetailsRequest(string Title, string Message,
            IReadOnlyList<UserDialogDetail> Details, IReadOnlyList<string> Options, UserMessageKind Kind);

        public bool ConfirmResult { get; set; } = true;
        public int ChoiceResult { get; set; } = 0;
        public int DetailsChoiceResult { get; set; } = 0;
        public string? PromptResult { get; set; } = string.Empty;
        public string? SaveFileResult { get; set; }
        public List<ConfirmRequest> ConfirmCalls { get; } = new();
        public List<DetailsRequest> DetailsCalls { get; } = new();
        public Queue<int> DetailsChoices { get; } = new();
        public List<string> ProgressCalls { get; } = new();
        public List<string> ProgressMessages { get; } = new();
        public List<string> Messages { get; } = new();
        public List<string> OpenedUrls { get; } = new();
        public List<string> OpenedPaths { get; } = new();
        public List<PluginDetailsPresentation> PluginDetailCalls { get; } = new();
        public List<string> SaveFileSuggestions { get; } = new();
        public Task ShowMessageAsync(string title, string message, UserMessageKind kind = UserMessageKind.Information)
        {
            Messages.Add(title + ": " + message);
            return Task.CompletedTask;
        }
        public Task<bool> ConfirmAsync(string title, string message, string confirmText, string cancelText,
            bool dangerous = false, bool defaultCancel = false)
        {
            ConfirmCalls.Add(new ConfirmRequest(title, message, confirmText, cancelText, dangerous));
            return Task.FromResult(ConfirmResult);
        }
        public Task<int> ChooseAsync(string title, string message, IReadOnlyList<string> options) =>
            Task.FromResult(ChoiceResult);
        public Task<int> ChooseWithDetailsAsync(string title, string message,
            IReadOnlyList<UserDialogDetail> details, IReadOnlyList<string> options,
            UserMessageKind kind = UserMessageKind.Information)
        {
            DetailsCalls.Add(new DetailsRequest(title, message, details.ToArray(), options.ToArray(), kind));
            return Task.FromResult(DetailsChoices.Count > 0 ? DetailsChoices.Dequeue() : DetailsChoiceResult);
        }
        public Task<string?> PromptAsync(string title, string message, string? placeholder = null, bool password = false, string initialValue = "") =>
            Task.FromResult(PromptResult);
        public Task<BotActionSelection?> PromptBotActionAsync(string title, string message, string primaryText,
            IReadOnlyList<string> teamOptions, int initialCount = 1, int initialTeam = 0) =>
            Task.FromResult<BotActionSelection?>(new BotActionSelection(1, ChoiceResult));
        public Task<string?> PickFileAsync(string title, string filterName, string extension, string? initialPath = null) =>
            Task.FromResult<string?>(null);
        public Task<IReadOnlyList<string>> PickFilesAsync(
            string title,
            string filterName,
            string extension,
            string? initialPath = null) =>
            Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        public Task<string?> PickFolderAsync(string title, string? initialPath = null) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveFileAsync(string title, string suggestedFileName)
        {
            SaveFileSuggestions.Add(suggestedFileName);
            return Task.FromResult(SaveFileResult);
        }
        public Task<bool> CopyTextAsync(string text) => Task.FromResult(true);
        public Task OpenUrlAsync(string url)
        {
            OpenedUrls.Add(url);
            return Task.CompletedTask;
        }
        public Task OpenPathAsync(string path)
        {
            OpenedPaths.Add(path);
            return Task.CompletedTask;
        }
        public Task ShowPluginDetailsAsync(PluginDetailsPresentation details)
        {
            PluginDetailCalls.Add(details);
            return Task.CompletedTask;
        }
        public Task<T> RunBlockingProgressAsync<T>(string title, string message, Func<Task<T>> work)
        {
            ProgressCalls.Add(title);
            ProgressMessages.Add(message);
            return work();
        }
        public Task<T> RunBlockingProgressAsync<T>(
            string title,
            string message,
            Func<IProgress<OperationProgressUpdate>, Task<T>> work)
        {
            ProgressCalls.Add(title);
            ProgressMessages.Add(message);
            return work(new Progress<OperationProgressUpdate>());
        }
        public Task<T> RunCancellableProgressAsync<T>(
            string title,
            string message,
            IReadOnlyList<OperationStepDefinition> steps,
            Func<IProgress<OperationProgressUpdate>, CancellationToken, Task<T>> work)
        {
            ProgressCalls.Add(title);
            ProgressMessages.Add(message);
            return work(new Progress<OperationProgressUpdate>(), CancellationToken.None);
        }
    }

    private sealed class TempApplication : IAsyncDisposable
    {
        public string Root { get; }
        public LauncherContext Context { get; }
        public FakeDialogs Dialogs { get; }
        public TempApplication()
        {
            Root = Path.Combine(Path.GetTempPath(), "TongaPilot.AppTest." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            var paths = new AppPaths(
                roamingBase: Path.Combine(Root, "Roaming"),
                localBase: Path.Combine(Root, "Local"),
                baseDirectory: Path.Combine(Root, "App"),
                launcherDataDirectory: Path.Combine(Root, "Data"));
            Directory.CreateDirectory(paths.BaseDirectory);
            Dialogs = new FakeDialogs();
            Context = new LauncherContext(paths, new LauncherSettings(),
                new LauncherVersionInfo("1.4.0", "self-contained"),
                new ImmediateUiDispatcher(), Dialogs, startRuntimeMonitoring: false);
        }
        public async ValueTask DisposeAsync()
        {
            try { await Context.DisposeAsync(); } catch { }
            LauncherLocalization.SetLanguage(LauncherLocalization.SimplifiedChinese);
            try { Directory.Delete(Root, recursive: true); } catch { }
        }
    }

    private static bool PageAllowed(LauncherContext context, string pageId, bool unlocked, bool authenticated) =>
        LauncherAccessPolicy.CanEnterPage(pageId, unlocked, authenticated, context.RoomSession, context.LanSession,
            context.OnlineDetail, context.LanDetail, out _, out _);

    private static async Task ApplicationNavigationCancel()
    {
        var history = new NavigationHistory();
        history.Reset(PageIds.Start);
        history.Navigate(PageIds.OnlineList, recordCurrent: true, clearOnArrival: false);
        history.Navigate(PageIds.OnlineRoomDetail, recordCurrent: true, clearOnArrival: false);
        var beforeEntries = history.Entries.ToArray();
        var beforeCurrent = history.Current;
        var beforeBack = history.PeekBack();
        // A navigation confirmation returns "cancel": nothing is popped or replaced.
        if (!history.CanGoBack())
            throw new InvalidOperationException("Expected a back target.");
        Check(history.Current == beforeCurrent, "cancelled back navigation must keep the current page");
        Check(history.Entries.SequenceEqual(beforeEntries), "cancelled navigation must not mutate history");
        Check(history.PeekBack() == beforeBack, "cancelled navigation must keep the pending target");
        var popped = history.TakeBack();
        Check(popped == PageIds.OnlineList && history.Current == PageIds.OnlineList,
            "confirmed back navigation must consume exactly one history entry");
        Check(history.Entries.Count == beforeEntries.Length - 1, "confirmed back navigation must shrink history by one");

        var shellHistory = new NavigationHistory();
        shellHistory.Reset(PageIds.Start);
        shellHistory.Navigate(PageIds.Settings, recordCurrent: true);
        Check(shellHistory.CanGoBack() && shellHistory.PeekBack() == PageIds.Start,
            "Settings opened from the launch page must keep Start as its back target");
        shellHistory.Navigate(PageIds.Help, recordCurrent: true);
        Check(shellHistory.PeekBack() == PageIds.Settings,
            "Help opened from Settings must return to Settings");
        var helpPage = shellHistory.Current;
        Check(shellHistory.DiscardBack() && shellHistory.Current == helpPage &&
              shellHistory.PeekBack() == PageIds.Start,
            "dropping an unreachable back entry must preserve the active page");

        shellHistory.Reset(PageIds.MainMenu);
        shellHistory.Navigate(PageIds.Settings, recordCurrent: true);
        Check(shellHistory.PeekBack() == PageIds.MainMenu,
            "Settings opened from the Main Menu must keep the Main Menu as its back target");
        shellHistory.Navigate(PageIds.MainMenu, recordCurrent: true, clearOnArrival: true);
        Check(!shellHistory.CanGoBack(), "arriving at the Main Menu must clear navigation history");

        Check(!PageNavigationPolicy.RequiresLeaveConfirmation(PageIds.Mods, PageIds.ModCatalog),
            "opening the MOD catalog must preserve the MOD Management session draft without a leave prompt");
        Check(PageNavigationPolicy.RequiresLeaveConfirmation(PageIds.Mods, PageIds.Start) &&
              PageNavigationPolicy.RequiresLeaveConfirmation(PageIds.Mods, PageIds.Settings) &&
              PageNavigationPolicy.RequiresLeaveConfirmation(PageIds.Start, PageIds.ModCatalog),
            "other MOD Management exits and unrelated MOD catalog entries must retain leave confirmation");
        await Task.CompletedTask;
    }

    private static async Task ApplicationAccessGate()
    {
        await using var app = new TempApplication();
        var context = app.Context;
        Check(!PageAllowed(context, PageIds.MainMenu, false, false), "locked runtime must reject feature navigation");
        Check(!PageAllowed(context, PageIds.MainMenu, true, false), "unauthenticated runtime must reject feature navigation");
        Check(PageAllowed(context, PageIds.MainMenu, true, true), "authenticated unlocked runtime may enter the main menu");
        Check(PageAllowed(context, PageIds.Start, false, false), "start page is always available");
        Check(PageAllowed(context, PageIds.Settings, false, false), "settings page is always available");
        Check(PageAllowed(context, PageIds.Help, false, false), "help page is always available");
        Check(PageAllowed(context, PageIds.Mods, false, false), "MOD management must be available before runtime unlock");
        Check(!PageAllowed(context, PageIds.AppliedMods, false, false) &&
              PageAllowed(context, PageIds.AppliedMods, true, true),
            "the applied MOD list must remain a feature page behind the runtime gate");
        Check(!PageAllowed(context, PageIds.LanModList, true, true),
            "the LAN MOD list requires a selected LAN room detail");
        Check(!PageAllowed(context, PageIds.ServerSettings, true, true), "server settings requires a host session");
        Check(!PageAllowed(context, PageIds.RoomConsole, true, true), "room console requires an online host session");
        Check(!PageAllowed(context, PageIds.LanRoom, true, true), "LAN room control requires a LAN host session");
        Check(!LauncherAccessPolicy.CanManageHostCapabilities(false, true), "unauthenticated host capabilities must be denied");
        Check(!LauncherAccessPolicy.CanManageBotBehavior(true, false), "bot behavior requires a host session");
        Check(!LauncherAccessPolicy.CanUseFeature(true, false), "lost RCON authentication must relock features");
        Check(LauncherAccessPolicy.CanShowPageConsole(true, true, true, PageIds.MainMenu),
            "joined feature pages must expose the page-header Console action");
        Check(!LauncherAccessPolicy.CanShowPageConsole(true, true, true, PageIds.Console) &&
              !LauncherAccessPolicy.CanShowPageConsole(true, false, true, PageIds.MainMenu) &&
              !LauncherAccessPolicy.CanShowPageConsole(true, true, false, PageIds.MainMenu) &&
              !LauncherAccessPolicy.CanShowPageConsole(false, true, true, PageIds.Help),
            "the page-header Console action must stay hidden on Console, before unlock, without a joined room and on non-feature pages");
        var threw = false;
        try { await context.Runtime.SendRconAsync(new JsonObject(), CancellationToken.None); }
        catch (InvalidOperationException) { threw = true; }
        Check(threw, "SendRconAsync must reject an unauthenticated command");
        threw = false;
        try { await context.Runtime.StartHostAsync(new HostSettings(), ServerSettingsProfile.CreateDefault()); }
        catch (InvalidOperationException) { threw = true; }
        Check(threw, "StartHostAsync must reject an unauthenticated host action");
    }

    private static async Task ApplicationForcedOfflineRuntimeGate()
    {
        await using var app = new TempApplication();
        var unsupported = Path.Combine(app.Root, "plain-Tonga.dll");
        File.WriteAllText(unsupported, "plain runtime without the offline hook");
        app.Context.Settings.TongaDllPath = unsupported;
        app.Context.Settings.TongaDllPathExplicit = true;

        var connected = await app.Context.Runtime.EnsureRuntimeAsync();

        Check(!connected, "a runtime without the forced-offline marker must not launch or connect");
        Check(!app.Context.Runtime.IsRconAuthenticated && !app.Context.Runtime.IsFeatureUiShown,
            "a rejected forced-offline runtime must keep the runtime and feature pages locked");
        Check(app.Dialogs.Messages.Any(message => message.Contains("不支持启动后强制离线", StringComparison.Ordinal)),
            "a rejected forced-offline runtime must explain why the game was not started");

        app.Context.Settings.TongaDllPath = string.Empty;
        app.Context.Settings.TongaDllPathExplicit = false;
        var bundledRuntime = app.Context.Paths.LauncherRuntimeDllPath;
        Directory.CreateDirectory(Path.GetDirectoryName(bundledRuntime)!);
        File.WriteAllText(bundledRuntime, "bundled runtime without the offline hook");
        var connectedDefault = await app.Context.Runtime.EnsureRuntimeAsync();
        Check(!connectedDefault,
            "the bundled runtime fallback must also pass the forced-offline check before connecting");
    }

    private static async Task ApplicationPlayerActionGate()
    {
        Check(LauncherAccessPolicy.CanRequestPlayerControl(false, true, true, true),
            "an idle authenticated host with a selected player must be able to request a player action");
        Check(!LauncherAccessPolicy.CanRequestPlayerControl(true, true, true, true),
            "the player action command gate must reject new requests while an action is busy");
        Check(LauncherAccessPolicy.CanControlSelectedPlayer(true, true, true),
            "in-flight player action validation must not be blocked by the busy flag the action sets itself");
        Check(!LauncherAccessPolicy.CanControlSelectedPlayer(false, true, true) &&
              !LauncherAccessPolicy.CanControlSelectedPlayer(true, false, true) &&
              !LauncherAccessPolicy.CanControlSelectedPlayer(true, true, false),
            "player action validation must require a selected player, authenticated RCON and a hosted room");
        await Task.CompletedTask;
    }

    private static async Task ApplicationGuestIsolation()
    {
        await using var app = new TempApplication();
        var context = app.Context;
        var server = new ServerInfo { Id = 7, Name = "guest room", MapName = "Levels/MP/MP_Arras/MP_Arras", GameMode = "Conquest0", Connection = new ServerConnection { IpAddress = "203.0.113.7", Port = 25200 } };
        context.JoinedRoom.BeginJoining(server, spectator: false);
        context.JoinedRoom.MarkJoinRequested();
        Check(context.JoinedRoom.Current?.State == JoinedRoomState.JoinRequested, "joined session must record the sent request");
        Check(!LauncherAccessPolicy.IsHosting(context.RoomSession, context.LanSession), "a joined guest has no host session");
        Check(!LauncherAccessPolicy.CanManageHostCapabilities(true, LauncherAccessPolicy.IsHosting(context.RoomSession, context.LanSession)),
            "a joined guest must never gain host capabilities");
        Check(!PageAllowed(context, PageIds.ServerSettings, true, true), "a joined guest must not enter the host server settings page");
        Check(!PageAllowed(context, PageIds.RoomConsole, true, true), "a joined guest must not enter the host room console");
        context.JoinedRoom.Clear();
        context.JoinedRoom.MarkJoinRequested();
        context.JoinedRoom.BeginLeaving();
        Check(context.JoinedRoom.Current is null, "a stale callback must not resurrect a cleared joined room");
        context.RoomSession.SetHosting(new HostSettings { ServerName = "host", Level = "Levels/MP/MP_Arras/MP_Arras" });
        Check(context.RoomSession.Current is not null && LauncherAccessPolicy.IsHosting(context.RoomSession, context.LanSession),
            "an explicit host session permits host capabilities");
        context.RoomSession.Clear();
        context.RoomSession.UpdateHosting(new HostSettings { ServerName = "stale" });
        Check(context.RoomSession.Current is null, "an old host callback must not restore a cleared host session");
        await Task.CompletedTask;
    }

    private static async Task ApplicationReentrancyAndStaleCallbacks()
    {
        var calls = 0;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var command = new AsyncRelayCommand(async () =>
        {
            Interlocked.Increment(ref calls);
            entered.TrySetResult();
            await release.Task;
        });
        command.Execute(null);
        await entered.Task;
        Check(command.IsRunning, "an async command must expose its running state");
        command.Execute(null);
        command.Execute(null);
        await Task.Delay(20);
        Check(calls == 1, "duplicate clicks while a command is running must not repeat the business action");
        release.SetResult();
        for (var i = 0; i < 100 && command.IsRunning; i++)
            await Task.Delay(5);
        Check(!command.IsRunning && calls == 1, "the command must finish and remain re-enterable");
        command.Execute(null);
        await Task.Delay(20);
        Check(calls == 2, "a completed command may run again");

        await using var app = new TempApplication();
        var context = app.Context;
        context.JoinedRoom.BeginJoining(new ServerInfo { Id = 1, IpAddress = "203.0.113.1", Port = 25200 }, false);
        context.JoinedRoom.MarkJoinRequested();
        context.RoomSession.SetHosting(new HostSettings { ServerName = "room" });
        context.LanJoinedRoom.BeginJoining(new LanRoom(System.Net.IPAddress.Parse("203.0.113.2"), "abcdef123456", "lan", 25200,
            new LanRoomPresence("Levels/MP/MP_Arras/MP_Arras", "Conquest0", 1, 64, 60, false, true, false)));
        context.ClearSessions();
        context.JoinedRoom.MarkJoinRequested();
        context.LanJoinedRoom.MarkJoinRequested();
        Check(context.JoinedRoom.Current is null && context.LanJoinedRoom.Current is null &&
              context.RoomSession.Current is null, "clearing sessions must invalidate every delayed request callback");
    }

    private static async Task ApplicationPreferenceCompatibility()
    {
        await using var app = new TempApplication();
        var context = app.Context;
        Check(context.Settings.Theme == LauncherSettings.SystemTheme, "new theme preference defaults to system");
        Check(LauncherSettings.NormalizeTheme(null) == LauncherSettings.SystemTheme &&
              LauncherSettings.NormalizeTheme("unknown") == LauncherSettings.SystemTheme,
            "missing or unknown theme values must fall back to system");
        var legacyPath = Path.Combine(app.Root, "legacy-settings.json");
        File.WriteAllText(legacyPath,
            "{\"language\":\"en-US\",\"bfvPath\":\"\",\"botPluginRepositoryUrl\":\"https://github.com/mkswel/Tonga-Bots\"}");
        var legacy = LauncherSettings.Load(legacyPath);
        Check(legacy.Theme == LauncherSettings.SystemTheme && legacy.Language == LauncherLocalization.English,
            "settings written before the theme field must load with a system default");
        Check(legacy.LaunchMethod == BfvLaunchOptions.DefaultSettingValue, "missing launch method keeps the Steam default");
        context.SetTheme(LauncherSettings.DarkTheme);
        Check(context.SetLanguage(LauncherLocalization.English), "language switch must update the stored preference");
        var reloaded = LauncherSettings.Load(context.Paths.LauncherSettingsPath);
        Check(reloaded.Theme == LauncherSettings.DarkTheme && reloaded.Language == LauncherLocalization.English,
            "theme and language preferences must round-trip through settings.json");
        Check(LauncherLocalization.CurrentLanguage == LauncherLocalization.English, "language switch must be immediate");
        context.SetLanguage(LauncherLocalization.SimplifiedChinese);
        context.SetTheme(LauncherSettings.SystemTheme);
        var profilePath = context.Paths.ServerSettingsProfilePath;
        var changed = context.ServerSettingsProfile.Clone();
        changed.SetBoolean(ServerSettingsCatalog.ByKey["GameSettings.Generic_EnableBoltActionCarbines"], true);
        context.SaveServerSettingsProfile(changed);
        Check(ServerSettingsProfileStore.Load(profilePath) is { } disk &&
              disk.GetBoolean(ServerSettingsCatalog.ByKey["GameSettings.Generic_EnableBoltActionCarbines"]),
            "saving server settings must persist the same profile document");
        await Task.CompletedTask;
    }

    private static async Task ApplicationCatalogExactness()
    {
        var groupChoices = MapChoices.Groups();
        Check(groupChoices.Count == BattlefieldModeCatalog.Groups.Count, "mode group wrappers must cover every group");
        for (var i = 0; i < BattlefieldModeCatalog.Groups.Count; i++)
        {
            var modes = MapChoices.ModesForGroup(i);
            var expectedModes = BattlefieldModeCatalog.Groups[i].Modes;
            Check(modes.Select(choice => choice.Value).SequenceEqual(expectedModes.Select(mode => mode.ModeId)),
                "mode wrapper must preserve exact internal mode ids");
            foreach (var mode in expectedModes)
            {
                var maps = MapChoices.MapsForMode(mode.ModeId);
                Check(maps.Select(choice => choice.Value).SequenceEqual(
                        BattlefieldModeCatalog.MapsForMode(mode.ModeId).Select(map => map.LevelPath)),
                    "map wrapper must preserve exact compatible level paths for " + mode.ModeId);
                Check(mode.ModeId != "Dakar" && maps.All(choice => BattlefieldModeCatalog.IsCompatible(choice.Value, mode.ModeId)),
                    "wrapped modes and maps must remain compatible");
            }
        }
        var previousLanguage = LauncherLocalization.CurrentLanguage;
        try
        {
            LauncherLocalization.SetLanguage(LauncherLocalization.SimplifiedChinese);
            var conquestModes = MapChoices.ModesForGroup(MapChoices.GroupIndexForMode("Conquest0"));
            Check(conquestModes.Count == 1 && conquestModes[0].Value == "Conquest0" &&
                  conquestModes[0].Display == "——",
                "a mode whose localized name repeats its group must display the de-duplicated dash");
            var frontlinesModes = MapChoices.ModesForGroup(MapChoices.GroupIndexForMode("FrontlinesMedium0"));
            Check(frontlinesModes.Any(choice => choice.Value == "Frontlines0" && choice.Display == "——") &&
                  frontlinesModes.Any(choice => choice.Value == "FrontlinesMedium0" && choice.Display == "前线（中型）"),
                "same-name mode de-duplication must preserve every internal mode value");
        }
        finally
        {
            LauncherLocalization.SetLanguage(previousLanguage);
        }
        var firestormModes = new[] { "DakarSolo0", "DakarDuo0", "DakarSquad0" };
        Check(firestormModes.All(mode => BattlefieldModeCatalog.IsSelectableMode(mode)),
            "Firestorm internal mode ids must remain selectable");
        Check(MapChoices.MapsForMode("DakarSolo0").Any(choice => choice.Value == "Dakar/Levels/DK_Norway/DK_Norway"),
            "Firestorm wrapper must preserve the DK_Norway level path");
        var thumbnailAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["MP_Escaut_US"] = "MP_Escaut",
            ["MP_Hannut_US"] = "MP_Hannut",
            ["MP_GOps_Chapter2_Arras"] = "MP_Arras",
            ["MP_WE_Grind_ArcticFjord"] = "MP_ArcticFjord",
            ["MP_WE_Grind_Devastation"] = "MP_Devastation",
            ["MP_WE_Grind_Escaut"] = "MP_Escaut",
            ["MP_WE_Grind_Rotterdam"] = "MP_Rotterdam",
            ["MP_WE_Fortress_Devastation"] = "MP_Devastation",
            ["MP_WE_Fortress_Halfaya"] = "MP_Halfaya"
        };
        var thumbnailIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var map in BattlefieldMapCatalog.SelectableMaps)
        {
            var expectedId = thumbnailAliases.GetValueOrDefault(map.InternalId, map.InternalId);
            Check(MapCatalog.ThumbnailAssetName(map.LevelPath) == expectedId + ".jpg",
                "thumbnail alias mapping is incorrect for " + map.InternalId);
            Check(MapCatalog.ThumbnailAssetName($@"C:\unused\{map.InternalId.ToLowerInvariant()}\") == expectedId + ".jpg",
                "thumbnail alias mapping from a directory path is incorrect for " + map.InternalId);
            thumbnailIds.Add(expectedId + ".jpg");
        }
        Check(thumbnailIds.Count == 21,
            "map thumbnail aliases must reduce the 30 selectable maps to the 21 embedded assets");
        Check(MapCatalog.ThumbnailAssetName("Levels/MP/MP_Unknown/MP_Unknown") == "MP_Unknown.jpg",
            "an unknown map must keep its own thumbnail key without guessing by display name");
        await Task.CompletedTask;
    }

    private static async Task ApplicationMapDisplayNames()
    {
        var previousLanguage = LauncherLocalization.CurrentLanguage;
        try
        {
            LauncherLocalization.SetLanguage(LauncherLocalization.SimplifiedChinese);
            Check(MapCatalog.DisplayName("Levels/MP/MP_Escaut/MP_Escaut") == "扭曲钢铁" &&
                  MapCatalog.DisplayName("Live/FactionSwap/MP_Escaut_US/MP_Escaut_US") == "扭曲钢铁 （美军）" &&
                  MapCatalog.DisplayName("MP_Escaut_US") == "扭曲钢铁 （美军）",
                "US faction-swap levels must be distinguished by the localized US suffix");
            Check(MapCatalog.DisplayName("Season1/Levels/MP/MP_Hannut/MP_Hannut") == "战车风暴" &&
                  MapCatalog.DisplayName("Live/FactionSwap/MP_Hannut_US/MP_Hannut_US") == "战车风暴 （美军）",
                "Panzerstorm's US variant must carry the US suffix");
            Check(MapCatalog.DisplayName("Levels/MP/MP_Arras/MP_Arras") == "阿拉斯" &&
                  MapCatalog.DisplayName("WeeklyExperiences/Levels/MP/MP_GOps_Chapter2_Arras/MP_GOps_Chapter2_Arras") == "阿拉斯 （大规模行动）",
                "Grand Operations Arras must carry the localized Grand Operations suffix");
            Check(MapCatalog.DisplayName("Levels/MP/MP_Devastation/MP_Devastation") == "荒废之地" &&
                  MapCatalog.DisplayName("MP_WE_Grind_Devastation") == "荒废之地 （每周体验）" &&
                  MapCatalog.DisplayName("WeeklyExperiences/Levels/MP/MP_WE_Grind_Rotterdam/MP_WE_Grind_Rotterdam") == "鹿特丹 （每周体验）" &&
                  MapCatalog.DisplayName("WeeklyExperiences/Levels/MP/MP_WE_Fortress_Devastation/MP_WE_Fortress_Devastation") == "荒废之地 （每周体验）" &&
                  MapCatalog.DisplayName("MP_WE_Fortress_Halfaya") == "岩漠 （每周体验）",
                "Weekly Experience levels must carry the localized Weekly Experience suffix");
            var conquestMaps = MapChoices.MapsForMode("Conquest0");
            Check(conquestMaps.Count(choice => choice.Display == "扭曲钢铁") == 1 &&
                  conquestMaps.Count(choice => choice.Display == "扭曲钢铁 （美军）") == 1 &&
                  conquestMaps.Count(choice => choice.Display == "战车风暴") == 1 &&
              conquestMaps.Count(choice => choice.Display == "战车风暴 （美军）") == 1,
                "map choices must expose distinct US variant labels for duplicated map titles");
            Check(conquestMaps.Skip(conquestMaps.Count - 4).Select(choice => choice.Display).SequenceEqual(new[]
                {
                    "纳尔维克 （每周体验）", "荒废之地 （每周体验）",
                    "扭曲钢铁 （每周体验）", "鹿特丹 （每周体验）"
                }),
                "the Grind maps must be appended to the end of the Conquest map choices as weekly experiences");
            var breakthroughMaps = MapChoices.MapsForMode("Breakthrough0");
            Check(breakthroughMaps.Skip(breakthroughMaps.Count - 2).Select(choice => choice.Display).SequenceEqual(new[]
                {
                    "荒废之地 （每周体验）", "岩漠 （每周体验）"
                }),
                "the Fortress maps must be appended to the end of the Breakthrough map choices as weekly experiences");
            Check(MapChoices.MapsForMode("TeamDeathMatch0").All(choice => !choice.Display.Contains("每周体验")) &&
                  MapChoices.MapsForMode("Domination0").All(choice => !choice.Display.Contains("每周体验")),
                "weekly experience maps must not leak into unrelated game modes");
            var finalStandMaps = MapChoices.MapsForMode("FinalStand0");
            Check(finalStandMaps.Count(choice => choice.Display == "阿拉斯") == 1 &&
                  finalStandMaps.Count(choice => choice.Display == "阿拉斯 （大规模行动）") == 1,
                "Grand Operations Arras must be distinguishable from standard Arras in the map choices");

            LauncherLocalization.SetLanguage(LauncherLocalization.English);
            Check(MapCatalog.DisplayName("MP_Escaut_US") == "Twisted Steel (US)" &&
                  MapCatalog.DisplayName("MP_Hannut_US") == "Panzerstorm (US)" &&
                  MapCatalog.DisplayName("MP_Escaut") == "Twisted Steel",
                "the US variant suffix must use the English localization");
            Check(MapCatalog.DisplayName("MP_GOps_Chapter2_Arras") == "Arras (Grand Operations)" &&
                  MapCatalog.DisplayName("MP_WE_Grind_Devastation") == "Devastation (Weekly Experience)" &&
                  MapCatalog.DisplayName("MP_WE_Fortress_Halfaya") == "Hamada (Weekly Experience)",
                "the Grand Operations and Weekly Experience suffixes must use the English localization");
        }
        finally
        {
            LauncherLocalization.SetLanguage(previousLanguage);
        }
        await Task.CompletedTask;
    }

    private static async Task ApplicationUpdateFilePolicy()
    {
        Check(LauncherUpdatePackage.IsUserManagedPath("settings.json") &&
              LauncherUpdatePackage.IsUserManagedPath("launcher.log") &&
              LauncherUpdatePackage.IsUserManagedPath("update-result.json"),
            "self-update must never overwrite user configuration or logs");
        var runtimeFiles = new[]
        {
            "TongaPilotLauncher.exe", "Tonga.dll", "runtime/Tonga.dll",
            "runtime/app/TongaPilotLauncher.exe", "runtime/app/TongaPilotLauncher.pri",
            "runtime/app/Assets/launcher-icon.ico", "resources.pri", "Microsoft.UI.Xaml.dll",
            "runtimes/win-x64/native/Microsoft.ui.xaml.dll"
        };
        Check(runtimeFiles.All(path => LauncherUpdatePackage.IsSafeRelativePath(path) &&
                                       !LauncherUpdatePackage.IsUserManagedPath(path)),
            "nested WinUI runtime files must be valid updater payload paths");
        Check(!LauncherUpdatePackage.IsSafeRelativePath("../settings.json") &&
              !LauncherUpdatePackage.IsSafeRelativePath("/absolute.dll") &&
              !LauncherUpdatePackage.IsSafeRelativePath("C:/absolute.dll"),
            "update paths must still reject traversal and rooted paths");
        await Task.CompletedTask;
    }

    private static async Task ApplicationLanCloseCleanup()
    {
        var session = new LanRoomSession();
        var hud = ServerSettingsCatalog.ByKey["GameSettings.EnableHUD"];
        var carriedRules = ServerSettingsProfile.CreateDefault();
        carriedRules.SetBoolean(hud, false);
        var snapshot = new LanRoomSnapshot(new HostSettings { ServerName = "lan", Level = "Levels/MP/MP_Arras/MP_Arras" },
            "abcdef123456", "LL1/203.0.113.9/abcdef123456", "NIC", "203.0.113.9", 25200)
            { Rules = carriedRules };
        session.SetHosting(snapshot, () => throw new InvalidOperationException("broadcast stop failed"));
        Check(session.Current?.Rules.GetBoolean(hud) == false &&
              !ReferenceEquals(session.Current.Rules, carriedRules),
            "the LAN host session must retain its own sent rule snapshot");
        carriedRules.SetBoolean(hud, true);
        Check(session.Current?.Rules.GetBoolean(hud) == false,
            "mutating the caller rule profile must not change the LAN host snapshot");
        var updatedRules = ServerSettingsProfile.CreateDefault();
        updatedRules.SetBoolean(hud, true);
        session.UpdateHosting(new HostSettings { ServerName = "lan2", Level = "Levels/MP/MP_Arras/MP_Arras" }, updatedRules);
        Check(session.Current?.Rules.GetBoolean(hud) == true && session.Current.Settings.ServerName == "lan2",
            "updating a LAN room must replace its broadcast rule snapshot");
        var threw = false;
        try { session.RequestClose(); }
        catch (InvalidOperationException) { threw = true; }
        Check(threw, "the close callback failure must be observable");
        Check(session.Current is null, "LAN session state must still be cleared when the close callback fails");
        session.SetHosting(snapshot, () => true);
        Check(session.RequestClose() && session.Current is null, "a normal LAN close must stop and clear the session");
        await Task.CompletedTask;
    }

    private static async Task ApplicationRoomMapMemory()
    {
        await using var app = new TempApplication();
        var context = app.Context;
        var room = context.RoomProfile.Clone();
        room.ServerName = "Remember Room";
        room.Level = "Levels/MP/MP_Rotterdam/MP_Rotterdam";
        room.Mode = "Conquest0";
        room.TickRate = 144;
        room.DisablePreRound = false;
        room.IsSpectator = true;
        room.UseProxy = true;
        context.SaveRoomProfile(room);

        context.RememberRoomMap("Levels/MP/MP_Arras/MP_Arras", "Conquest0");
        Check(context.RoomProfile.Level == "Levels/MP/MP_Arras/MP_Arras" &&
              context.RoomProfile.Mode == "Conquest0",
            "remembering a room map must update the in-memory defaults");
        var reloaded = LauncherRoomProfileStore.Load(context.Paths.RoomProfilePath)!;
        Check(reloaded.Level == "Levels/MP/MP_Arras/MP_Arras" &&
              reloaded.Mode == "Conquest0",
            "remembering a room map must persist level and mode to room.json");
        Check(reloaded.ServerName == "Remember Room" && reloaded.TickRate == 144 &&
              !reloaded.DisablePreRound && reloaded.IsSpectator && reloaded.UseProxy,
            "remembering a room map must preserve the other room defaults");
        context.ResetMapRotationToDefault();
        Check(context.MapRotation.Snapshot.Current.Level == "Levels/MP/MP_Arras/MP_Arras" &&
              context.MapRotation.Snapshot.Current.Mode == "Conquest0" &&
              context.MapRotation.Snapshot.Current.NormalizedRounds == 1 &&
              context.MapRotation.Queue.Count == 0,
            "resetting the rotation must restore the remembered room map without the queue");

        context.RememberRoomMap("Levels/MP/MP_Rotterdam/MP_Rotterdam", "Conquest0", false);
        reloaded = LauncherRoomProfileStore.Load(context.Paths.RoomProfilePath)!;
        Check(reloaded.Level == "Levels/MP/MP_Rotterdam/MP_Rotterdam" &&
              reloaded.Mode == "Conquest0" && !reloaded.UseProxy &&
              reloaded.TickRate == 144 && reloaded.IsSpectator,
            "an explicit proxy update must preserve the other room defaults");

        var before = File.ReadAllText(context.Paths.RoomProfilePath);
        var rejected = false;
        try
        {
            context.RememberRoomMap("Levels/MP/MP_Arras/MP_Arras", "DakarSquad0");
        }
        catch (ArgumentException)
        {
            rejected = true;
        }
        Check(rejected && File.ReadAllText(context.Paths.RoomProfilePath) == before,
            "an incompatible map and mode must not change the saved room defaults");
        await Task.CompletedTask;
    }

    private static async Task ApplicationReturnToStartClosesGame()
    {
        const string title = "返回启动页并关闭游戏？";
        const string message =
            "将关闭由本次启动器启动的 Battlefield V，未保存的游戏进度可能丢失。\n\n" +
            "游戏无响应时会被强制结束；当前房间和房主控制也会结束。\n\n" +
            "不会结束 Steam 或 EAAC 服务。";
        const string failure = "无法关闭 Battlefield V。启动器将保持在当前页面，请手动退出游戏后重试。";
        var previousLanguage = LauncherLocalization.CurrentLanguage;
        try
        {
            LauncherLocalization.SetLanguage(LauncherLocalization.SimplifiedChinese);

            var cancelledDialogs = new FakeDialogs { ConfirmResult = false };
            var shutdownCalls = 0;
            var cancelled = await ReturnToStartFlow.ConfirmAndCloseTrackedGameAsync(
                cancelledDialogs,
                () =>
                {
                    shutdownCalls++;
                    return Task.FromResult(new BfvShutdownResult(BfvShutdownOutcome.ClosedGracefully));
                });
            Check(!cancelled && shutdownCalls == 0 && cancelledDialogs.ProgressCalls.Count == 0,
                "cancelling the return-to-start confirmation must not close the game or show progress");
            Check(cancelledDialogs.ConfirmCalls.Count == 1 &&
                  cancelledDialogs.ConfirmCalls[0] == new FakeDialogs.ConfirmRequest(
                      title, message, "关闭游戏并返回", "取消", true),
                "return-to-start must use the dangerous close-game confirmation copy");

            var successDialogs = new FakeDialogs();
            shutdownCalls = 0;
            var closed = await ReturnToStartFlow.ConfirmAndCloseTrackedGameAsync(
                successDialogs,
                () =>
                {
                    shutdownCalls++;
                    return Task.FromResult(new BfvShutdownResult(BfvShutdownOutcome.Terminated));
                });
            Check(closed && shutdownCalls == 1 &&
                  successDialogs.ProgressCalls.SequenceEqual(new[] { "正在关闭游戏…" }) &&
                  successDialogs.Messages.Count == 0,
                "a confirmed return-to-start must close the tracked game behind the progress dialog");

            var failedDialogs = new FakeDialogs();
            shutdownCalls = 0;
            var failed = await ReturnToStartFlow.ConfirmAndCloseTrackedGameAsync(
                failedDialogs,
                () =>
                {
                    shutdownCalls++;
                    return Task.FromResult(new BfvShutdownResult(BfvShutdownOutcome.Failed, "denied"));
                });
            Check(!failed && shutdownCalls == 1 &&
                  failedDialogs.ProgressCalls.SequenceEqual(new[] { "正在关闭游戏…" }) &&
                  failedDialogs.Messages.SequenceEqual(new[] { "无法关闭游戏: " + failure }),
                "a failed game close must stay on the current page and show the actionable warning");
        }
        finally
        {
            LauncherLocalization.SetLanguage(previousLanguage);
        }
    }

    private static async Task ApplicationModManagementWaitsForGameExit()
    {
        const string confirmTitle = "前往 MOD 管理";
        const string confirmMessage =
            "需要关闭本次启动器跟踪的 Battlefield V 并返回启动页。未保存的游戏进度可能丢失。关闭后请在 MOD 管理页安装与房主一致的内容，并重新启动游戏。";
        const string confirmAction = "关闭游戏并继续";
        const string progressTitle = "正在关闭游戏…";
        const string progressMessage = "正在等待 Battlefield V 退出，请稍候。";
        const string closeFailure = "无法关闭本次启动器跟踪的 Battlefield V。请手动退出游戏后重试。";
        const string stillRunning = "游戏仍在运行。请完全退出 Battlefield V 后再重试。";
        var previousLanguage = LauncherLocalization.CurrentLanguage;
        try
        {
            LauncherLocalization.SetLanguage(LauncherLocalization.SimplifiedChinese);

            var cancelledDialogs = new FakeDialogs { ConfirmResult = false };
            var shutdownCalls = 0;
            var waitCalls = 0;
            var cancelled = await ReturnToModManagementFlow.ConfirmCloseAndWaitForExitAsync(
                cancelledDialogs,
                () =>
                {
                    shutdownCalls++;
                    return Task.FromResult(new BfvShutdownResult(BfvShutdownOutcome.ClosedGracefully));
                },
                () =>
                {
                    waitCalls++;
                    return Task.FromResult(true);
                });
            Check(!cancelled && shutdownCalls == 0 && waitCalls == 0 &&
                  cancelledDialogs.ProgressCalls.Count == 0 && cancelledDialogs.ConfirmCalls.Count == 1 &&
                  cancelledDialogs.ConfirmCalls[0] == new FakeDialogs.ConfirmRequest(
                      confirmTitle, confirmMessage, confirmAction, "取消", true),
                "cancelling the MOD management confirmation must not close the game or show progress");

            var failedDialogs = new FakeDialogs();
            shutdownCalls = 0;
            waitCalls = 0;
            var failed = await ReturnToModManagementFlow.ConfirmCloseAndWaitForExitAsync(
                failedDialogs,
                () =>
                {
                    shutdownCalls++;
                    return Task.FromResult(new BfvShutdownResult(BfvShutdownOutcome.Failed, "denied"));
                },
                () =>
                {
                    waitCalls++;
                    return Task.FromResult(true);
                });
            Check(!failed && shutdownCalls == 1 && waitCalls == 0 &&
                  failedDialogs.ProgressCalls.SequenceEqual(new[] { progressTitle }) &&
                  failedDialogs.ProgressMessages.SequenceEqual(new[] { progressMessage }) &&
                  failedDialogs.Messages.SequenceEqual(new[] { confirmTitle + ": " + closeFailure }),
                "a failed game close must stay on the LAN MOD list and show the close warning");

            var runningDialogs = new FakeDialogs();
            shutdownCalls = 0;
            waitCalls = 0;
            var stillRunningResult = await ReturnToModManagementFlow.ConfirmCloseAndWaitForExitAsync(
                runningDialogs,
                () =>
                {
                    shutdownCalls++;
                    return Task.FromResult(new BfvShutdownResult(BfvShutdownOutcome.Terminated));
                },
                () =>
                {
                    waitCalls++;
                    return Task.FromResult(false);
                });
            Check(!stillRunningResult && shutdownCalls == 1 && waitCalls == 1 &&
                  runningDialogs.ProgressCalls.SequenceEqual(new[] { progressTitle }) &&
                  runningDialogs.Messages.SequenceEqual(new[] { confirmTitle + ": " + stillRunning }),
                "the MOD management transition must not continue while a BFV process is still running");

            var successDialogs = new FakeDialogs();
            shutdownCalls = 0;
            waitCalls = 0;
            var success = await ReturnToModManagementFlow.ConfirmCloseAndWaitForExitAsync(
                successDialogs,
                () =>
                {
                    shutdownCalls++;
                    return Task.FromResult(new BfvShutdownResult(BfvShutdownOutcome.ClosedGracefully));
                },
                () =>
                {
                    waitCalls++;
                    return Task.FromResult(true);
                });
            Check(success && shutdownCalls == 1 && waitCalls == 1 &&
                  successDialogs.ProgressCalls.SequenceEqual(new[] { progressTitle }) &&
                  successDialogs.ProgressMessages.SequenceEqual(new[] { progressMessage }) &&
                  successDialogs.Messages.Count == 0,
                "the MOD management transition must wait for the game process to exit behind the close progress dialog");
        }
        finally
        {
            LauncherLocalization.SetLanguage(previousLanguage);
        }
    }

    private static async Task ApplicationBotInstallActionLabel()
    {
        await using var app = new TempApplication();
        using var service = new BotPluginService(app.Context);
        await service.RefreshLocalStateAsync();
        Check(!service.IsInstalled && service.InstallActionLabel == "安装人机插件",
            "a fresh launcher profile must label the bot action as install");

        app.Context.SetLanguage(LauncherLocalization.English);
        Check(service.InstallActionLabel == "Install bot plugin",
            "the bot install action label must localize immediately");
        app.Context.SetLanguage(LauncherLocalization.SimplifiedChinese);

        var bundle = Path.Combine(app.Root, "bot-bundle");
        var instance = Path.Combine(app.Root, "game-instance");
        Directory.CreateDirectory(instance);
        WritePluginFixture(bundle, "require('LauncherBridge').Install(BotManager)",
            "function Commands.SaveBehavior() end", includeIntegration: true);
        var identity = new BotPluginInstallIdentity(
            new string('a', 40), new string('b', 64), "fixture", "1.4.0", DateTimeOffset.UtcNow);
        BotPluginInstaller.Install(bundle, instance, identity);
        app.Context.Settings.BotServerInstancePath = instance;
        await service.RefreshLocalStateAsync();
        Check(service.IsInstalled && service.InstallActionLabel == "更新人机插件",
            "an installed bot plugin must switch the top action label to update");
        Check(service.PluginCompatibilityText.Contains("Bot 服从服务器设置", StringComparison.Ordinal),
            "the bot install status reports protocol capabilities that cannot be verified");

        app.Context.SetLanguage(LauncherLocalization.English);
        Check(service.InstallActionLabel == "Update bot plugin",
            "the installed bot action label must localize immediately");
        Check(service.PluginCompatibilityText.Contains("Bot follows server rules", StringComparison.Ordinal),
            "the bot compatibility warning localizes immediately");
        app.Context.SetLanguage(LauncherLocalization.SimplifiedChinese);
        app.Context.Settings.BotPluginBranch = "dev/bot-branch";
        await service.RefreshLocalStateAsync();
        if (BotPluginBranchPolicy.AllowSelection)
        {
            Check(service.ShowBranch && service.BranchBadgeText == "分支 dev/bot-branch",
                "Debug bot service exposes the selected branch badge");
            app.Context.SetLanguage(LauncherLocalization.English);
            Check(service.BranchBadgeText == "Branch dev/bot-branch",
                "the bot branch badge must localize immediately");
            app.Context.SetLanguage(LauncherLocalization.SimplifiedChinese);
        }
        else
        {
            Check(!service.ShowBranch && service.BranchBadgeText.Length == 0,
                "Release bot service hides the branch badge");
        }
    }

    private static async Task ApplicationUpdateNotesFollowLanguage()
    {
        var app = new TempApplication();
        try
        {
            var runtimeHash = new string('A', 64);
            var assetHash = new string('B', 64);
            var manifestJson = BuildLauncherUpdateManifestJson(
                "1.0.1", "v1.0.1", runtimeHash, assetHash, "中文说明",
                notesI18nJson: "{\"zh-CN\":\"中文说明\",\"en-US\":\"English notes\"}");
            var manifest = LauncherReleaseManifest.Parse(manifestJson);
            var repository = LauncherUpdateRepository.Default;
            var entry = new LauncherUpdateCacheEntry(
                repository.Url, manifest, manifestJson, new DateTimeOffset(2026, 12, 26, 8, 30, 0, TimeSpan.Zero),
                "\"manifest-language-test\"", DateTimeOffset.UtcNow);
            Directory.CreateDirectory(Path.GetDirectoryName(app.Context.Paths.LauncherUpdateCachePath)!);
            Check(LauncherUpdateCache.TrySave(app.Context.Paths.LauncherUpdateCachePath, entry),
                "the language-switch test needs a cached manifest");

            using var update = new LauncherUpdateService(app.Context);
            Check(update.NotesDocument.PlainText == "中文说明" && update.HasNotes &&
                  update.FallbackNotice.Length == 0,
                "cached release notes should start in the current Chinese UI language");

            app.Context.SetLanguage(LauncherLocalization.English);
            Check(update.NotesDocument.PlainText == "English notes" && update.FallbackNotice.Length == 0,
                "switching to English should re-select cached localized notes without refetching");

            app.Context.SetLanguage(LauncherLocalization.SimplifiedChinese);
            Check(update.NotesDocument.PlainText == "中文说明",
                "switching back to Chinese should restore the cached Chinese notes");

            await update.OpenNotesLinkAsync("javascript:alert(1)");
            await update.OpenNotesLinkAsync("/relative/path");
            Check(app.Dialogs.OpenedUrls.Count == 0,
                "release-note links must reject non-HTTP and relative destinations");
            await update.OpenNotesLinkAsync("https://example.com/release-notes?a=1");
            Check(app.Dialogs.OpenedUrls.Count == 1 &&
                  app.Dialogs.OpenedUrls[0] == "https://example.com/release-notes?a=1",
                "a validated release-note link should open through the dialog service");
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    private static async Task ApplicationReleasePageDoesNotDependOnManifest()
    {
        await using var app = new TempApplication();
        using var update = new LauncherUpdateService(app.Context);

        Check(update.LatestVersionText == "—",
            "the release-page fallback test should start without a cached or fetched manifest");
        Check(update.CanOpenRelease,
            "the release page must be available even when no manifest has been loaded");

        await update.OpenReleaseAsync();
        Check(app.Dialogs.OpenedUrls.Count == 1 &&
              app.Dialogs.OpenedUrls[0] == LauncherUpdateRepository.Default.ReleasesUrl,
            "the manifest-independent release action must open the configured repository's releases list");
    }

    private static async Task ApplicationLauncherUpdateUsesCnbMirror()
    {
        await using var app = new TempApplication();
        var primary = LauncherUpdateRepository.Default;
        var mirror = LauncherUpdateRepository.DefaultCnbMirror;
        var manifestJson = BuildLauncherUpdateManifestJson(
            "1.4.0", "v1.4.0", new string('A', 64), new string('B', 64), "cached mirror notes");
        var refs = BuildGitRefAdvertisement(
            ("1111111111111111111111111111111111111111", "refs/heads/main"),
            ("2222222222222222222222222222222222222222", "refs/tags/v1.4.0"));
        var requests = new List<string>();
        var handler = new StubHandler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            requests.Add(uri);
            if (uri == primary.ManifestUrl)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            if (uri == mirror.TagsRefsUrl)
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(refs, Encoding.ASCII, "application/x-git-upload-pack-advertisement")
                };
            if (uri == mirror.ManifestUrlForTag("v1.4.0"))
                return JsonResponse(manifestJson);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using (var http = new HttpClient(handler))
        using (var update = new LauncherUpdateService(app.Context, http))
        {
            await update.CheckAsync();
            Check(update.LatestVersionText == "v1.4.0" &&
                  update.IsUsingMirror &&
                  update.SourceLabel == "CNB 镜像 · OldCat-CN/Tonga-Pilot" &&
                  requests.Count(uri => uri == primary.ManifestUrl) == 1 &&
                  requests.Contains(mirror.TagsRefsUrl) &&
                  requests.Contains(mirror.ManifestUrlForTag("v1.4.0")),
                "a failed GitHub launcher check should use the configured CNB mirror and expose its source");
            await update.OpenReleaseAsync();
            Check(app.Dialogs.OpenedUrls.LastOrDefault() == mirror.ReleasesUrl,
                "the release-page action should follow the source that actually supplied the manifest");
        }

        var boundaryRequests = new List<string>();
        var boundaryHandler = new StubHandler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            boundaryRequests.Add(uri);
            if (uri == primary.ManifestUrl)
                return JsonResponse("{");
            return JsonResponse(manifestJson);
        });
        using var boundaryHttp = new HttpClient(boundaryHandler);
        using var boundary = new LauncherUpdateService(app.Context, boundaryHttp);
        await boundary.CheckAsync();
        Check(!boundary.IsUsingMirror &&
              boundaryRequests.Count == 1 &&
              boundaryRequests[0] == primary.ManifestUrl,
            "a malformed primary manifest should fail closed instead of falling back to another source");
    }

    private static async Task ApplicationOnlineJoinRefreshUsesLatestPassword()
    {
        var requests = new List<string>();
        var handler = new StubHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            requests.Add(path);
            if (path.EndsWith("/7", StringComparison.Ordinal))
            {
                return JsonResponse(
                    "{\"data\":{\"id\":7,\"name\":\"Fresh\",\"password\":true," +
                    "\"ipAddress\":\"203.0.113.7\",\"port\":25200," +
                    "\"rotation\":[{\"map\":\"Levels/MP/MP_Arras/MP_Arras\"}]}}");
            }
            if (path.EndsWith("/8", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var api = new TongaApiClient(http, new Uri("https://api.test/"));
        var cached = new ServerInfo { Id = 7, Name = "Stale", Password = false };

        var refreshed = await JoinFlows.RefreshOnlineServerAsync(api, cached.Id);
        Check(refreshed.Status == OnlineServerRefreshStatus.Available &&
              refreshed.Server is { Id: 7, Password: true } &&
              requests.Count == 1 && requests[0].EndsWith("/7", StringComparison.Ordinal),
            "joining must read the latest room detail instead of reusing the cached password flag");

        var unavailable = await JoinFlows.RefreshOnlineServerAsync(api, 8);
        Check(unavailable.Status == OnlineServerRefreshStatus.Unavailable && unavailable.Server is null,
            "a missing room must stop the join flow before prompting");

        var failed = await JoinFlows.RefreshOnlineServerAsync(api, 9);
        Check(failed.Status == OnlineServerRefreshStatus.Failed && failed.Server is null &&
              !string.IsNullOrWhiteSpace(failed.Error),
            "a failed room refresh must be reported instead of falling back to the cached password flag");
    }

    private static Task ApplicationOnlineRoomDetailRequestGate()
    {
        var gate = new OnlineRoomDetailRequestGate();
        var firstRoom = gate.Begin(1);
        Check(gate.IsCurrent(firstRoom, 1), "the newest room detail request must be accepted");
        gate.Cancel();
        Check(!gate.IsCurrent(firstRoom, 1), "a cancelled room detail request must be rejected");

        var staleRequest = gate.Begin(1);
        var currentRequest = gate.Begin(2);
        Check(!gate.IsCurrent(staleRequest, 1) &&
              gate.IsCurrent(currentRequest, 2) &&
              !gate.IsCurrent(currentRequest, 1),
            "a late response from a previously selected room must not replace the current room");
        return Task.CompletedTask;
    }

    private static async Task ApplicationModCatalogDetailLifecycle()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilotModDetails-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new AppPaths(
                Path.Combine(root, "roaming"),
                Path.Combine(root, "local"),
                Path.Combine(root, "app"),
                Path.Combine(root, "data"));
            Directory.CreateDirectory(paths.BaseDirectory);
            var dataDirectory = Path.Combine(AppContext.BaseDirectory, "TestData");
            var snapshot = ModCatalogReader.Parse(
                await File.ReadAllTextAsync(Path.Combine(dataDirectory, "mod-catalog-index.json")));
            var catalogMod = snapshot.Mods.Single(mod => mod.Id == "uv-vehicles");
            var catalogArtifact = catalogMod.Artifacts.Single();
            var detail = ModCatalogDetailSnapshot.Create(snapshot, catalogMod, catalogArtifact);
            Check(detail.Name.Chinese == "01 UV Vehicles and Equipment V3" &&
                  detail.Category.Chinese == "载具" &&
                  detail.Dependencies.Any(item =>
                      item.Kind == "recommends" && item.Name.Chinese == "02 UV Appearance and Ammo HUD V3") &&
                  detail.ArtifactId == catalogArtifact.Id &&
                  detail.Sha256 == catalogArtifact.Sha256 &&
                  detail.Revision == snapshot.Revision,
                "the catalog detail snapshot must preserve localized display fields and artifact identity");

            var sourceDirectory = Path.Combine(root, "source");
            Directory.CreateDirectory(sourceDirectory);
            var packagePath = Path.Combine(sourceDirectory, "vehicles-v3.fbmod");
            WriteModPackage(packagePath, 5, catalogMod.Name.Chinese, "Tester", "Vehicles", "v3",
                "descriptor-v3", string.Empty, "payload-v3");
            var packageBytes = await File.ReadAllBytesAsync(packagePath);
            var packageHash = Convert.ToHexString(SHA256.HashData(packageBytes)).ToLowerInvariant();
            var packageSize = packageBytes.LongLength;
            var exactDetail = detail with
            {
                Sha256 = packageHash,
                Size = packageSize,
                FileName = Path.GetFileName(packagePath)
            };
            Check(ModCatalogDetailStore.TrySave(paths.ModCatalogDetailsDirectory, exactDetail) &&
                  ModCatalogDetailStore.TryLoad(paths.ModCatalogDetailsDirectory, packageHash) is { } stored &&
                  stored.ModId == detail.ModId &&
                  stored.Summary.Chinese == detail.Summary.Chinese &&
                  stored.Dependencies.Count == detail.Dependencies.Count &&
                  stored.CompatibilityVersion == ModCatalogDetailSnapshot.CurrentCompatibilityVersion &&
                  stored.Relations.Count == detail.Relations.Count &&
                  stored.Relations.Any(relation => relation.Kind == "recommends"),
                "the exact-version detail snapshot must round-trip through its content-addressed store");

            var mods = new ModManagerService(paths);
            var imported = mods.ImportVerified(packagePath, packageHash, packageSize, exactDetail);
            Check(imported.Outcome == ModCatalogImportOutcome.Imported &&
                  imported.Mod.Version == "3.0.0" &&
                  imported.Mod.CatalogOrigin is
                  {
                        ModId: "uv-vehicles",
                        ArtifactId: "vehicles",
                        Version: "3.0.0",
                        SnapshotRevision: var revision
                  } &&
                  revision == snapshot.Revision &&
                  imported.Mod.CatalogOrigin.ArtifactSha256 == packageHash,
                "a verified catalog package must keep its catalog origin and normalized catalog version in the local plugin record");

            var detailService = new ModCatalogDetailService(paths);
            Check(detailService.Find(imported.Mod)?.Sha256 == packageHash &&
                  detailService.CreatePresentation(imported.Mod) is
                  {
                        Title: "01 UV Vehicles and Equipment V3",
                        StateText: "尚未安装"
                  } details &&
                  details.Badges.Any(item => item.Text == "插件库") &&
                  details.Dependencies.Any(item => item.Label == "建议搭配") &&
                  details.TechnicalFacts.Any(item => item.Label == "SHA-256") &&
                  details.SourceUrl == catalogMod.SourceUrl,
                "catalog-origin details must render from the matching snapshot without network access");

            var previousLanguage = LauncherLocalization.CurrentLanguage;
            var resolvedDetail = detailService.Find(imported.Mod);
            LauncherLocalization.SetLanguage(LauncherLocalization.SimplifiedChinese);
            Check(ModTitleResolver.Resolve(imported.Mod, resolvedDetail) == catalogMod.Name.Chinese,
                "MOD management must prefer the verified catalog title in the current language");
            LauncherLocalization.SetLanguage(LauncherLocalization.English);
            Check(ModTitleResolver.Resolve(imported.Mod, resolvedDetail) == catalogMod.Name.English,
                "the verified catalog title must follow an immediate language switch");
            LauncherLocalization.SetLanguage(previousLanguage);
            var packageTitleOnly = new InstalledMod
            {
                Name = "package-title-only.fbmod",
                Title = "Package title"
            };
            Check(ModTitleResolver.Resolve(packageTitleOnly, null) == "Package title" &&
                  ModTitleResolver.Resolve(new InstalledMod { Name = "package-title-only.fbmod" }, null) ==
                      "package-title-only.fbmod",
                "MOD management must fall back to the package title and then the file name without catalog metadata");

            var launch = new ModLaunchSession();
            launch.SetKnown(ModManifest.Create(new[]
            {
                ModManifestEntry.Create("Raw Snapshot Title", "Tester", "3.0.0", packageHash)
            }));
            var views = new ModReadOnlyViewService(
                paths,
                mods,
                new ModBuildService(paths, new LauncherLog(paths.LauncherLogPath)),
                launch);
            LauncherLocalization.SetLanguage(LauncherLocalization.SimplifiedChinese);
            Check(views.GetAppliedMods(allowActiveBuildFallback: false).Entries.Single().Title ==
                      catalogMod.Name.Chinese &&
                  views.DescribeEntry(
                      launch.Current!.Entries.Single(), 1, AppliedModEntryOrigin.HostManifest).Title ==
                      catalogMod.Name.Chinese &&
                  views.ResolveListTitle(packageHash, "Raw Host Title") == catalogMod.Name.Chinese,
                "Current MODs and LAN MOD lists must prefer the verified catalog title over raw snapshot or host titles");
            LauncherLocalization.SetLanguage(LauncherLocalization.English);
            Check(views.GetAppliedMods(allowActiveBuildFallback: false).Entries.Single().Title ==
                      catalogMod.Name.English &&
                  views.ResolveListTitle(packageHash, "Raw Host Title") == catalogMod.Name.English &&
                  views.ResolveListTitle(new string('0', 64), "Raw Package Title") == "Raw Package Title",
                "read-only MOD lists must follow the interface language and fall back when no exact catalog metadata matches");
            LauncherLocalization.SetLanguage(previousLanguage);

            Check(ModCatalogDetailStore.TrySave(
                      paths.ModCatalogDetailsDirectory,
                      exactDetail with { Version = "9.9.9" }) &&
                  detailService.Find(imported.Mod) is null &&
                  ModTitleResolver.Resolve(imported.Mod, null) == imported.Mod.Title,
                "a detail snapshot that does not match the recorded catalog version must not be shown or supply a list title");
            ModCatalogDetailStore.TrySave(paths.ModCatalogDetailsDirectory, exactDetail);

            var reloaded = new ModManagerService(paths).Mods.Single(mod => mod.Id == imported.Mod.Id);
            Check(reloaded.CatalogOrigin is not null &&
                  new ModCatalogDetailService(paths).Find(reloaded) is not null,
                "catalog origin and exact-version details must survive a profile reload");

            var newerPath = Path.Combine(sourceDirectory, "vehicles-v31.fbmod");
            WriteModPackage(newerPath, 5, catalogMod.Name.Chinese, "Tester", "Vehicles", "v3.1",
                "descriptor-v31", string.Empty, "payload-v31");
            var newerBytes = await File.ReadAllBytesAsync(newerPath);
            var newerHash = Convert.ToHexString(SHA256.HashData(newerBytes)).ToLowerInvariant();
            var newerSize = newerBytes.LongLength;
            var newerDetail = exactDetail with
            {
                Version = "3.1.0",
                Revision = new string('b', 64),
                Sha256 = newerHash,
                Size = newerSize,
                FileName = Path.GetFileName(newerPath)
            };
            var newer = mods.ImportVerified(newerPath, newerHash, newerSize, newerDetail).Mod;
            mods.ApplyUpdate(imported.Mod.Id, newer.Id);
            var updated = new ModManagerService(paths).Mods.Single(mod => mod.Id == imported.Mod.Id);
            Check(updated.CatalogOrigin?.Version == "3.1.0" &&
                  updated.Version == "3.1.0" &&
                  updated.CatalogOrigin.ArtifactSha256 == newerHash &&
                  new ModCatalogDetailService(paths).Find(updated)?.Version == "3.1.0",
                "applying a catalog update must carry the newer artifact's origin and detail snapshot");

            var manualPath = Path.Combine(sourceDirectory, "manual.fbmod");
            WriteModPackage(manualPath, 5, "Manual Local Plugin", "Tester", "Gameplay", "1.0.0",
                "manual", string.Empty, "manual-payload");
            var manual = mods.Import(new[] { manualPath });
            var manualMod = mods.Mods.Single(mod => mod.Title == "Manual Local Plugin");
            Check(manual.Added == 1 &&
                  manualMod.CatalogOrigin is null &&
                  new ModCatalogDetailService(paths).Find(manualMod) is null,
                "a manually imported FBMod must never receive catalog details");

            WriteModPackage(updated.FilePath, 5, catalogMod.Name.Chinese, "Tester", "Vehicles", "3.2.0",
                "manually-replaced", string.Empty, "replacement-payload");
            mods.RefreshFromDirectory();
            var replaced = mods.Mods.Single(mod => mod.Id == imported.Mod.Id);
            Check(replaced.Version == "3.2.0" &&
                  replaced.CatalogOrigin is null &&
                  new ModCatalogDetailService(paths).Find(replaced) is null,
                "replacing a catalog-downloaded file outside the catalog flow must clear its catalog details");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static async Task ApplicationAppliedModReadOnlyProjection()
    {
        LauncherLocalization.SetLanguage(LauncherLocalization.SimplifiedChinese);
        await using var app = new TempApplication();
        var context = app.Context;
        var unknown = context.ModViews.GetAppliedMods(allowActiveBuildFallback: false);
        Check(!unknown.IsKnown && unknown.SourceKind == AppliedModSourceKind.Unknown &&
              unknown.Entries.Count == 0,
            "an unknown launch state must not be reported as an empty MOD list");

        context.ModLaunch.SetKnown(ModManifest.Empty);
        var confirmedEmpty = context.ModViews.GetAppliedMods(allowActiveBuildFallback: false);
        Check(confirmedEmpty.IsKnown && confirmedEmpty.SourceKind == AppliedModSourceKind.LoadedThisSession &&
              confirmedEmpty.Entries.Count == 0,
            "a confirmed empty launch snapshot must remain distinct from an unknown state");

        var firstHash = new string('a', 64);
        var secondHash = new string('b', 64);
        var manifest = ModManifest.Create(new[]
        {
            ModManifestEntry.Create("夜战扩展", "NightShift Studio", "1.4.0", firstHash),
            ModManifestEntry.Create("高清贴图包", "Atlas Works", "1.3.0", secondHash)
        });
        context.ModLaunch.SetKnown(manifest);
        var snapshot = context.ModViews.GetAppliedMods(allowActiveBuildFallback: false);
        Check(snapshot.IsKnown && snapshot.SourceKind == AppliedModSourceKind.LoadedThisSession &&
              snapshot.Entries.Count == 2 &&
              snapshot.Entries[0].Order == 1 && snapshot.Entries[0].Title == "夜战扩展" &&
              snapshot.Entries[1].Order == 2 && snapshot.Entries[1].Sha256 == secondHash &&
              snapshot.Entries.All(entry => entry.Origin == AppliedModEntryOrigin.LocalApplied),
            "applied MOD rows must preserve the launch snapshot order and identity");

        var localDetails = context.ModViews.CreateDetails(snapshot.Entries[0]);
        Check(localDetails.Title == "夜战扩展" && localDetails.StateText == "已加载" &&
              localDetails.Description.Contains("基础信息", StringComparison.Ordinal) &&
              localDetails.Badges.Any(badge => badge.Text == "仅基础信息") &&
              localDetails.TechnicalFacts.Any(fact => fact.Label == "SHA-256" && fact.Value == firstHash) &&
              localDetails.Dependencies.Count == 0,
            "a local entry without a verified catalog snapshot must expose basic read-only details");

        var hostEntry = context.ModViews.DescribeEntry(manifest.Entries[0], 1, AppliedModEntryOrigin.HostManifest);
        var hostDetails = context.ModViews.CreateDetails(hostEntry);
        Check(hostEntry.Origin == AppliedModEntryOrigin.HostManifest &&
              hostDetails.StateText == "房主清单" &&
              hostDetails.SourceName == "房主 MOD 清单" &&
              hostDetails.Description.Contains("房主", StringComparison.Ordinal) &&
              hostDetails.TechnicalFacts.Any(fact => fact.Value == firstHash),
            "a host manifest entry must be clearly labelled and expose only manifest identity data without local details");

        var localManifest = ModManifest.Create(new[]
        {
            ModManifestEntry.Create("高清贴图包", "Atlas Works", "1.3.0", secondHash),
            ModManifestEntry.Create("真实天气", "Cloudline", "2.0.1", new string('c', 64))
        });
        var comparison = ModManifestComparer.Compare(manifest, localManifest, ModOrderPolicy.RequireSameOrder);
        var request = new LanModListRequest(
            "room-1", "Test room", LanModCheckStatus.Incompatible, comparison,
            ModOrderPolicy.RequireSameOrder, DateTimeOffset.UtcNow);
        context.ModViewNavigation.SetLanModList(request);
        Check(ReferenceEquals(context.ModViewNavigation.CurrentLanModList, request),
            "the standalone LAN MOD list must read the latest immutable comparison snapshot");
        context.ModViewNavigation.ClearLanModList("another-room");
        Check(ReferenceEquals(context.ModViewNavigation.CurrentLanModList, request),
            "clearing a stale room must not discard the current room's MOD list");
        context.ModViewNavigation.ClearLanModList("room-1");
        Check(context.ModViewNavigation.CurrentLanModList is null,
            "clearing the matching room must remove the in-memory LAN MOD list");

        Check(!File.Exists(context.Paths.ModProfilePath) &&
              !File.Exists(context.Paths.ModActiveBuildPath),
            "read-only projections and details must not create MOD profile or active build files");
        LauncherLocalization.SetLanguage(LauncherLocalization.English);
        Check(LauncherLocalization.T("已应用 MOD · {0}") == "Applied MODs · {0}" &&
              LauncherLocalization.T("本机清单") == "Local list" &&
              LauncherLocalization.T("仅基础信息") == "Basic info only" &&
              LauncherLocalization.T("房主清单") == "Host list",
            "the new read-only MOD page strings must load from the English overlay");
        LauncherLocalization.SetLanguage(LauncherLocalization.SimplifiedChinese);
        await Task.CompletedTask;
    }

    private static async Task ApplicationLauncherLogNoiseFiltering()
    {
        static RconMessage Routine(string command, JsonObject values)
        {
            var payload = new JsonObject { ["command"] = command };
            foreach (var pair in values)
                payload[pair.Key] = pair.Value?.DeepClone();
            return new RconMessage(payload);
        }

        var routineLogs = new RconRoutineLogState();
        var firstState = routineLogs.Observe(Routine("clientstate", new JsonObject
        {
            ["m_ClientState"] = 3, ["m_Level"] = "Levels/MP/MP_Arras/MP_Arras",
            ["m_Mode"] = "Conquest0", ["m_RoundTime"] = 10
        }));
        var unchangedState = routineLogs.Observe(Routine("clientstate", new JsonObject
        {
            ["m_ClientState"] = 3, ["m_Level"] = "Levels/MP/MP_Arras/MP_Arras",
            ["m_Mode"] = "Conquest0", ["m_RoundTime"] = 20
        }));
        var changedState = routineLogs.Observe(Routine("clientstate", new JsonObject
        {
            ["m_ClientState"] = 3, ["m_Level"] = "Levels/MP/MP_Devastation/MP_Devastation",
            ["m_Mode"] = "Conquest0", ["m_RoundTime"] = 30
        }));
        Check(firstState is { ShouldLog: true, Changed: false, Suppressed: 0 } &&
              unchangedState.ShouldLog == false &&
              changedState is { ShouldLog: true, Changed: true, Suppressed: 1 },
            "routine clientstate logging must record the first sample and only meaningful state changes");

        var firstPlayers = routineLogs.Observe(Routine("playerstats", new JsonObject { ["m_Name"] = "A", ["m_Kills"] = 1 }));
        var repeatedPlayers = routineLogs.Observe(Routine("playerstats", new JsonObject { ["m_Name"] = "B", ["m_Kills"] = 9 }));
        var reshapedPlayers = routineLogs.Observe(Routine("playerstats", new JsonObject
        {
            ["m_Name"] = "B", ["m_Kills"] = 9, ["m_Deaths"] = 2
        }));
        var firstSwitch = routineLogs.Observe(Routine("switchteam", new JsonObject { ["m_Name"] = "A", ["m_TeamId"] = 1 }));
        var anotherSwitch = routineLogs.Observe(Routine("switchteam", new JsonObject { ["m_Name"] = "B", ["m_TeamId"] = 2 }));
        Check(firstPlayers.ShouldLog && !repeatedPlayers.ShouldLog &&
              reshapedPlayers is { ShouldLog: true, Changed: true } &&
              firstSwitch.ShouldLog && !anotherSwitch.ShouldLog,
            "player statistics and team switches must not flood the persisted log; payload-shape changes still record");

        var reply = new RconMessage(new JsonObject { ["command"] = "error", ["m_Value"] = "first" });
        Check(routineLogs.Observe(reply).ShouldLog && routineLogs.Observe(reply).ShouldLog,
            "non-routine RCON messages must always remain in the log");
        routineLogs.Reset();
        Check(routineLogs.Observe(Routine("clientstate", new JsonObject
              {
                  ["m_ClientState"] = 3, ["m_Level"] = "Levels/MP/MP_Arras/MP_Arras",
                  ["m_Mode"] = "Conquest0", ["m_RoundTime"] = 10
              })) is { ShouldLog: true, Changed: false },
            "a new runtime session must record its first routine push again");

        await using var app = new TempApplication();
        var logLines = new List<string>();
        app.Context.Log.LineWritten += logLines.Add;
        var gameDirectory = Path.Combine(app.Root, "game");
        Directory.CreateDirectory(gameDirectory);
        var gamePath = Path.Combine(gameDirectory, "bfv.exe");
        File.WriteAllText(gamePath, "placeholder");
        app.Context.Settings.BfvPath = gamePath;
        var eaacActive = Path.Combine(gameDirectory, EaacBypass.ActiveFileName);
        var eaacBackup = Path.Combine(gameDirectory, EaacBypass.BackupFileName);

        File.WriteAllText(eaacActive, "active");
        app.Context.Runtime.RestoreEaac("noop");
        Check(!logLines.Any(line => line.Contains("EAAC restore", StringComparison.Ordinal)),
            "an already-normal EAAC restore must not write a log line");

        File.Delete(eaacActive);
        File.WriteAllText(eaacBackup, "backup");
        app.Context.Runtime.RestoreEaac("transition");
        app.Context.Runtime.RestoreEaac("repeated no-op");
        var restoreLines = logLines.Where(line => line.Contains("EAAC restore", StringComparison.Ordinal)).ToArray();
        Check(restoreLines.Length == 1 &&
              restoreLines[0].Contains("EAAC restore (transition): Restored.", StringComparison.Ordinal),
            "only the EAAC restore that changes state should be logged");

        File.WriteAllText(eaacActive, "conflict-active");
        File.WriteAllText(eaacBackup, "conflict-backup");
        app.Context.Runtime.RestoreEaac("conflict");
        Check(logLines.Count(line => line.Contains("Could not restore EAAC (conflict):", StringComparison.Ordinal)) == 1,
            "a failed EAAC restore must still be logged as a warning");
        File.Delete(eaacBackup);

        var updateManifestJson = BuildLauncherUpdateManifestJson(
            "1.4.0", "v1.4.0", new string('A', 64), new string('B', 64), "log filter notes");
        var updateManifest = LauncherReleaseManifest.Parse(updateManifestJson);
        var repository = LauncherUpdateRepository.Default;
        var cacheEntry = new LauncherUpdateCacheEntry(
            repository.Url, updateManifest, updateManifestJson,
            new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), "\"log-filter\"", DateTimeOffset.UtcNow);
        Directory.CreateDirectory(Path.GetDirectoryName(app.Context.Paths.LauncherUpdateCachePath)!);
        Check(LauncherUpdateCache.TrySave(app.Context.Paths.LauncherUpdateCachePath, cacheEntry),
            "the log filter test needs a cached launcher manifest");
        using var http = new HttpClient(new StubHandler(_ => JsonResponse(updateManifestJson)));
        using var update = new LauncherUpdateService(app.Context, http);
        await update.CheckAsync(manual: false);
        await update.CheckAsync(manual: false);
        Check(!logLines.Any(line => line.Contains("Launcher update check:", StringComparison.Ordinal)),
            "automatic launcher update checks with no change must not write an INFO line");
        await update.CheckAsync(manual: true);
        Check(logLines.Count(line => line.Contains("Launcher update check:", StringComparison.Ordinal)) == 1,
            "a manual launcher update check must still write one concise result line");
    }
}
