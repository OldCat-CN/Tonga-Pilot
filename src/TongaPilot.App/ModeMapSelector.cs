using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>One mode-first selector for room setup, room consoles and rotation.</summary>
internal sealed class ModeMapSelector
{
    private readonly HudComboBox _group = CreateList();
    private readonly HudComboBox _variant = CreateList();
    private bool _binding;

    public TableLayoutPanel ModeControl { get; } = new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill, Margin = Padding.Empty
    };

    public ComboBox MapControl { get; } = CreateList();
    public string Mode => (_variant.SelectedItem as ModeItem)?.Definition.ModeId ?? string.Empty;
    public string Map => (MapControl.SelectedItem as MapChoiceItem)?.Value ?? string.Empty;
    public event Action? ModeChanged;

    public ModeMapSelector()
    {
        ModeControl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
        ModeControl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
        ModeControl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        ModeControl.Controls.Add(_group, 0, 0);
        ModeControl.Controls.Add(_variant, 1, 0);
        _variant.Visible = false;
        _group.FontChanged += (_, _) => UpdateWidths();
        _variant.FontChanged += (_, _) => UpdateWidths();
        ModeControl.DpiChangedAfterParent += (_, _) => UpdateWidths();
        _group.SelectedIndexChanged += (_, _) =>
        {
            if (!_binding && _group.SelectedItem is GroupItem item)
                SetVariants(item.Group, item.Group.Modes[0], Map);
        };
        _variant.SelectedIndexChanged += (_, _) =>
        {
            if (!_binding && _variant.SelectedItem is ModeItem)
                SetMaps(Map);
        };
    }

    public void Select(string? mode, string? map)
    {
        var selected = BattlefieldModeCatalog.Find(mode) ?? BattlefieldModeCatalog.Find("Conquest0")!;
        var group = BattlefieldModeCatalog.Groups.Single(g => g.Modes.Contains(selected));
        _binding = true;
        try
        {
            // Rebuild the localized items as well when restoring a language change.
            _group.Items.Clear();
            foreach (var entry in BattlefieldModeCatalog.Groups)
            {
                var index = _group.Items.Add(new GroupItem(entry));
                if (entry == group)
                    _group.SelectedIndex = index;
            }
        }
        finally
        {
            _binding = false;
        }
        SetVariants(group, selected, map);
    }

    private void SetVariants(BattlefieldModeGroup group, BattlefieldModeDefinition selected, string? map)
    {
        _binding = true;
        try
        {
            _variant.Items.Clear();
            foreach (var entry in group.Modes)
            {
                var index = _variant.Items.Add(new ModeItem(entry));
                if (entry == selected)
                    _variant.SelectedIndex = index;
            }
            _variant.Visible = group.Modes.Count > 1;
            UpdateWidths();
        }
        finally
        {
            _binding = false;
        }
        SetMaps(map);
    }

    private void UpdateWidths()
    {
        var split = _variant.Items.Count > 1;
        ModeControl.SuspendLayout();
        try
        {
            var right = ModeControl.ColumnStyles[1];
            right.SizeType = split ? SizeType.Percent : SizeType.Absolute;
            right.Width = split ? 54 : 0;
            _group.MinimumSize = new Size(_group.RequiredItemWidth(), 0);
            _variant.MinimumSize = split ? new Size(_variant.RequiredItemWidth(), 0) : Size.Empty;
        }
        finally
        {
            ModeControl.ResumeLayout(true);
        }
    }

    private void SetMaps(string? preferred)
    {
        var path = BattlefieldModeCatalog.ResolveMap(Mode, preferred);
        MapControl.BeginUpdate();
        try
        {
            MapControl.Items.Clear();
            foreach (var map in BattlefieldModeCatalog.MapsForMode(Mode))
            {
                var index = MapControl.Items.Add(new MapChoiceItem(map.LevelPath));
                if (map.LevelPath == path)
                    MapControl.SelectedIndex = index;
            }
        }
        finally
        {
            MapControl.EndUpdate();
        }
        ModeChanged?.Invoke();
    }

    public void ClearSelection()
    {
        foreach (var combo in new[] { _group, _variant, MapControl })
        {
            UiFactory.ClearComboBoxSelection(combo);
            UiFactory.DeferClearSelection(combo);
        }
    }

    private static HudComboBox CreateList() => new()
    {
        Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList
    };

    private sealed record GroupItem(BattlefieldModeGroup Group)
    {
        public override string ToString() => Loc.T(Group.ChineseName);
    }

    private sealed record ModeItem(BattlefieldModeDefinition Definition)
    {
        public override string ToString() => Definition.ModeId switch
        {
            "DakarSolo0" => Loc.T("单人"),
            "DakarDuo0" => Loc.T("双人"),
            "DakarSquad0" => Loc.T("小队"),
            "FrontlinesMedium0" => Loc.F("{0} 人", 32),
            "Frontlines0" => Loc.F("{0} 人", 64),
            "Rush0" or "SquadConquest0" => Loc.T("标准"),
            "RushLarge0" => Loc.T("大型"),
            "SquadConquestTMNT0" => Loc.T("锦标赛"),
            _ => Loc.T(Definition.ChineseName)
        };
    }
}
