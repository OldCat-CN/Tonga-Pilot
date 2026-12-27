namespace TongaPilot.Core;

public sealed class BotBehaviorDraft
{
    public Dictionary<string, string> Values { get; } = BotBehaviorCatalog.All.ToDictionary(x => x.Key, x => x.DefaultValue);
    public HashSet<string> Changed { get; } = new(StringComparer.Ordinal);
}

/// <summary>Reconciles the complete plugin snapshot with independent, unsent team drafts.</summary>
public sealed class BotBehaviorEditor
{
    private static readonly string[] Scopes = ["all", "team1", "team2"];
    private readonly Dictionary<string, BotBehaviorDraft> _drafts = Scopes.ToDictionary(x => x, _ => new BotBehaviorDraft());
    public BotBehaviorSnapshot? Snapshot { get; private set; }
    public IEnumerable<BotBehaviorDraft> Drafts => _drafts.Values;
    public BotBehaviorDraft Get(string scope) => _drafts[scope];

    public void Load(BotBehaviorProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        profile.Normalize();
        foreach (var scope in Scopes)
        {
            var draft = Get(scope);
            draft.Changed.Clear();
            foreach (var definition in BotBehaviorCatalog.All)
                draft.Values[definition.Key] = profile.ValuesFor(scope)[definition.Key];
        }
        Snapshot = null;
    }

    public void Invalidate() => Snapshot = null;

    public void Reconcile(BotBehaviorSnapshot snapshot, string? replaceScope = null)
    {
        if (replaceScope is not null) Get(replaceScope).Changed.Clear();
        Snapshot = snapshot;
        foreach (var scope in Scopes)
        {
            var draft = Get(scope);
            foreach (var definition in BotBehaviorCatalog.All)
                if (!draft.Changed.Contains(definition.Key))
                    draft.Values[definition.Key] = snapshot.Value(scope, definition.Key);
        }
    }
}
