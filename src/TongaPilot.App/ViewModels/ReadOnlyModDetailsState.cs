using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Services;
using Windows.Storage.Streams;

namespace TongaPilot.ViewModels;

/// <summary>
/// Shared, entirely read-only state for the detail panel embedded by the two
/// read-only MOD pages. It only displays presentation data and never invokes
/// install, enable, uninstall or update operations.
/// </summary>
public sealed class ReadOnlyModDetailsState : ObservableObject
{
    private PluginDetailsPresentation? _presentation;
    private ImageSource? _icon;
    private bool _isOpen;
    private int _request;

    public ReadOnlyModDetailsState()
    {
        CloseCommand = new RelayCommand(Close);
    }

    public PluginDetailsPresentation? Presentation
    {
        get => _presentation;
        private set => SetProperty(ref _presentation, value);
    }

    public ImageSource? Icon
    {
        get => _icon;
        private set => SetProperty(ref _icon, value);
    }

    public bool IsOpen
    {
        get => _isOpen;
        private set => SetProperty(ref _isOpen, value);
    }

    public RelayCommand CloseCommand { get; }
    public event EventHandler? Changed;

    public async Task ShowAsync(PluginDetailsPresentation presentation)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        var request = ++_request;
        Presentation = presentation;
        Icon = null;
        IsOpen = true;
        Changed?.Invoke(this, EventArgs.Empty);
        var icon = await LoadIconAsync(presentation.IconPath).ConfigureAwait(true);
        if (request != _request || !IsOpen || !ReferenceEquals(Presentation, presentation))
            return;
        Icon = icon;
        OnPropertyChanged(nameof(Icon));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Close()
    {
        if (!IsOpen && Presentation is null)
            return;
        _request++;
        IsOpen = false;
        Presentation = null;
        Icon = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public static async Task<ImageSource?> LoadIconAsync(string? path)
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
}
