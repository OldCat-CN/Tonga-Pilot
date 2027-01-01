using System.Net.Http;
using TongaPilot.Application.Presentation;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.Application.Launcher;

/// <summary>
/// Application-wide, UI-neutral composition root. It owns configuration,
/// profiles, memory-only sessions and the runtime service. Pages and view
/// models receive this object; they never construct their own copies.
/// </summary>
public sealed class LauncherContext : IAsyncDisposable
{
    private readonly HttpClient _http;
    private bool _disposed;

    public LauncherContext(
        AppPaths paths,
        LauncherSettings settings,
        LauncherVersionInfo version,
        IUiDispatcher dispatcher,
        IUserDialogService dialogs,
        bool startRuntimeMonitoring = true)
    {
        Paths = paths ?? throw new ArgumentNullException(nameof(paths));
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Version = version ?? throw new ArgumentNullException(nameof(version));
        Dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        Dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        Localization = new LocalizationService();

        try
        {
            Config = TongaConfig.Load(paths);
        }
        catch (Exception ex)
        {
            Config = TongaConfig.CreateEmpty();
            ConfigLoadErrors.Add(ex.Message);
        }

        Log = new LauncherLog(paths.LauncherLogPath);
        Mods = new ModManagerService(paths);
        ModBuilder = new ModBuildService(paths, Log);
        ModLaunch = new ModLaunchSession();
        ModViews = new ModReadOnlyViewService(paths, Mods, ModBuilder, ModLaunch);
        LanModVerification = new LanModVerificationService(ModLaunch);
        if (!ModBuilder.HasActiveBuild)
        {
            Mods.SyncFromActiveBuild(Array.Empty<string>());
        }
        else
        {
            var activeBuild = ModBuilder.GetActiveBuildInfo();
            if (activeBuild is not null)
                Mods.SyncFromActiveBuild(activeBuild.Mods.Select(mod => mod.Id).ToArray());
            // If the active record exists but cannot be read, keep the legacy
            // profile membership and enabled flags untouched so a temporarily
            // unavailable game drive does not permanently discard the set.
        }
        var normalizedGamePath = BfvLocator.NormalizeGamePath(settings.BfvPath);
        if (normalizedGamePath is not null)
            settings.BfvPath = normalizedGamePath;
        var runtimeDll = paths.FindConfiguredRuntimeDll(settings.TongaDllPath, settings.TongaDllPathExplicit);
        if (runtimeDll is not null)
            settings.TongaDllPath = runtimeDll;
        ServerSettingsProfile = LoadServerSettingsProfile();
        RoomProfile = LoadRoomProfile();
        MapRotation = new MapRotationState(RoomProfile.ResolveDefaultRotation());
        BotBehaviorProfile = BotBehaviorProfile.Load(paths.BotBehaviorProfilePath);

        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(version.UserAgent);
        Api = new TongaApiClient(_http, new Uri(TongaApiClient.DefaultBaseUrl));
        Presence = new PresenceService(
            new PresenceClient(_http, version.Number),
            dispatcher,
            LifetimeSource.Token);
        CatalogDownloads = new ModCatalogDownloadService(
            paths, Mods, ModBuilder, _http, Log, LifetimeSource.Token);
        CatalogAttachmentDownloads = new ModCatalogAttachmentDownloadService(
            paths, dialogs, _http, Log, LifetimeSource.Token, () => Settings.BfvPath);
        Runtime = new LauncherRuntimeService(this, dialogs, startRuntimeMonitoring);
    }

    public AppPaths Paths { get; }
    public LauncherSettings Settings { get; }
    public LauncherVersionInfo Version { get; }
    public IUiDispatcher Dispatcher { get; }
    public IUserDialogService Dialogs { get; }
    public LocalizationService Localization { get; }
    public TongaConfig Config { get; private set; }
    public List<string> ConfigLoadErrors { get; } = new();
    public LauncherLog Log { get; }
    public ModManagerService Mods { get; }
    public ModBuildService ModBuilder { get; }
    public ModLaunchSession ModLaunch { get; }
    public ModReadOnlyViewService ModViews { get; }
    public ModViewNavigationState ModViewNavigation { get; } = new();
    public LanModVerificationService LanModVerification { get; }
    public HttpClient Http => _http;
    public TongaApiClient Api { get; }
    public PresenceService Presence { get; }
    public ModCatalogClient CreateCatalogClient()
    {
        var repository = ModCatalogRepository.Resolve(Settings.ModCatalogRepositoryUrl);
        var mirror = ModCatalogRepository.ResolveMirror(Settings.ModCatalogMirrorUrl);
        var branch = ModCatalogBranchPolicy.Resolve(Settings.ModCatalogBranch);
        return new ModCatalogClient(
            _http,
            repository.IndexUrl(branch),
            mirror?.IndexUrl(branch));
    }

