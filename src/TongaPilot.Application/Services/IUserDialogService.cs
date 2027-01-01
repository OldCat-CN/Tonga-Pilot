namespace TongaPilot.Application.Services;

public enum UserMessageKind
{
    Information,
    Warning,
    Error,
    Success
}

public sealed record BotActionSelection(int Count, int Team);

public sealed record UserDialogDetail(
    string Label,
    string Value,
    string? Badge = null,
    UserMessageKind BadgeKind = UserMessageKind.Information,
    bool Monospace = false);

public sealed record OperationStepDefinition(string Id, string Label);

/// <summary>
/// Progress for a non-dismissible launcher operation dialog. Percent is the
/// progress of the current step (or subphase), not a synthetic total percent.
/// </summary>
public sealed record OperationProgressUpdate(
    double? Percent,
    string? Message,
    string? StepId = null,
    string? Subphase = null,
    bool? AllowCancel = null);

/// <summary>
/// Platform-neutral interaction boundary. The WinUI adapter implements these
/// with serialized ContentDialogs, file/folder pickers and the clipboard; the
/// application layer only sees plain strings and results.
/// </summary>
public interface IUserDialogService
{
    Task ShowMessageAsync(string title, string message, UserMessageKind kind = UserMessageKind.Information);
    Task<bool> ConfirmAsync(string title, string message, string confirmText, string cancelText,
        bool dangerous = false, bool defaultCancel = false);
    Task<int> ChooseAsync(string title, string message, IReadOnlyList<string> options);
    Task<int> ChooseWithDetailsAsync(string title, string message, IReadOnlyList<UserDialogDetail> details,
        IReadOnlyList<string> options, UserMessageKind kind = UserMessageKind.Information);
    Task<string?> PromptAsync(string title, string message, string? placeholder = null,
        bool password = false, string initialValue = "");
    Task<BotActionSelection?> PromptBotActionAsync(string title, string message, string primaryText,
        IReadOnlyList<string> teamOptions, int initialCount = 1, int initialTeam = 0);
    Task<string?> PickFileAsync(string title, string filterName, string extension, string? initialPath = null);
    Task<IReadOnlyList<string>> PickFilesAsync(string title, string filterName, string extension, string? initialPath = null);
    Task<string?> PickFolderAsync(string title, string? initialPath = null);
    Task<string?> PickSaveFileAsync(string title, string suggestedFileName);
    Task<bool> CopyTextAsync(string text);
    Task OpenUrlAsync(string url);
    Task OpenPathAsync(string path);
    Task ShowPluginDetailsAsync(PluginDetailsPresentation details);

    /// <summary>
    /// Runs work behind a non-dismissible progress dialog. The window stays
    /// open until the work finishes; the dialog is hidden even when it throws.
    /// </summary>
    Task<T> RunBlockingProgressAsync<T>(string title, string message, Func<Task<T>> work);
    Task<T> RunBlockingProgressAsync<T>(
        string title,
        string message,
        Func<IProgress<OperationProgressUpdate>, Task<T>> work);
    Task<T> RunCancellableProgressAsync<T>(
        string title,
        string message,
        IReadOnlyList<OperationStepDefinition> steps,
        Func<IProgress<OperationProgressUpdate>, CancellationToken, Task<T>> work);
}

public interface ILocalizationEvents
{
    event EventHandler? LanguageChanged;
    void RaiseLanguageChanged();
}
