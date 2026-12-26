using System;
using System.Collections.Generic;
using System.Globalization;

namespace TongaPilot.Core;

public enum RotationTextErrorKind
{
    Empty,
    InvalidLine,
    IncompatiblePair
}

public readonly record struct RotationTextError(RotationTextErrorKind Kind, int LineNumber);

/// <summary>
/// Parser/normalizer for the <c>maprotation</c> command's <c>m_Value</c> text.
/// The parser is UI-independent; pages map the error kind to localized text.
/// </summary>
public static class RotationText
{
    public static bool TryNormalize(
        string? text,
        out string normalized,
        out RotationTextError? error)
    {
        var lines = new List<string>();
        var rawLines = (text ?? string.Empty)
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n');
        for (var i = 0; i < rawLines.Length; i++)
        {
            var line = rawLines[i].Trim();
            if (line.Length == 0)
                continue;

            var parts = line.Split(';');
            if (parts.Length != 3 ||
                parts[0].Trim().Length == 0 ||
                parts[1].Trim().Length == 0 ||
                !int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rounds) ||
                rounds < 1)
            {
                normalized = string.Empty;
                error = new RotationTextError(RotationTextErrorKind.InvalidLine, i + 1);
                return false;
            }

            var mode = BattlefieldModeCatalog.Find(parts[1]);
            var path = parts[0].Trim();
            if (mode is null || !BattlefieldModeCatalog.IsCompatible(path, mode.ModeId))
            {
                normalized = string.Empty;
                error = new RotationTextError(RotationTextErrorKind.IncompatiblePair, i + 1);
                return false;
            }

            lines.Add(BattlefieldMapCatalog.ResolveSelection(path) + ";" + mode.ModeId + ";" +
                      rounds.ToString(CultureInfo.InvariantCulture));
        }

        if (lines.Count == 0)
        {
            normalized = string.Empty;
            error = new RotationTextError(RotationTextErrorKind.Empty, 0);
            return false;
        }

        normalized = string.Join("\n", lines) + "\n";
        error = null;
        return true;
    }
}
