using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TongaPilot.Core;

/// <summary>
/// Parsed representation of a TONGA ServerSettings.txt document. Known keys
/// are normalized by the catalog; unknown lines, comments and blank lines are
/// preserved verbatim. For duplicate known keys the last value wins.
/// </summary>
public sealed class ServerSettingsDocument
{
    private ServerSettingsDocument()
    {
    }

    public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);
    public List<string> ExtraLines { get; } = new();

    public static ServerSettingsDocument Parse(string? text)
    {
        var document = new ServerSettingsDocument();
        if (string.IsNullOrEmpty(text))
            return document;

        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        using var reader = new StringReader(normalized);
        while (reader.ReadLine() is { } rawLine)
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal) ||
                line.StartsWith("//", StringComparison.Ordinal))
            {
                document.ExtraLines.Add(rawLine);
                continue;
            }

            var split = line.IndexOfAny(new[] { ' ', '\t' });
            if (split <= 0 || split == line.Length - 1)
            {
                document.ExtraLines.Add(rawLine);
                continue;
            }

            var key = line[..split].Trim();
            var value = line[(split + 1)..].Trim();
            if (value.Length == 0)
            {
                document.ExtraLines.Add(rawLine);
                continue;
            }

            if (ServerSettingsCatalog.ByRawKey.ContainsKey(key) ||
                ServerSettingsMigration.IsLegacyKey(key))
                document.Values[key] = value;
            else
                document.ExtraLines.Add(rawLine);
        }

        return document;
    }

    public static ServerSettingsDocument FromProfile(ServerSettingsProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var document = new ServerSettingsDocument();
        foreach (var definition in ServerSettingsCatalog.Supported)
        {
            if (definition.RawKey is { } rawKey)
                document.Values[rawKey] = profile.GetRaw(definition);
        }

        document.ExtraLines.AddRange(profile.ExtraLines);
        return document;
    }

    /// <summary>
    /// Canonical TONGA text form: known keys in catalog order, followed by the
    /// preserved extra lines. Line endings are LF and the file is UTF-8
    /// without BOM when written by <see cref="Save"/>.
    /// </summary>
    public string Format()
    {
        var builder = new StringBuilder();
        var emittedRawKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in ServerSettingsCatalog.Supported)
        {
            if (definition.RawKey is not { } rawKey || !emittedRawKeys.Add(rawKey))
                continue;
            if (!Values.TryGetValue(rawKey, out var value) || string.IsNullOrWhiteSpace(value))
                continue;
            builder.Append(rawKey).Append(' ').Append(value.Trim()).Append('\n');
        }

        foreach (var line in ExtraLines)
            builder.Append(line).Append('\n');

        return builder.ToString();
    }

    public void Save(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(path, Format(), new UTF8Encoding(false));
    }
}