    public Task<ModCatalogBranchList> FetchModCatalogBranchesAsync(
        string repositoryUrl,
        string? mirrorUrl,
        CancellationToken cancellationToken = default)
    {
        var repository = ModCatalogRepository.Resolve(repositoryUrl);
        var mirror = ModCatalogRepository.ResolveMirror(mirrorUrl ?? string.Empty);
        return new ModCatalogBranchClient(_http).ListBranchesAsync(repository, mirror, cancellationToken);
    }
    public ModCatalogDownloadService CatalogDownloads { get; }
    public ModCatalogAttachmentDownloadService CatalogAttachmentDownloads { get; }
    public CancellationTokenSource LifetimeSource { get; } = new();
    public CancellationToken Lifetime => LifetimeSource.Token;
    public DirectoryStatus DirectoryStatus { get; } = new();
    public HostRoomSession RoomSession { get; } = new();
    public JoinedRoomSession JoinedRoom { get; } = new();
    public LanJoinedRoomSession LanJoinedRoom { get; } = new();
    public LanRoomSession LanSession { get; } = new();
    public MapRotationState MapRotation { get; }
    public RconRoomRoster RoomRoster { get; } = new();
    public OnlineRoomDetailContext OnlineDetail { get; } = new();
    public LanRoomDetailContext LanDetail { get; } = new();
    public LauncherRuntimeService Runtime { get; }
    public BotBehaviorLaunchSession BotLaunchSession { get; } = new();
    public bool IsUpdateApplying { get; set; }
    public Action? RequestAppClose { get; set; }
    public LauncherRoomProfile RoomProfile { get; private set; }
    public ServerSettingsProfile ServerSettingsProfile { get; private set; }
    public BotBehaviorProfile BotBehaviorProfile { get; private set; }
    public RuntimeSettingsSnapshot? RuntimeSettings => Runtime.RuntimeSettings;
    public RuntimeConsoleFeedback? RuntimeConsoleFeedback => Runtime.RuntimeConsoleFeedback;
    public bool IsRconAuthenticated => Runtime.IsRconAuthenticated;
    public bool RuntimeSupportsLanMode => Runtime.RuntimeSupportsLanMode;
    public bool IsHosting => RoomSession.Current is not null || LanSession.Current is not null;

    public void RequestCloseForUpdate()
    {
        IsUpdateApplying = true;
        RequestAppClose?.Invoke();
    }

    public void SaveSettings()
    {
        Settings.Save(Paths.LauncherSettingsPath);
    }

    public void SaveRoomProfile(LauncherRoomProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        LauncherRoomProfileStore.Save(Paths.RoomProfilePath, profile);
        RoomProfile = profile;
    }

    /// <summary>
    /// Remembers the last room map and mode in the shared room defaults without
    /// replacing the other defaults. Callers may explicitly update UseProxy to
    /// preserve the existing room-console behavior for sent map changes.
    /// </summary>
    public void RememberRoomMap(string? level, string? mode, bool? useProxy = null)
    {
        var normalizedMode = string.IsNullOrWhiteSpace(mode)
            ? null
            : BattlefieldModeCatalog.Find(mode)?.ModeId;
        var resolvedLevel = BattlefieldMapCatalog.ResolveSelection(level);
        if (normalizedMode is null || resolvedLevel is null ||
            !BattlefieldModeCatalog.IsCompatible(resolvedLevel, normalizedMode))
            throw new ArgumentException("The map and mode are not compatible.", nameof(level));

        var room = RoomProfile.Clone();
        room.Level = resolvedLevel;
        room.Mode = normalizedMode;
        if (useProxy is not null)
            room.UseProxy = useProxy.Value;
        SaveRoomProfile(room);
    }

    /// <summary>Resets the session rotation to the saved room default plus an empty follow-up queue.</summary>
    public void ResetMapRotationToDefault() =>
        MapRotation.Reset(RoomProfile.ResolveDefaultRotation());

    public void SaveServerSettingsProfile(ServerSettingsProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (ServerSettingsProfile.LegacyDisablePreRound is not null)
            LauncherRoomProfileStore.Save(Paths.RoomProfilePath, RoomProfile);
        ServerSettingsProfileStore.Save(Paths.ServerSettingsProfilePath, profile);
        ServerSettingsProfile = profile;
    }

