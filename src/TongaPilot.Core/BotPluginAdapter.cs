using System.Text;
using System.Text.Json;

namespace TongaPilot.Core;

public sealed class BotPluginAdaptationException(
    string relativePath,
    string reason,
    int? editIndex = null,
    string? feature = null,
    bool canForce = true)
    : IOException($"Tonga-Bots integration is incompatible with {relativePath}: {reason}")
{
    public string RelativePath { get; } = relativePath;
    public string Reason { get; } = reason;
    public int? EditIndex { get; } = editIndex;
    public string? Feature { get; } = feature;
    public bool CanForce { get; } = canForce;
}

/// <summary>
/// Applies the checked-in behavior commands, slider bridge and manual population
/// integration to pristine upstream files. Existing generated files are never inputs.
/// </summary>
public static class BotPluginAdapter
{
    public const int Version = 2;
    private const string ResourcePrefix = "TongaPilot.Core.BotIntegration.";
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private sealed record Edit(string Before, string After, string? Feature = null);
    private sealed record FileEdits(string Path, Edit[] Edits);
    private sealed record Addition(string Path, string Resource, string? Feature = null);
    private sealed record Manifest(int Version, string[] Features, FileEdits[] Files, Addition[] Additions);

    public static IReadOnlyDictionary<string, byte[]> Adapt(IReadOnlyDictionary<string, byte[]> upstream) =>
        Adapt(upstream, BotPluginFeatureOptions.All);

    public static IReadOnlyDictionary<string, byte[]> Adapt(
        IReadOnlyDictionary<string, byte[]> upstream,
        BotPluginFeatureOptions features,
        bool force = false)
    {
        using var stream = OpenResource("adaptation.json");
        var manifest = JsonSerializer.Deserialize<Manifest>(stream,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("The embedded Bot integration definition is missing.");
        if (manifest.Version != Version ||
            !manifest.Features.SequenceEqual(["behaviorCommands", "launcherSliders", "manualPopulation"]))
            throw new InvalidDataException("The embedded Bot integration definition is unsupported.");
        var result = upstream.ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
        foreach (var file in manifest.Files)
        {
            if (!result.TryGetValue(file.Path, out var bytes))
                throw new BotPluginAdaptationException(
                    file.Path, "required upstream file is missing", canForce: false);
            string original;
            try { original = Utf8.GetString(bytes); }
            catch (DecoderFallbackException)
            {
                throw new BotPluginAdaptationException(
                    file.Path, "UTF-8 source is required", canForce: false);
            }

            // Map normalized offsets back to the original source so bytes outside
            // the declared edits and original newline styles remain intact.
            var normalized = new StringBuilder();
            var offsets = new List<int>();
            for (var i = 0; i < original.Length; i++)
            {
                if (original[i] == '\r' && i + 1 < original.Length && original[i + 1] == '\n')
                    continue;
                offsets.Add(i);
                normalized.Append(original[i]);
            }
            offsets.Add(original.Length);
            var source = normalized.ToString();
            var replacements = new List<(int Start, int End, string Text)>();
            var editIndex = 0;
            foreach (var edit in file.Edits.Where(edit => IsEnabled(edit.Feature, features)))
            {
                var start = source.IndexOf(edit.Before, StringComparison.Ordinal);
                var ambiguous = start >= 0 &&
                    source.IndexOf(edit.Before, start + 1, StringComparison.Ordinal) >= 0;
                if (edit.Before.Length == 0 || start < 0 || ambiguous)
                {
                    if (!force)
                        throw new BotPluginAdaptationException(
                            file.Path,
                            $"integration context is missing or ambiguous (edit {editIndex}, feature {edit.Feature ?? "base"}, context {edit.Before[..Math.Min(80, edit.Before.Length)]})",
                            editIndex,
                            edit.Feature);
                    // Keep the pristine text when a context disappeared. If a
                    // context is duplicated, the explicit force choice uses its
                    // first occurrence as a best-effort integration.
                    if (edit.Before.Length == 0 || start < 0)
                    {
                        editIndex++;
                        continue;
                    }
                }
                var rawStart = offsets[start];
                // Include a CR immediately before a normalized LF at a boundary.
                if (rawStart > 0 && original[rawStart] == '\n' && original[rawStart - 1] == '\r')
                    rawStart--;
                var rawEnd = offsets[start + edit.Before.Length];
                if (rawEnd > 0 && rawEnd < original.Length &&
                    original[rawEnd] == '\n' && original[rawEnd - 1] == '\r')
                    rawEnd--;
                var newline = original[rawStart..rawEnd].Contains("\r\n", StringComparison.Ordinal)
                    ? "\r\n" : "\n";
                replacements.Add((rawStart, rawEnd, edit.After.Replace("\n", newline, StringComparison.Ordinal)));
                editIndex++;
            }

            var ordered = replacements.OrderBy(x => x.Start).ToArray();
            var accepted = new List<(int Start, int End, string Text)>();
            foreach (var replacement in ordered)
            {
                if (accepted.Count > 0 && replacement.Start < accepted[^1].End)
                {
                    if (!force)
                        throw new BotPluginAdaptationException(file.Path, "integration contexts overlap");
                    continue;
                }
                accepted.Add(replacement);
            }
            var output = new StringBuilder(original);
            foreach (var edit in accepted.AsEnumerable().Reverse())
                output.Remove(edit.Start, edit.End - edit.Start).Insert(edit.Start, edit.Text);
            result[file.Path] = Utf8.GetBytes(output.ToString());
        }

        foreach (var addition in manifest.Additions.Where(addition => IsEnabled(addition.Feature, features)))
        {
            if (result.ContainsKey(addition.Path) && !force)
                throw new BotPluginAdaptationException(addition.Path, "upstream already defines this integration module");
            using var resource = OpenResource(addition.Resource);
            using var memory = new MemoryStream();
            resource.CopyTo(memory);
            result[addition.Path] = memory.ToArray();
        }
        return result;
    }

    private static bool IsEnabled(string? feature, BotPluginFeatureOptions options) => feature switch
    {
        null or "" => true,
        "behaviorSliders" => options.BehaviorSliders,
        "firestorm" => options.Firestorm,
        _ => false
    };

    private static Stream OpenResource(string name) =>
        typeof(BotPluginAdapter).Assembly.GetManifestResourceStream(ResourcePrefix + name)
        ?? throw new InvalidDataException("A required embedded Bot integration resource is missing.");
}
