using TongaPilot.Core;

namespace TongaPilot.Application.Presentation;

public sealed record RoomRuleRow(string Key, string Label, string Value, bool IsKnown);

public sealed record RoomRuleGroup(string Title, IReadOnlyList<RoomRuleRow> Rules);

public sealed record RoomRuleColumns(
    IReadOnlyList<RoomRuleGroup> Left,
    IReadOnlyList<RoomRuleGroup> Right)
{
    public static RoomRuleColumns Empty { get; } = new(
        Array.Empty<RoomRuleGroup>(),
        Array.Empty<RoomRuleGroup>());
}

/// <summary>
/// Shared read-only presentation for the two room-detail pages. The rows use
/// the launcher's 49 native BFV settings, grouping and labels. Public TONGA
/// fields are only read through confirmed aliases; a field not published by
/// Tonga or not present in a LAN rule snapshot is shown as an em dash and is
/// never replaced with the user's local saved values.
/// </summary>
public static class RoomRulePresentation
{
    public const string MissingValue = "——";

    public static RoomRuleColumns ForPublicSettings(PublicServerSettings? settings) =>
        Build(definition =>
        {
            if (definition.Kind == ServerSettingValueKind.Boolean)
            {
                if (!PublicRoomSettingsCatalog.TryGetBoolean(settings, definition, out var enabled))
                    return null;
                return LauncherLocalization.T(enabled ? "启用" : "禁用");
            }

            if (!PublicRoomSettingsCatalog.TryGetPercent(settings, definition, out var percent))
                return null;
            return percent + "%";
        });

    public static RoomRuleColumns ForProfile(ServerSettingsProfile? profile) =>
        Build(definition =>
        {
            if (profile is null)
                return null;
            if (definition.Kind == ServerSettingValueKind.Boolean)
                return LauncherLocalization.T(profile.GetBoolean(definition) ? "启用" : "禁用");
            return profile.GetPercent(definition) + "%";
        });

    private static RoomRuleColumns Build(Func<ServerSettingDefinition, string?> readValue)
    {
        var groups = new List<RoomRuleGroup>();
        foreach (var group in ServerSettingsCatalog.Groups)
        {
            var rows = new List<RoomRuleRow>();
            foreach (var definition in ServerSettingsCatalog.InGroup(group.Group))
            {
                var value = readValue(definition);
                rows.Add(new RoomRuleRow(
                    definition.Key,
                    LauncherLocalization.T(definition.Label),
                    value ?? MissingValue,
                    value is not null));
            }
            groups.Add(new RoomRuleGroup(
                LauncherLocalization.T(group.Label),
                rows.AsReadOnly()));
        }

        var split = groups.Count / 2;
        return new RoomRuleColumns(
            groups.Take(split).ToArray(),
            groups.Skip(split).ToArray());
    }
}