    public void SaveBotBehaviorProfile(BotBehaviorProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        profile.Save(Paths.BotBehaviorProfilePath);
        BotBehaviorProfile = profile;
    }

    public void ReplaceConfig(TongaConfig config, IEnumerable<string>? errors = null)
    {
        Config = config ?? throw new ArgumentNullException(nameof(config));
        ConfigLoadErrors.Clear();
        if (errors is not null)
            ConfigLoadErrors.AddRange(errors);
    }

    public bool SetLanguage(string? code)
    {
        var normalized = LauncherLocalization.NormalizeLanguage(code);
        if (string.Equals(Settings.Language, normalized, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(LauncherLocalization.CurrentLanguage, normalized, StringComparison.OrdinalIgnoreCase))
            return false;
        Settings.Language = normalized;
        Localization.SetLanguage(normalized);
        SaveSettings();
        return true;
    }

    public bool SetTheme(string? theme)
    {
        var normalized = LauncherSettings.NormalizeTheme(theme);
        if (string.Equals(Settings.Theme, normalized, StringComparison.Ordinal))
            return false;
        Settings.Theme = normalized;
        SaveSettings();
        return true;
    }

    /// <summary>Best-effort lobby return used before closing or dropping a hosted room.</summary>
    public async Task TryReturnGameToLobbyAsync()
    {
        try
        {
            await Runtime.TryReturnGameToLobbyAsync();
        }
        catch (Exception ex)
        {
            Log.Warn("Return-to-lobby request failed: " + ex.Message);
        }
    }

    public async Task LeaveJoinedRoomAsync()
    {
        if (JoinedRoom.Current is not null)
            JoinedRoom.BeginLeaving();
        if (LanJoinedRoom.Current is not null)
            LanJoinedRoom.BeginLeaving();
        await TryReturnGameToLobbyAsync();
        JoinedRoom.Clear();
        LanJoinedRoom.Clear();
        RoomRoster.Clear();
    }

    public async Task CloseOnlineHostedRoomAsync()
    {
        await TryReturnGameToLobbyAsync();
        RoomSession.Clear();
        ResetMapRotationToDefault();
        RoomRoster.Clear();
    }

    public async Task CloseLanHostedRoomAsync()
    {
        await TryReturnGameToLobbyAsync();
        LanSession.RequestClose();
        ResetMapRotationToDefault();
        RoomRoster.Clear();
    }

    public void ClearSessions()
    {
        RoomSession.Clear();
        JoinedRoom.Clear();
        LanJoinedRoom.Clear();
        if (LanSession.Current is not null)
            LanSession.RequestClose();
        ModLaunch.Clear();
        ResetMapRotationToDefault();
        RoomRoster.Clear();
    }

    private LauncherRoomProfile LoadRoomProfile()
    {
        try
        {
            var profile = LauncherRoomProfileStore.Load(Paths.RoomProfilePath, ServerSettingsProfile);
            if (profile is not null)
            {
                if (string.IsNullOrWhiteSpace(profile.ServerName))
                    profile.ServerName = LauncherRoomProfile.CreateDefaultServerName();
                LauncherRoomProfileStore.Save(Paths.RoomProfilePath, profile);
                return profile;
            }
            var defaults = LauncherRoomProfile.CreateDefault();
            defaults.DisablePreRound =
                ServerSettingsProfile.LegacyDisablePreRound ?? defaults.DisablePreRound;
            LauncherRoomProfileStore.Save(Paths.RoomProfilePath, defaults);
            return defaults;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not load the launcher room profile; defaults are in use. " + ex.Message);
            return LauncherRoomProfile.CreateDefault();
        }
    }

    private ServerSettingsProfile LoadServerSettingsProfile()
    {
        try
        {
            return ServerSettingsProfileStore.Load(Paths.ServerSettingsProfilePath)
                   ?? ServerSettingsProfile.CreateDefault();
        }
        catch (Exception ex)
        {
            Log.Warn("Could not load the server settings profile; defaults are in use. " + ex.Message);
            return ServerSettingsProfile.CreateDefault();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        try { LifetimeSource.Cancel(); } catch { }
        try { await CatalogAttachmentDownloads.DisposeAsync(); } catch { }
        try { await CatalogDownloads.DisposeAsync(); } catch { }
        try { await Presence.DisposeAsync(); } catch { }
        await Runtime.DisposeAsync();
        _http.Dispose();
        LifetimeSource.Dispose();
    }
}
