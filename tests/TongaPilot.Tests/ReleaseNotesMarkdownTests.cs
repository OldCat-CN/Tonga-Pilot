using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static Task ReleaseNotesMarkdownSubset()
    {
        const string source = """
            # Tonga-Pilot 1.4.0

            ## 新增

            - 界面改用 WinUI 3 重构。
            - 新增更新日志缓存

            ## 修复

            - 修复 **首帧** 与 `runtime\` 的问题。
            - 支持 [发布页](https://example.com/notes?a=1) 和 [危险](javascript:alert(1))。

            ### 细节

            > 提示 `**保留**`

            1. 第一步
            2. 第二步

            ```powershell
            Write-Host "**literal**"
            ```

            ---
            """;

        var document = ReleaseNotesMarkdown.Parse(source, "1.4.0");
        Check(document.Blocks.Count == 12, "the release-notes subset should preserve every supported block");
        Check(document.Blocks[0].Kind == ReleaseNotesBlockKind.Heading &&
              document.Blocks[0].Level == 2 &&
              document.Blocks[0].PlainText == "新增" &&
              document.Blocks[3].PlainText == "修复",
            "level-two headings should be parsed after the duplicate version title is suppressed");
        Check(!document.PlainText.Contains("Tonga-Pilot 1.4.0", StringComparison.Ordinal),
            "the duplicate first-level release title must not be rendered");
        Check(document.Blocks[1].Kind == ReleaseNotesBlockKind.BulletListItem &&
              document.Blocks[1].PlainText == "界面改用 WinUI 3 重构。" &&
              document.Blocks[2].PlainText == "新增更新日志缓存",
            "unordered list items should be parsed without their leading markers");

        var formatted = document.Blocks[4];
        Check(formatted.Kind == ReleaseNotesBlockKind.BulletListItem &&
              formatted.Inlines.Any(inline => inline.Text == "首帧" &&
                                               inline.Style.HasFlag(ReleaseNotesInlineStyle.Bold)),
            "strong emphasis should become a semantic inline style");
        var code = formatted.Inlines.SingleOrDefault(inline => inline.Style.HasFlag(ReleaseNotesInlineStyle.Code));
        Check(code is not null && code.Text == "runtime\\" && code.LinkUrl is null,
            "inline code should lose its backticks and keep its literal content");

        var linked = document.Blocks[5];
        Check(linked.Inlines.Any(inline => inline.Text == "发布页" &&
                                           inline.Style.HasFlag(ReleaseNotesInlineStyle.Link) &&
                                           inline.LinkUrl == "https://example.com/notes?a=1"),
            "an absolute HTTPS link should keep its label and safe destination");
        Check(linked.Inlines.Any(inline => inline.Text.Contains("危险", StringComparison.Ordinal) &&
                                           !inline.Style.HasFlag(ReleaseNotesInlineStyle.Link) &&
                                           inline.LinkUrl is null) &&
              linked.Inlines.Where(inline => inline.Style.HasFlag(ReleaseNotesInlineStyle.Link))
                  .All(inline => inline.LinkUrl == "https://example.com/notes?a=1") &&
              linked.PlainText.Contains("危险", StringComparison.Ordinal),
            "non-HTTP links must degrade to plain label text");

        Check(document.Blocks[6].Kind == ReleaseNotesBlockKind.Heading &&
              document.Blocks[6].Level == 3 &&
              document.Blocks[6].PlainText == "细节",
            "lower-level headings should retain their heading level");
        var quoteCode = document.Blocks[7].Inlines.SingleOrDefault(inline =>
            inline.Style.HasFlag(ReleaseNotesInlineStyle.Code));
        Check(document.Blocks[7].Kind == ReleaseNotesBlockKind.Quote &&
              quoteCode is not null && quoteCode.Text == "**保留**" &&
              !quoteCode.Style.HasFlag(ReleaseNotesInlineStyle.Bold),
            "code spans inside blockquotes must not be re-parsed as emphasis");
        Check(document.Blocks[8].Kind == ReleaseNotesBlockKind.OrderedListItem &&
              document.Blocks[8].Marker == "1." &&
              document.Blocks[8].PlainText == "第一步" &&
              document.Blocks[9].Marker == "2.",
            "ordered lists should preserve their markers");
        Check(document.Blocks[10].Kind == ReleaseNotesBlockKind.CodeBlock &&
              document.Blocks[10].PlainText == "Write-Host \"**literal**\"" &&
              document.Blocks[10].Inlines.All(inline => inline.Style == ReleaseNotesInlineStyle.None),
            "fenced code blocks should stay literal");
        Check(document.Blocks[11].Kind == ReleaseNotesBlockKind.ThematicBreak,
            "a thematic break should remain a structural block");

        var originalTitle = ReleaseNotesMarkdown.Parse(source);
        Check(originalTitle.Blocks[0].Kind == ReleaseNotesBlockKind.Heading &&
              originalTitle.Blocks[0].Level == 1 &&
              originalTitle.Blocks[0].PlainText == "Tonga-Pilot 1.4.0",
            "the original heading should stay available when no release version is supplied");

        var formattedText = ReleaseNotesMarkdown.Parse(
            "`a **b**` and **strong** and ***both*** and snake_case_name");
        var runs = formattedText.Blocks.Single().Inlines;
        Check(runs.Any(inline => inline.Text == "a **b**" && inline.Style.HasFlag(ReleaseNotesInlineStyle.Code)),
            "emphasis markers inside code spans must stay literal");
        Check(runs.Any(inline => inline.Text == "strong" && inline.Style.HasFlag(ReleaseNotesInlineStyle.Bold)) &&
              runs.Any(inline => inline.Text == "both" &&
                                 inline.Style.HasFlag(ReleaseNotesInlineStyle.Bold) &&
                                 inline.Style.HasFlag(ReleaseNotesInlineStyle.Italic)) &&
              runs.Any(inline => inline.Text.Contains("snake_case_name", StringComparison.Ordinal) &&
                                 !inline.Style.HasFlag(ReleaseNotesInlineStyle.Italic)),
            "bold, italic and underscore identifier handling should match the supported subset");

        var image = ReleaseNotesMarkdown.Parse("![替代文本](https://example.com/pic.png)");
        Check(image.Blocks.Single().PlainText == "替代文本" &&
              image.Blocks.Single().Inlines.All(inline => !inline.Style.HasFlag(ReleaseNotesInlineStyle.Link)),
            "image syntax should degrade to its label instead of creating a remote image or link");

        var hardBreakAndHeading = ReleaseNotesMarkdown.Parse("## 标题 ##\r\n\r\n- 项\r\n\r\n*未闭合");
        Check(hardBreakAndHeading.Blocks[0].PlainText == "标题" &&
              hardBreakAndHeading.Blocks[1].PlainText == "项" &&
              hardBreakAndHeading.Blocks[2].PlainText == "*未闭合",
            "CRLF input, optional heading hashes and unmatched markers should degrade safely");
        Check(ReleaseNotesMarkdown.Parse(" \r\n\t").IsEmpty,
            "blank release notes must produce an empty document");
        Check(!ReleaseNotesMarkdown.Parse("# Another title\n\nBody", "1.4.0").Blocks[0].PlainText
                  .Equals("Body", StringComparison.Ordinal),
            "unrelated first-level headings must not be suppressed");

        var bracketBomb = new string('[', 12000);
        var bracketBombDocument = ReleaseNotesMarkdown.Parse(bracketBomb);
        Check(bracketBombDocument.Blocks.Count == 1 && bracketBombDocument.PlainText == bracketBomb,
            "unmatched bracket-heavy input should degrade literally without repeated full-text scans");
        return Task.CompletedTask;
    }
}
