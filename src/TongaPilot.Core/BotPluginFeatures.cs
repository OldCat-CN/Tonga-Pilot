namespace TongaPilot.Core;

/// <summary>
/// Optional launcher adaptations generated on top of the pristine Tonga-Bots baseline.
/// </summary>
public sealed record BotPluginFeatureOptions(bool BehaviorSliders, bool Firestorm)
{
    public static BotPluginFeatureOptions All { get; } = new(true, true);

    public IReadOnlyList<string> ToMetadata() => new[]
    {
        BehaviorSliders ? "behaviorSliders" : null,
        Firestorm ? "firestorm" : null
    }.Where(x => x is not null).Cast<string>().ToArray();

    public static BotPluginFeatureOptions FromMetadata(IEnumerable<string>? features)
    {
        var values = features?.ToArray() ?? Array.Empty<string>();
        return new(
            values.Any(x => string.Equals(x, "behaviorSliders", StringComparison.OrdinalIgnoreCase)),
            values.Any(x => string.Equals(x, "firestorm", StringComparison.OrdinalIgnoreCase)));
    }
}
