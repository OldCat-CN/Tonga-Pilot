using System.ComponentModel;
using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Controls;

public sealed partial class PlayerRosterPanel : UserControl
{
    private bool _syncingSelection;

    public PlayerRosterPanel(PlayerRosterViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    public PlayerRosterViewModel ViewModel { get; }

    private void OnListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection)
            return;
        _syncingSelection = true;
        try
        {
            var source = (ListView)sender;
            var row = source.SelectedItem as PlayerRow;
            if (!ReferenceEquals(source, Team1List))
                Team1List.SelectedItem = null;
            if (!ReferenceEquals(source, Team2List))
                Team2List.SelectedItem = null;
            if (!ReferenceEquals(source, UnassignedList))
                UnassignedList.SelectedItem = null;
            ViewModel.SelectPlayer(ReferenceEquals(source, Team1List) ? "team1" :
                ReferenceEquals(source, Team2List) ? "team2" : "unassigned", row);
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(PlayerRosterViewModel.Team1Players) or
            nameof(PlayerRosterViewModel.Team2Players) or nameof(PlayerRosterViewModel.UnassignedPlayers) or
            nameof(PlayerRosterViewModel.SelectedPlayerName)))
            return;
        RestoreSelection();
    }

    private void RestoreSelection()
    {
        _syncingSelection = true;
        try
        {
            var name = ViewModel.SelectedPlayerName;
            Team1List.SelectedItem = name is null ? null :
                ViewModel.Team1Players.FirstOrDefault(row => string.Equals(row.Name, name, StringComparison.OrdinalIgnoreCase));
            Team2List.SelectedItem = name is null ? null :
                ViewModel.Team2Players.FirstOrDefault(row => string.Equals(row.Name, name, StringComparison.OrdinalIgnoreCase));
            UnassignedList.SelectedItem = name is null ? null :
                ViewModel.UnassignedPlayers.FirstOrDefault(row => string.Equals(row.Name, name, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _syncingSelection = false;
        }
    }
}
