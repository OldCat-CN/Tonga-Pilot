using System;
using System.Collections.Generic;

namespace TongaPilot.Core;

/// <summary>
/// Maps one launcher-owned BFV setting to a field published by the TONGA
/// public room directory. The reverse lookup is intentionally explicit: a
/// directory field is only used when the launcher has a confirmed legacy-v1
/// alias for the same underlying BFV setting.
/// </summary>
public sealed record PublicRoomSettingBinding(
    ServerSettingDefinition Definition,
    string GroupKey,
    string FieldKey);

/// <summary>
/// Read-only projection from the TONGA public directory's settings object to
/// the launcher's 49 native BFV field definitions. Only confirmed aliases are
/// mapped; unavailable fields stay unknown and are rendered by the UI as an
/// em dash. Public factors use 1.0 for 100 percent, while round time is already
/// a direct percentage. No value is inferred from the local saved profile.
/// </summary>
public static class PublicRoomSettingsCatalog
{
    private static readonly IReadOnlyList<PublicRoomSettingBinding> BindingList = BuildBindings();
    private static readonly Dictionary<string, PublicRoomSettingBinding> ByDefinitionKey = BuildIndex();

    public static IReadOnlyList<PublicRoomSettingBinding> All { get; } = BindingList;

    public static bool TryGetBinding(ServerSettingDefinition definition, out PublicRoomSettingBinding binding)
    {
        binding = null!;
        return definition is not null && ByDefinitionKey.TryGetValue(definition.Key, out binding!);
    }

    public static bool TryGetBoolean(
        PublicServerSettings? settings,
        ServerSettingDefinition definition,
        out bool value)
    {
        value = false;
        return settings is not null &&
               definition.Kind == ServerSettingValueKind.Boolean &&
               TryGetBinding(definition, out var binding) &&
               settings.TryGetBoolean(binding.GroupKey, binding.FieldKey, out value);
    }

    public static bool TryGetPercent(
        PublicServerSettings? settings,
        ServerSettingDefinition definition,
        out int percent)
    {
        percent = 0;
        if (settings is null ||
            definition.Kind is not (ServerSettingValueKind.Percent or ServerSettingValueKind.PercentFactor) ||
            !TryGetBinding(definition, out var binding) ||
            !settings.TryGetScale(binding.FieldKey, out var raw))
        {
            return false;
        }

        if (double.IsNaN(raw) || double.IsInfinity(raw))
            return false;

        var normalized = definition.Kind == ServerSettingValueKind.PercentFactor
            ? raw * 100d
            : raw;
        if (normalized < 0d || normalized > definition.MaxPercent)
            return false;

        percent = (int)Math.Round(normalized, MidpointRounding.AwayFromZero);
        return true;
    }

    private static IReadOnlyList<PublicRoomSettingBinding> BuildBindings()
    {
        var bindings = new List<PublicRoomSettingBinding>();
        foreach (var definition in ServerSettingsCatalog.All)
        {
            if (string.IsNullOrEmpty(definition.LegacyRuntimeKey))
                continue;

            var parts = definition.LegacyRuntimeKey.Split('/', 2);
            if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0)
                continue;

            bindings.Add(new PublicRoomSettingBinding(definition, parts[0], parts[1]));
        }
        return bindings.AsReadOnly();
    }

    private static Dictionary<string, PublicRoomSettingBinding> BuildIndex()
    {
        var index = new Dictionary<string, PublicRoomSettingBinding>(StringComparer.Ordinal);
        foreach (var binding in BindingList)
            index[binding.Definition.Key] = binding;
        return index;
    }
}
