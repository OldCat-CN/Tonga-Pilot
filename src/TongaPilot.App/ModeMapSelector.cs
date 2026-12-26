using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>One mode-first selector for room setup, room consoles and rotation.</summary>
internal sealed class ModeMapSelector
{
    private readonly ComboBox _group = CreateList();
    private readonly ComboBox _variant = CreateList();
    private bool _binding;

    public TableLayoutPanel ModeControl { get; } = new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill, Margin = Padding.Empty
    };

    public ComboBox MapControl { get; } = CreateList();
    public string Mode => (_variant.SelectedItem as ModeItem)?.Definition.ModeId ?? string.Empty;
    public string Map => (MapControl.SelectedItem as MapChoiceItem)?.Value ?? string.Empty;
    public event Action? ModeChanged;

    public ModeMapSelector()
    {
        ModeControl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        ModeControl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        ModeControl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        ModeControl.Controls.Add(_group, 0, 0);
        ModeControl.Controls.Add(_variant, 0, 1);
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
        }
        finally
        {
            _binding = false;
        }
        SetMaps(map);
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

    private static ComboBox CreateList() => new HudComboBox
    {
        Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList
    };

    private sealed record GroupItem(BattlefieldModeGroup Group)
    {
        public override string ToString() => Loc.T(Group.ChineseName);
    }

    private sealed record ModeItem(BattlefieldModeDefinition Definition)
    {
        public override string ToString() => MapCatalog.ModeDisplayName(Definition.ModeId);
    }
}
