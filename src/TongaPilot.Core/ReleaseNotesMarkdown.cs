using System.Text;

namespace TongaPilot.Core;

public enum ReleaseNotesBlockKind
{
    Heading,
    Paragraph,
    BulletListItem,
    OrderedListItem,
    Quote,
    CodeBlock,
    ThematicBreak
}

[Flags]
public enum ReleaseNotesInlineStyle
{
    None = 0,
    Bold = 1,
    Italic = 2,
    Code = 4,
    Link = 8
}

public sealed record ReleaseNotesInline(
    string Text,
    ReleaseNotesInlineStyle Style = ReleaseNotesInlineStyle.None,
    string? LinkUrl = null);

public sealed record ReleaseNotesBlock(
    ReleaseNotesBlockKind Kind,
    int Level,
    IReadOnlyList<ReleaseNotesInline> Inlines,
    string? Marker = null,
    int IndentLevel = 0)
{
    public string PlainText => string.Concat(Inlines.Select(inline => inline.Text));
}

public sealed record ReleaseNotesDocument(IReadOnlyList<ReleaseNotesBlock> Blocks)
{
    public static ReleaseNotesDocument Empty { get; } = new(Array.Empty<ReleaseNotesBlock>());

    public bool IsEmpty => Blocks.Count == 0;

    public string PlainText => string.Join("\n", Blocks.Select(block => block.PlainText));
}

/// <summary>
/// Parses the small, read-only Markdown subset used by launcher release notes.
/// Remote notes are treated as text: raw HTML and images are never executed or
/// fetched, and only absolute HTTP(S) links become interactive in the UI.
/// </summary>
public static class ReleaseNotesMarkdown
{
    private const int MaxInlineDepth = 8;
    private const int MaxFailedLinkProbesPerBlock = 128;
    private const string EscapableCharacters = "\\`*_{}[]()#+-.!|>~";
    private static readonly IReadOnlyList<ReleaseNotesInline> NoInlines = Array.Empty<ReleaseNotesInline>();

    public static ReleaseNotesDocument Parse(string? markdown, string? releaseVersion = null)
    {
        if (string.IsNullOrWhiteSpace(markdown))
            return ReleaseNotesDocument.Empty;

        var normalized = markdown.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var blocks = new List<ReleaseNotesBlock>();
        var paragraph = new List<string>();

        void FlushParagraph()
        {
            if (paragraph.Count == 0)
                return;
            var text = string.Join("\n", paragraph);
            paragraph.Clear();
            blocks.Add(CreateInlineBlock(ReleaseNotesBlockKind.Paragraph, 0, text));
        }

        var index = 0;
        while (index < lines.Length)
        {
            var line = lines[index];
            if (string.IsNullOrWhiteSpace(line))
            {
                FlushParagraph();
                index++;
                continue;
            }

            var trimmed = line.TrimStart();
            if (TryReadFence(trimmed, out var fenceCharacter, out var fenceLength))
            {
                FlushParagraph();
                var codeLines = new List<string>();
                index++;
                while (index < lines.Length &&
                       !IsClosingFence(lines[index].TrimStart(), fenceCharacter, fenceLength))
                {
                    codeLines.Add(lines[index]);
                    index++;
                }
                if (index < lines.Length)
                    index++;
                blocks.Add(new ReleaseNotesBlock(
                    ReleaseNotesBlockKind.CodeBlock,
                    0,
                    new[] { new ReleaseNotesInline(string.Join("\n", codeLines)) }));
                continue;
            }

            if (TryReadHeading(trimmed, out var headingLevel, out var headingText))
            {
                FlushParagraph();
                blocks.Add(CreateInlineBlock(ReleaseNotesBlockKind.Heading, headingLevel, headingText));
                index++;
                continue;
            }

            if (IsThematicBreak(trimmed))
            {
                FlushParagraph();
                blocks.Add(new ReleaseNotesBlock(ReleaseNotesBlockKind.ThematicBreak, 0, NoInlines));
                index++;
                continue;
            }

            if (TryReadListItem(
                    line,
                    out var listKind,
                    out var marker,
                    out var indentLevel,
                    out var itemText))
            {
                FlushParagraph();
                var builder = new StringBuilder(itemText);
                index++;
                while (index < lines.Length &&
                       !string.IsNullOrWhiteSpace(lines[index]) &&
                       !StartsBlock(lines[index]))
                {
                    if (builder.Length > 0)
                        builder.Append('\n');
                    builder.Append(lines[index].Trim());
                    index++;
                }
                blocks.Add(CreateInlineBlock(listKind, 0, builder.ToString(), marker, indentLevel));
                continue;
            }

            if (trimmed.StartsWith('>'))
            {
                FlushParagraph();
                var quoteLines = new List<string>();
                while (index < lines.Length)
                {
                    var quoteLine = lines[index].TrimStart();
                    if (!quoteLine.StartsWith('>'))
                        break;
                    quoteLine = quoteLine[1..];
                    if (quoteLine.StartsWith(' '))
                        quoteLine = quoteLine[1..];
                    quoteLines.Add(quoteLine.TrimEnd());
                    index++;
                }
                blocks.Add(CreateInlineBlock(ReleaseNotesBlockKind.Quote, 0, string.Join("\n", quoteLines)));
                continue;
            }

            paragraph.Add(line.Trim());
            index++;
        }

        FlushParagraph();
        if (blocks.Count > 0 && IsDuplicateReleaseTitle(blocks[0], releaseVersion))
            blocks.RemoveAt(0);
        return new ReleaseNotesDocument(blocks.ToArray());
    }

