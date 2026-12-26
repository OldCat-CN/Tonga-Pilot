using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

internal static class MapCatalog
{
    public static readonly string[] KnownMaps = BattlefieldMapCatalog.SelectableMaps
        .Select(map => map.LevelPath)
        .ToArray();

    public static readonly string[] KnownModes = BattlefieldModeCatalog.SelectableModes
        .Select(mode => mode.ModeId)
        .ToArray();

    public static string DisplayName(string mapPath)
    {
        if (string.IsNullOrWhiteSpace(mapPath))
            return Loc.T("未知地图");

        var segment = LastSegment(mapPath);
        if (BattlefieldMapCatalog.TryGetChineseName(mapPath, out var officialSource))
            return Loc.T(officialSource);

        // Keep unknown maps distinguishable instead of hiding them behind a
        // guessed official name. The host form still shows the raw value in
        // its "will send" hint.
        var fallback = segment;
        if (fallback.StartsWith("CMP_", StringComparison.OrdinalIgnoreCase))
            fallback = fallback[4..];
        else if (fallback.StartsWith("MP_", StringComparison.OrdinalIgnoreCase))
            fallback = fallback[3..];
        return fallback.Replace('_', ' ');
    }

    public static string ChoiceDisplayName(string mapPath)
    {
        var display = DisplayName(mapPath);
        var segment = LastSegment(mapPath);
        if (segment.Contains("WE_Grind", StringComparison.OrdinalIgnoreCase))
            return display + " " + Loc.T("（每周体验）");
        if (segment.EndsWith("_US", StringComparison.OrdinalIgnoreCase))
            return display + " " + Loc.T("（美军）");
        return display;
    }

    public static string ModeDisplayName(string mode)
    {
        if (string.IsNullOrWhiteSpace(mode) || string.Equals(mode.Trim(), "0", StringComparison.Ordinal))
            return Loc.T("未知模式");

        var source = BattlefieldModeCatalog.DisplayName(mode);
        return source.Length == 0 ? mode.Trim() : Loc.T(source);
    }

    public static MapChoiceItem? FindMapItem(ComboBox combo, string value)
    {
        foreach (var item in combo.Items)
        {
            if (item is MapChoiceItem choice &&
                string.Equals(choice.Value, value, StringComparison.OrdinalIgnoreCase))
                return choice;
        }
        return null;
    }

    public static ModeChoiceItem? FindModeItem(ComboBox combo, string value)
    {
        foreach (var item in combo.Items)
        {
            if (item is ModeChoiceItem choice &&
                string.Equals(choice.Value, value, StringComparison.OrdinalIgnoreCase))
                return choice;
        }
        return null;
    }

    public static string ReadMapValue(ComboBox combo)
    {
        // Fixed-list map selectors keep the internal value on the selected
        // item. The displayed text is localized and may still be the previous
        // language during a language switch, so never parse it back.
        if (combo.DropDownStyle == ComboBoxStyle.DropDownList &&
            combo.SelectedItem is MapChoiceItem fixedChoice)
        {
            return fixedChoice.Value;
        }

        var text = combo.Text.Trim();
        if (text.Length == 0)
            return string.Empty;

        if (combo.SelectedItem is MapChoiceItem selected &&
            string.Equals(selected.ToString(), text, StringComparison.CurrentCultureIgnoreCase))
            return selected.Value;

        foreach (var item in combo.Items)
        {
            if (item is not MapChoiceItem choice)
                continue;
            if (string.Equals(choice.Value, text, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(choice.ToString(), text, StringComparison.CurrentCultureIgnoreCase))
                return choice.Value;
        }

        return text;
    }

    public static string ReadModeValue(ComboBox combo)
    {
        if (combo.DropDownStyle == ComboBoxStyle.DropDownList &&
            combo.SelectedItem is ModeChoiceItem fixedChoice)
        {
            return fixedChoice.Value;
        }

        var text = combo.Text.Trim();
        if (text.Length == 0)
            return string.Empty;

        if (combo.SelectedItem is ModeChoiceItem selected &&
            string.Equals(selected.ToString(), text, StringComparison.CurrentCultureIgnoreCase))
            return selected.Value;

        foreach (var item in combo.Items)
        {
            if (item is not ModeChoiceItem choice)
                continue;
            if (string.Equals(choice.Value, text, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(choice.ToString(), text, StringComparison.CurrentCultureIgnoreCase))
                return choice.Value;
        }

        return text;
    }

    public static MapChoiceItem GetOrAddMapItem(ComboBox combo, string value)
    {
        var selectableValue = BattlefieldMapCatalog.ResolveSelection(value) ?? KnownMaps[0];
        var existing = FindMapItem(combo, selectableValue);
        if (existing is not null)
            return existing;
        var item = new MapChoiceItem(selectableValue);
        combo.Items.Add(item);
        return item;
    }

    public static ModeChoiceItem GetOrAddModeItem(ComboBox combo, string value)
    {
        var existing = FindModeItem(combo, value);
        if (existing is not null)
            return existing;
        var item = new ModeChoiceItem(value);
        combo.Items.Add(item);
        return item;
    }

    public static void SelectMapValue(ComboBox combo, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            combo.SelectedIndex = -1;
            combo.Text = string.Empty;
            return;
        }

        var item = GetOrAddMapItem(combo, value);
        SelectItem(combo, item);
    }

    public static void SelectModeValue(ComboBox combo, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            combo.SelectedIndex = -1;
            combo.Text = string.Empty;
            return;
        }

        var item = GetOrAddModeItem(combo, value);
        SelectItem(combo, item);
    }

    private static void SelectItem(ComboBox combo, object item)
    {
        var index = combo.Items.IndexOf(item);
        if (index < 0)
            return;

        if (combo.SelectedIndex == index)
            combo.SelectedIndex = -1;
        combo.SelectedIndex = index;
        UiFactory.ClearComboBoxSelection(combo);
    }

    public static string LastSegment(string mapPath)
    {
        if (string.IsNullOrWhiteSpace(mapPath))
            return string.Empty;
        var normalized = mapPath.Replace('\\', '/').TrimEnd('/');
        var slash = normalized.LastIndexOf('/');
        return slash >= 0 ? normalized[(slash + 1)..] : normalized;
    }

    /// <summary>
    /// Returns the embedded thumbnail key for a map path, or an empty string
    /// when no image is available. Unknown and custom maps use the fallback
    /// tile drawn by <see cref="MapThumbnailCache"/>.
    /// </summary>
    public static string ThumbnailKey(string mapPath)
    {
        var segment = LastSegment(mapPath);
        if (segment.Equals("DK_Norway", StringComparison.OrdinalIgnoreCase))
            return "DK_Norway";

        return BattlefieldMapCatalog.FindForDisplay(segment)?.InternalId switch
        {
            "MP_Escaut_US" => "MP_Escaut",
            "MP_Hannut_US" => "MP_Hannut",
            var id => id ?? string.Empty
        };
    }
}

internal sealed class MapChoiceItem
{
    public MapChoiceItem(string value) => Value = value;

    public string Value { get; }

    public override string ToString() => MapCatalog.ChoiceDisplayName(Value);
}

internal sealed class ModeChoiceItem
{
    public ModeChoiceItem(string value) => Value = value;

    public string Value { get; }

    public override string ToString() => MapCatalog.ModeDisplayName(Value);
}
