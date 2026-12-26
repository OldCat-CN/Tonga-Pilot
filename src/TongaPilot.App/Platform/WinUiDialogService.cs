using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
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

    public WinUiDialogService(DispatcherQueue queue) => _queue = queue;

    public void Attach(Window window) => _window = window;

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

    private XamlRoot RequireXamlRoot() =>
        _window?.Content?.XamlRoot ?? throw new InvalidOperationException("The WinUI window is not ready.");

    private async Task<ContentDialogResult> ShowDialogCoreAsync(Func<ContentDialog> create)
    {
        await _gate.WaitAsync();
        try
        {
            var dialog = create();
            dialog.XamlRoot = RequireXamlRoot();
            return await dialog.ShowAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task ShowMessageAsync(string title, string message, UserMessageKind kind = UserMessageKind.Information) =>
        OnUiAsync(async () =>
        {
            await ShowDialogCoreAsync(() => new ContentDialog
            {
                Title = title,
                Content = new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 560
                },
                CloseButtonText = LauncherLocalization.T("确定"),
                DefaultButton = ContentDialogButton.Close
            });
            return true;
        });

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, string cancelText,
        bool dangerous = false) =>
        OnUiAsync(async () =>
        {
            var result = await ShowDialogCoreAsync(() => new ContentDialog
            {
                Title = title,
                Content = new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 560
                },
                PrimaryButtonText = confirmText,
                CloseButtonText = cancelText,
                DefaultButton = dangerous ? ContentDialogButton.Close : ContentDialogButton.Primary
            });
            return result == ContentDialogResult.Primary;
        });

    public Task<int> ChooseAsync(string title, string message, IReadOnlyList<string> options) =>
        OnUiAsync(async () =>
        {
            if (options.Count == 0)
                return -1;
            if (options.Count == 1)
            {
                await ShowDialogCoreAsync(() => new ContentDialog
                {
                    Title = title,
                    Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 },
                    CloseButtonText = options[0],
                    DefaultButton = ContentDialogButton.Close
                });
                return 0;
            }
            if (options.Count > 3)
                throw new ArgumentOutOfRangeException(nameof(options), "ChooseAsync supports up to three options.");

            var dialog = new ContentDialog
            {
                Title = title,
                Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 },
                PrimaryButtonText = options[0],
                CloseButtonText = options.Count == 2 ? options[1] : options[2],
                DefaultButton = ContentDialogButton.Close
            };
            if (options.Count == 3)
                dialog.SecondaryButtonText = options[1];
            var result = await ShowDialogCoreAsync(() => dialog);
            return result switch
            {
                ContentDialogResult.Primary => 0,
                ContentDialogResult.Secondary => 1,
                _ => options.Count == 2 ? 1 : 2
            };
        });

    public Task<string?> PromptAsync(string title, string message, string? placeholder = null,
        bool password = false, string initialValue = "") =>
        OnUiAsync<string?>(async () =>
        {
            Control input;
            if (password)
                input = new PasswordBox { Password = initialValue, PlaceholderText = placeholder ?? string.Empty };
            else
                input = new TextBox { Text = initialValue, PlaceholderText = placeholder ?? string.Empty };
            input.MinWidth = 320;
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 });
            panel.Children.Add(input);
            var dialog = new ContentDialog
            {
                Title = title,
                Content = panel,
                PrimaryButtonText = LauncherLocalization.T("确定"),
                CloseButtonText = LauncherLocalization.T("取消"),
                DefaultButton = ContentDialogButton.Primary
            };
            dialog.Opened += (_, _) => input.Focus(FocusState.Programmatic);
            var result = await ShowDialogCoreAsync(() => dialog);
            if (result != ContentDialogResult.Primary)
                return null;
            return input is PasswordBox passwordBox ? passwordBox.Password : ((TextBox)input).Text;
        });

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
                picker.FileTypeFilter.Add("*");
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(_window));
                var file = await picker.PickSingleFileAsync();
                return file?.Path;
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
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return Task.FromResult(true);
        });

    public Task OpenPathAsync(string path) =>
        OnUiAsync(() =>
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return Task.FromResult(true);
        });

    public Task<T> RunBlockingProgressAsync<T>(string title, string message, Func<Task<T>> work) =>
        OnUiAsync(async () =>
        {
            await _gate.WaitAsync();
            var done = false;
            var dialog = new ContentDialog
            {
                Title = title,
                Content = new StackPanel
                {
                    Spacing = 16,
                    Children =
                    {
                        new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 },
                        new ProgressRing { IsActive = true, Width = 32, Height = 32 }
                    }
                }
            };
            dialog.Closing += (_, args) =>
            {
                if (!done)
                    args.Cancel = true;
            };
            var showTask = dialog.ShowAsync();
            try
            {
                var result = await work();
                done = true;
                dialog.Hide();
                return result;
            }
            finally
            {
                done = true;
                try { dialog.Hide(); } catch { }
                try { await showTask; } catch { }
                _gate.Release();
            }
        });
}