    private static ReleaseNotesBlock CreateInlineBlock(
        ReleaseNotesBlockKind kind,
        int level,
        string text,
        string? marker = null,
        int indentLevel = 0)
    {
        var inlines = new List<ReleaseNotesInline>();
        AppendParsedInlines(inlines, text, ReleaseNotesInlineStyle.None, linkUrl: null, depth: 0);
        return new ReleaseNotesBlock(kind, level, inlines.Count == 0 ? NoInlines : inlines.ToArray(), marker, indentLevel);
    }

    private static bool IsDuplicateReleaseTitle(ReleaseNotesBlock block, string? releaseVersion)
    {
        if (block.Kind != ReleaseNotesBlockKind.Heading || block.Level != 1 ||
            string.IsNullOrWhiteSpace(releaseVersion))
            return false;

        var version = releaseVersion.Trim().TrimStart('v', 'V');
        if (version.Length == 0)
            return false;
        var title = block.PlainText.Trim();
        return string.Equals(title, "Tonga-Pilot " + version, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(title, "Tonga-Pilot v" + version, StringComparison.OrdinalIgnoreCase);
    }

    private static bool StartsBlock(string line)
    {
        var trimmed = line.TrimStart();
        if (trimmed.Length == 0)
            return false;
        return TryReadFence(trimmed, out _, out _) ||
               TryReadHeading(trimmed, out _, out _) ||
               IsThematicBreak(trimmed) ||
               TryReadListItem(line, out _, out _, out _, out _) ||
               trimmed.StartsWith('>');
    }

    private static bool TryReadFence(string trimmed, out char fenceCharacter, out int fenceLength)
    {
        fenceCharacter = '\0';
        fenceLength = 0;
        if (trimmed.Length < 3 || (trimmed[0] != '`' && trimmed[0] != '~'))
            return false;

        fenceCharacter = trimmed[0];
        while (fenceLength < trimmed.Length && trimmed[fenceLength] == fenceCharacter)
            fenceLength++;
        if (fenceLength < 3)
            return false;
        if (fenceCharacter == '`' && trimmed[fenceLength..].Contains('`'))
            return false;
        return true;
    }

    private static bool IsClosingFence(string trimmed, char fenceCharacter, int fenceLength)
    {
        if (trimmed.Length < fenceLength)
            return false;
        var count = 0;
        while (count < trimmed.Length && trimmed[count] == fenceCharacter)
            count++;
        return count >= fenceLength && string.IsNullOrWhiteSpace(trimmed[count..]);
    }

    private static bool TryReadHeading(string trimmed, out int level, out string content)
    {
        level = 0;
        content = string.Empty;
        while (level < trimmed.Length && level < 6 && trimmed[level] == '#')
            level++;
        if (level == 0 || level >= trimmed.Length ||
            (trimmed[level] != ' ' && trimmed[level] != '\t'))
            return false;

        content = trimmed[level..].Trim();
        var end = content.Length;
        while (end > 0 && content[end - 1] == '#')
            end--;
        if (end < content.Length && end > 0 &&
            (content[end - 1] == ' ' || content[end - 1] == '\t'))
            content = content[..end].TrimEnd();
        return true;
    }

    private static bool IsThematicBreak(string trimmed)
    {
        var marker = '\0';
        var count = 0;
        foreach (var character in trimmed)
        {
            if (character == ' ' || character == '\t')
                continue;
            if (character != '*' && character != '-' && character != '_')
                return false;
            if (marker == '\0')
                marker = character;
            else if (marker != character)
                return false;
            count++;
        }
        return count >= 3;
    }

    private static bool TryReadListItem(
        string line,
        out ReleaseNotesBlockKind kind,
        out string? marker,
        out int indentLevel,
        out string content)
    {
        kind = ReleaseNotesBlockKind.BulletListItem;
        marker = null;
        indentLevel = 0;
        content = string.Empty;

        var position = 0;
        var indentation = 0;
        while (position < line.Length && (line[position] == ' ' || line[position] == '\t'))
        {
            indentation += line[position] == '\t' ? 4 : 1;
            position++;
        }
        if (position >= line.Length)
            return false;

        indentLevel = Math.Min(4, indentation / 2);
        if (line[position] is '-' or '*' or '+')
        {
            if (position + 1 < line.Length && !char.IsWhiteSpace(line[position + 1]))
                return false;
            content = line[(position + 1)..].TrimStart();
            return true;
        }

        var digitStart = position;
        while (position < line.Length && line[position] >= '0' && line[position] <= '9')
            position++;
        if (position == digitStart || position >= line.Length || position - digitStart > 9 ||
            (line[position] != '.' && line[position] != ')'))
            return false;
        if (position + 1 < line.Length && !char.IsWhiteSpace(line[position + 1]))
            return false;

        kind = ReleaseNotesBlockKind.OrderedListItem;
        marker = line[digitStart..(position + 1)];
        content = line[(position + 1)..].TrimStart();
        return true;
    }

    private static void AppendParsedInlines(
        List<ReleaseNotesInline> output,
        string text,
        ReleaseNotesInlineStyle inheritedStyle,
        string? linkUrl,
        int depth)
    {
        var plain = new StringBuilder();
        var failedLinkProbes = 0;

        void FlushPlain()
        {
            if (plain.Length == 0)
                return;
            AddInline(output, plain.ToString(), inheritedStyle, linkUrl);
            plain.Clear();
        }

        var index = 0;
        while (index < text.Length)
        {
            var character = text[index];
            if (character == '\\' && index + 1 < text.Length &&
                EscapableCharacters.Contains(text[index + 1]))
            {
                plain.Append(text[index + 1]);
                index += 2;
                continue;
            }

            if (character == '`')
            {
                var fenceLength = CountRun(text, index, '`');
                var closing = FindClosingBackticks(text, index + fenceLength, fenceLength);
                if (closing >= 0)
                {
                    FlushPlain();
                    var code = text[(index + fenceLength)..closing].Replace('\n', ' ');
                    if (code.Length >= 2 && code[0] == ' ' && code[^1] == ' ' &&
                        !string.IsNullOrWhiteSpace(code))
                        code = code[1..^1];
                    AddInline(output, code, inheritedStyle | ReleaseNotesInlineStyle.Code, linkUrl);
                    index = closing + fenceLength;
                    continue;
                }

                plain.Append(text, index, fenceLength);
                index += fenceLength;
                continue;
            }

            if (character == '!' && index + 1 < text.Length && text[index + 1] == '[' &&
                !inheritedStyle.HasFlag(ReleaseNotesInlineStyle.Link) &&
                failedLinkProbes < MaxFailedLinkProbesPerBlock &&
                TryReadLink(text, index + 1, out var imageLabel, out _, out var imageEnd))
            {
                FlushPlain();
                AddInline(output, imageLabel, inheritedStyle, linkUrl);
                index = imageEnd;
                continue;
            }
            if (character == '!' && index + 1 < text.Length && text[index + 1] == '[' &&
                !inheritedStyle.HasFlag(ReleaseNotesInlineStyle.Link) &&
                failedLinkProbes < MaxFailedLinkProbesPerBlock)
            {
                failedLinkProbes++;
            }

            if (character == '[' &&
                !inheritedStyle.HasFlag(ReleaseNotesInlineStyle.Link) &&
                depth < MaxInlineDepth &&
                failedLinkProbes < MaxFailedLinkProbesPerBlock &&
                TryReadLink(text, index, out var label, out var destination, out var end))
            {
                FlushPlain();
                var safeUrl = NormalizeLinkUrl(destination);
                var labelStyle = inheritedStyle;
                if (safeUrl is not null)
                    labelStyle |= ReleaseNotesInlineStyle.Link;
                AppendParsedInlines(output, label, labelStyle, safeUrl ?? linkUrl, depth + 1);
                index = end;
                continue;
            }
            if (character == '[' &&
                !inheritedStyle.HasFlag(ReleaseNotesInlineStyle.Link) &&
                depth < MaxInlineDepth &&
                failedLinkProbes < MaxFailedLinkProbesPerBlock)
            {
                failedLinkProbes++;
            }

            if ((character == '*' || character == '_') && depth < MaxInlineDepth)
            {
                var runLength = CountRun(text, index, character);
                var delimiterLength = runLength >= 3 ? 3 : runLength == 2 ? 2 : 1;
                if (delimiterLength == 1 && character == '_' && index > 0 &&
                    char.IsLetterOrDigit(text[index - 1]))
                {
                    plain.Append(character);
                    index++;
                    continue;
                }

                var closing = FindClosingEmphasis(text, index + delimiterLength, character, delimiterLength);
                if (closing >= 0)
                {
                    var inner = text.Substring(index + delimiterLength, closing - index - delimiterLength);
                    if (inner.Length > 0 && !char.IsWhiteSpace(inner[0]) &&
                        !char.IsWhiteSpace(inner[^1]))
                    {
                        FlushPlain();
                        var childStyle = inheritedStyle;
                        if (delimiterLength >= 2)
                            childStyle |= ReleaseNotesInlineStyle.Bold;
                        if (delimiterLength != 2)
                            childStyle |= ReleaseNotesInlineStyle.Italic;
                        AppendParsedInlines(output, inner, childStyle, linkUrl, depth + 1);
                        index = closing + delimiterLength;
                        continue;
                    }
                }

                plain.Append(text, index, delimiterLength);
                index += delimiterLength;
                continue;
            }

            plain.Append(character);
            index++;
        }

        FlushPlain();
    }

    private static int CountRun(string text, int start, char character)
    {
        var count = 0;
        while (start + count < text.Length && text[start + count] == character)
            count++;
        return count;
    }

    private static int FindClosingBackticks(string text, int start, int length)
    {
        var index = start;
        while (index < text.Length)
        {
            if (text[index] != '`')
            {
                index++;
                continue;
            }
            var run = CountRun(text, index, '`');
            if (run == length)
                return index;
            index += run;
        }
        return -1;
    }

    private static int FindClosingEmphasis(string text, int start, char character, int length)
    {
        for (var index = start; index <= text.Length - length; index++)
        {
            if (text[index] != character)
                continue;
            var run = CountRun(text, index, character);
            if (run != length)
            {
                index += run - 1;
                continue;
            }
            if (character == '_' && index > 0 && char.IsLetterOrDigit(text[index - 1]))
                continue;
            if (character == '_' && index + length < text.Length &&
                char.IsLetterOrDigit(text[index + length]))
                continue;
            return index;
        }
        return -1;
    }

    private static bool TryReadLink(
        string text,
        int start,
        out string label,
        out string destination,
        out int end)
    {
        label = string.Empty;
        destination = string.Empty;
        end = start + 1;
        if (start >= text.Length || text[start] != '[')
            return false;

        var bracketDepth = 0;
        var closeBracket = -1;
        for (var index = start + 1; index < text.Length; index++)
        {
            if (text[index] == '\\')
            {
                index++;
                continue;
            }
            if (text[index] == '[')
                bracketDepth++;
            else if (text[index] == ']')
            {
                if (bracketDepth == 0)
                {
                    closeBracket = index;
                    break;
                }
                bracketDepth--;
            }
        }
        if (closeBracket < 0 || closeBracket + 1 >= text.Length || text[closeBracket + 1] != '(')
            return false;

        var parentheses = 1;
        var inAngleDestination = false;
        var closingParenthesis = -1;
        for (var index = closeBracket + 2; index < text.Length; index++)
        {
            if (text[index] == '\\')
            {
                index++;
                continue;
            }
            if (inAngleDestination)
            {
                if (text[index] == '>')
                    inAngleDestination = false;
                continue;
            }
            if (text[index] == '<')
            {
                inAngleDestination = true;
                continue;
            }
            if (text[index] == '(')
            {
                parentheses++;
                continue;
            }
            if (text[index] != ')')
                continue;
            parentheses--;
            if (parentheses == 0)
            {
                closingParenthesis = index;
                break;
            }
        }
        if (closingParenthesis < 0)
            return false;

        label = text[(start + 1)..closeBracket];
        var rawDestination = text[(closeBracket + 2)..closingParenthesis].Trim();
        if (rawDestination.StartsWith('<'))
        {
            var angleEnd = rawDestination.IndexOf('>');
            if (angleEnd > 1)
                rawDestination = rawDestination[1..angleEnd];
        }
        else
        {
            var whitespace = rawDestination.IndexOfAny(new[] { ' ', '\t', '\n' });
            if (whitespace >= 0)
                rawDestination = rawDestination[..whitespace];
        }
        destination = rawDestination;
        end = closingParenthesis + 1;
        return true;
    }

    private static string? NormalizeLinkUrl(string destination)
    {
        if (!Uri.TryCreate(destination, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host))
            return null;
        return uri.AbsoluteUri;
    }

    private static void AddInline(
        List<ReleaseNotesInline> output,
        string text,
        ReleaseNotesInlineStyle style,
        string? linkUrl)
    {
        if (text.Length == 0)
            return;
        if (output.Count > 0)
        {
            var last = output[^1];
            if (last.Style == style && string.Equals(last.LinkUrl, linkUrl, StringComparison.Ordinal))
            {
                output[^1] = last with { Text = last.Text + text };
                return;
            }
        }
        output.Add(new ReleaseNotesInline(text, style, linkUrl));
    }
}
