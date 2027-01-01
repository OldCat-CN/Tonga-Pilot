using System.ComponentModel;

namespace TongaPilot.Application.Mvvm;

public interface IPageViewModel : INotifyPropertyChanged, IDisposable
{
    string PageId { get; }
    string Title { get; }
    bool IsFeaturePage { get; }
    void OnActivated();
    void OnDeactivated();
    void OnFeatureAccessChanged(bool granted);
    Task<bool> ConfirmLeaveAsync();
    Task<bool> ConfirmCloseAsync();
}
