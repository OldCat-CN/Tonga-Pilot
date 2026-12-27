using System.Text;
using System.Text.Json;

namespace TongaPilot.Core;

/// <summary>
/// Launcher-owned Bot behavior values. The profile is deliberately separate
/// from the live plugin bridge so the main menu can save a configuration before
/// a hosted room exists.
/// </summary>
public sealed class BotBehaviorProfile
{
    public const int CurrentSchemaVersion = 1;
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public bool IsConfigured { get; set; }
    public Dictionary<string, string> All { get; set; } = CreateValues();
    public Dictionary<string, string> Team1 { get; set; } = CreateValues();
    public Dictionary<string, string> Team2 { get; set; } = CreateValues();
    public List<string> Team1Overrides { get; set; } = new();
    public List<string> Team2Overrides { get; set; } = new();

    public static BotBehaviorProfile CreateDefault()
    {
        var profile = new BotBehaviorProfile();
        profile.Normalize();
        return profile;
    }

    public static BotBehaviorProfile Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return CreateDefault();
            var profile = JsonSerializer.Deserialize<BotBehaviorProfile>(
                File.ReadAllText(path, Encoding.UTF8), JsonHelpers.PrettyOptions) ?? CreateDefault();
            profile.Normalize();
            return profile;
        }
        catch
        {
            return CreateDefault();
        }
    }

    public void Save(string path)
    {
        Normalize();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonHelpers.PrettyOptions) + Environment.NewLine,
            new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    public Dictionary<string, string> ValuesFor(string scope) => scope switch
    {
        "all" => All,
        "team1" => Team1,
        "team2" => Team2,
        _ => throw new ArgumentException("Invalid Bot behavior scope.", nameof(scope))
    };

    public IReadOnlyList<string> OverridesFor(string scope) => scope switch
    {
        "team1" => Team1Overrides,
        "team2" => Team2Overrides,
        "all" => Array.Empty<string>(),
        _ => throw new ArgumentException("Invalid Bot behavior scope.", nameof(scope))
    };

    public void Apply(string scope, IReadOnlyDictionary<string, string> values)
    {
        var target = ValuesFor(scope);
        foreach (var pair in values)
        {
            var definition = BotBehaviorCatalog.Get(pair.Key);
            if (!definition.IsValid(pair.Value))
                throw new ArgumentException("Invalid Bot behavior value.", nameof(values));
            target[pair.Key] = pair.Value;
            if (scope == "team1" && !Team1Overrides.Contains(pair.Key, StringComparer.Ordinal))
                Team1Overrides.Add(pair.Key);
            else if (scope == "team2" && !Team2Overrides.Contains(pair.Key, StringComparer.Ordinal))
                Team2Overrides.Add(pair.Key);
        }

        if (scope == "all")
        {
            foreach (var pair in values)
            {
                Team1Overrides.RemoveAll(x => string.Equals(x, pair.Key, StringComparison.Ordinal));
                Team2Overrides.RemoveAll(x => string.Equals(x, pair.Key, StringComparison.Ordinal));
                Team1[pair.Key] = pair.Value;
                Team2[pair.Key] = pair.Value;
            }
        }
        IsConfigured = true;
        Normalize();
    }

    public BotBehaviorProfile Clone()
    {
        var clone = new BotBehaviorProfile
        {
            SchemaVersion = SchemaVersion,
            IsConfigured = IsConfigured,
            All = new Dictionary<string, string>(All, StringComparer.Ordinal),
            Team1 = new Dictionary<string, string>(Team1, StringComparer.Ordinal),
            Team2 = new Dictionary<string, string>(Team2, StringComparer.Ordinal),
            Team1Overrides = new List<string>(Team1Overrides),
            Team2Overrides = new List<string>(Team2Overrides)
        };
        clone.Normalize();
        return clone;
    }

    public void Normalize()
    {
        SchemaVersion = CurrentSchemaVersion;
        All = NormalizeValues(All);
        Team1 = NormalizeValues(Team1);
        Team2 = NormalizeValues(Team2);
        Team1Overrides = NormalizeOverrides(Team1Overrides);
        Team2Overrides = NormalizeOverrides(Team2Overrides);
    }

    private static Dictionary<string, string> CreateValues() =>
        BotBehaviorCatalog.All.ToDictionary(x => x.Key, x => x.DefaultValue, StringComparer.Ordinal);

    private static Dictionary<string, string> NormalizeValues(Dictionary<string, string>? values)
    {
        values ??= new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var definition in BotBehaviorCatalog.All)
        {
            if (!values.TryGetValue(definition.Key, out var value) || !definition.IsValid(value))
                values[definition.Key] = definition.DefaultValue;
        }
        foreach (var key in values.Keys.Where(key => BotBehaviorCatalog.All.All(x => x.Key != key)).ToArray())
            values.Remove(key);
        return new Dictionary<string, string>(values, StringComparer.Ordinal);
    }

    private static List<string> NormalizeOverrides(IEnumerable<string>? values) =>
        (values ?? Array.Empty<string>())
            .Where(key => BotBehaviorCatalog.All.Any(x => x.Key == key))
            .Distinct(StringComparer.Ordinal)
            .ToList();
}
