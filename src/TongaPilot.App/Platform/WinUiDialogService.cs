using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using TongaPilot.Application.Services;
using TongaPilot.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace TongaPilot.Platform;

/// <summary>
/// Central WinUI dialog adapter. Every ContentDialog for the current XamlRoot
/// goes through one semaphore, so two dialogs can never race to open. Calls
/// may originate on any thread; the work is dispatched to the UI thread.
/// </summary>
internal sealed class WinUiDialogService : IUserDialogService
{
    private readonly DispatcherQueue _queue;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Window? _window;
    private HudDialogHost? _host;

    public WinUiDialogService(DispatcherQueue queue) => _queue = queue;

    public void Attach(Window window)
    {
        _window = window;
        if (_host is null && window.Content is Panel panel)
        {
            _host = new HudDialogHost();
            panel.Children.Add(_host);
        }
    }

    private Task<T> OnUiAsync<T>(Func<Task<T>> action)
    {
        if (_queue.HasThreadAccess)
            return action();
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_queue.TryEnqueue(async () =>
            {
                try { completion.TrySetResult(await action()); }
                catch (Exception ex) { completion.TrySetException(ex); }
            }))
            completion.TrySetCanceled();
        return completion.Task;
    }

    private HudDialogHost RequireHost() =>
        _host ?? throw new InvalidOperationException("The HUD dialog host is not attached to the WinUI window.");

    private Task<T> WithHostAsync<T>(Func<HudDialogHost, Task<T>> action) =>
        OnUiAsync(async () =>
        {
            await _gate.WaitAsync();
            try
            {
                return await action(RequireHost());
            }
            finally
            {
                _gate.Release();
            }
        });

    public Task ShowMessageAsync(string title, string message, UserMessageKind kind = UserMessageKind.Information) =>
        WithHostAsync(async host =>
        {
            await host.ShowMessageAsync(title, message, kind);
            return true;
        });

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, string cancelText,
        bool dangerous = false, bool defaultCancel = false) =>
        WithHostAsync(host => host.ConfirmAsync(title, message, confirmText, cancelText, dangerous, defaultCancel));

    public Task<int> ChooseAsync(string title, string message, IReadOnlyList<string> options) =>
        WithHostAsync(host =>
        {
            if (options.Count > 3)
                throw new ArgumentOutOfRangeException(nameof(options), "ChooseAsync supports up to three options.");
            return host.ChooseAsync(title, message, options);
        });

    public Task<int> ChooseWithDetailsAsync(string title, string message,
        IReadOnlyList<UserDialogDetail> details, IReadOnlyList<string> options,
        UserMessageKind kind = UserMessageKind.Information) =>
        WithHostAsync(host =>
        {
            if (options.Count > 3)
                throw new ArgumentOutOfRangeException(nameof(options),
                    "ChooseWithDetailsAsync supports up to three options.");
            return host.ChooseWithDetailsAsync(title, message, details, options, kind);
        });

    public Task<string?> PromptAsync(string title, string message, string? placeholder = null,
        bool password = false, string initialValue = "") =>
        WithHostAsync<string?>(host => host.PromptAsync(title, message, placeholder, password, initialValue));

    public Task<BotActionSelection?> PromptBotActionAsync(string title, string message, string primaryText,
        IReadOnlyList<string> teamOptions, int initialCount = 1, int initialTeam = 0) =>
        WithHostAsync(host => host.PromptBotActionAsync(title, message, primaryText, teamOptions, initialCount, initialTeam));

    public Task<string?> PickFileAsync(string title, string filterName, string extension, string? initialPath = null) =>
        OnUiAsync<string?>(async () =>
        {
            await _gate.WaitAsync();
            try
            {
                var picker = new FileOpenPicker
                {
                    SuggestedStartLocation = PickerLocationId.ComputerFolder,
                    ViewMode = PickerViewMode.List
                };
                picker.FileTypeFilter.Add(extension.StartsWith('.') ? extension : "." + extension);
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(_window));
                var file = await picker.PickSingleFileAsync();
                return file?.Path;
            }
            finally
            {
                _gate.Release();
            }
        });

    public Task<IReadOnlyList<string>> PickFilesAsync(
        string title,
        string filterName,
        string extension,
        string? initialPath = null) =>
        OnUiAsync<IReadOnlyList<string>>(async () =>
        {
            await _gate.WaitAsync();
            try
            {
                var picker = new FileOpenPicker
                {
                    SuggestedStartLocation = PickerLocationId.ComputerFolder,
                    ViewMode = PickerViewMode.List
                };
                picker.FileTypeFilter.Add(extension.StartsWith('.') ? extension : "." + extension);
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(_window));
                var files = await picker.PickMultipleFilesAsync();
                return files?.Select(file => file.Path).ToArray() ?? Array.Empty<string>();
            }
            finally
            {
                _gate.Release();
            }
        });

    public Task<string?> PickFolderAsync(string title, string? initialPath = null) =>
        OnUiAsync<string?>(async () =>
        {
            await _gate.WaitAsync();
            try
            {
                var picker = new FolderPicker
                {
                    SuggestedStartLocation = PickerLocationId.ComputerFolder,
                    ViewMode = PickerViewMode.List
                };
                picker.FileTypeFilter.Add("*");
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(_window));
                var folder = await picker.PickSingleFolderAsync();
                return folder?.Path;
            }
            finally
            {
                _gate.Release();
            }
        });

    public Task<string?> PickSaveFileAsync(string title, string suggestedFileName) =>
        OnUiAsync<string?>(async () =>
        {
            await _gate.WaitAsync();
            try
            {
                var extension = Path.GetExtension(suggestedFileName);
                if (string.IsNullOrWhiteSpace(extension))
                {
                    var folderPicker = new FolderPicker
                    {
                        SuggestedStartLocation = PickerLocationId.Downloads,
                        ViewMode = PickerViewMode.List
                    };
                    folderPicker.FileTypeFilter.Add("*");
                    InitializeWithWindow.Initialize(
                        folderPicker, WindowNative.GetWindowHandle(_window));
                    var folder = await folderPicker.PickSingleFolderAsync();
                    return folder is null ? null : Path.Combine(folder.Path, suggestedFileName);
                }

                var picker = new FileSavePicker
                {
                    SuggestedStartLocation = PickerLocationId.Downloads,
                    SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedFileName),
                    DefaultFileExtension = extension
                };
                picker.FileTypeChoices.Add(
                    extension.TrimStart('.').ToUpperInvariant(),
                    new List<string> { extension });
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(_window));
                var file = await picker.PickSaveFileAsync();
                return file?.Path;
            }
            finally
            {
                _gate.Release();
            }
        });

    public Task<bool> CopyTextAsync(string text) =>
        OnUiAsync(() =>
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
            Clipboard.Flush();
            return Task.FromResult(true);
        });

    public Task OpenUrlAsync(string url) =>
        OnUiAsync(() =>
        {
            OpenUrlCore(url);
            return Task.FromResult(true);
        });

    public Task ShowPluginDetailsAsync(PluginDetailsPresentation details) =>
        WithHostAsync(async host =>
        {
            ArgumentNullException.ThrowIfNull(details);
            var icon = await LoadPluginIconAsync(details.IconPath).ConfigureAwait(true);
            await host.ShowPluginDetailsAsync(details, icon, url =>
            {
                try { OpenUrlCore(url); }
                catch { }
            }).ConfigureAwait(true);
            return true;
        });

    public Task OpenPathAsync(string path) =>
        OnUiAsync(() =>
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return Task.FromResult(true);
        });

    private static void OpenUrlCore(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http") ||
            !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new InvalidOperationException("Unsupported URL.");
        }

        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    private static async Task<ImageSource?> LoadPluginIconAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;
        try
        {
            var bytes = await File.ReadAllBytesAsync(path).ConfigureAwait(true);
            using var stream = new MemoryStream(bytes, writable: false);
            using var randomAccess = stream.AsRandomAccessStream();
            var bitmap = new BitmapImage { DecodePixelWidth = 96 };
            await bitmap.SetSourceAsync(randomAccess).AsTask().ConfigureAwait(true);
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    public Task<T> RunBlockingProgressAsync<T>(string title, string message, Func<Task<T>> work) =>
        WithHostAsync(host => host.RunProgressAsync(title, message, work));

    public Task<T> RunBlockingProgressAsync<T>(
        string title,
        string message,
        Func<IProgress<OperationProgressUpdate>, Task<T>> work) =>
        WithHostAsync(host => host.RunProgressAsync(title, message, work));

    public Task<T> RunCancellableProgressAsync<T>(
        string title,
        string message,
        IReadOnlyList<OperationStepDefinition> steps,
        Func<IProgress<OperationProgressUpdate>, CancellationToken, Task<T>> work) =>
        WithHostAsync(host => host.RunStepProgressAsync(title, message, steps, work));
}
