using System.Diagnostics;
using System.Text;

namespace PandaBrowser.Engine;

public readonly record struct HtmlScanResult(
    string Title,
    string Text,
    int LinkCount,
    int ScriptCount,
    long ParseMicroseconds
);

public static class HtmlScanner
{
    public static HtmlScanResult ParseDocument(ReadOnlySpan<char> html)
    {
        var sw = Stopwatch.StartNew();
        var title = new StringBuilder();
        var text = new StringBuilder();
        int linkCount = 0;
        int scriptCount = 0;
        bool inTitle = false;
        bool lastWasSpace = true;

        int i = 0;
        while (i < html.Length)
        {
            int lt = html[i..].IndexOf('<');
            if (lt < 0)
            {
                AppendNormalized(html[i..], inTitle ? title : text, ref lastWasSpace);
                break;
            }

            if (lt > 0)
            {
                AppendNormalized(html.Slice(i, lt), inTitle ? title : text, ref lastWasSpace);
            }

            int tagStart = i + lt;
            // HTML comments
            if (StartsWith(html[(tagStart + 1)..], "!--"))
            {
                int endComment = html[(tagStart + 4)..].IndexOf("-->");
                i = endComment >= 0 ? tagStart + 4 + endComment + 3 : html.Length;
                continue;
            }

            int gtOffset = html[tagStart..].IndexOf('>');
            if (gtOffset < 0) break;

            var inner = html.Slice(tagStart + 1, gtOffset - 1).Trim();
            i = tagStart + gtOffset + 1;

            if (inner.Length == 0) continue;

            bool closing = inner[0] == '/';
            if (closing) inner = inner[1..].TrimStart();

            int nameEnd = 0;
            while (nameEnd < inner.Length && !char.IsWhiteSpace(inner[nameEnd]) && inner[nameEnd] != '/')
                nameEnd++;
            var tagName = inner[..nameEnd];

            if (tagName.Equals("title", StringComparison.OrdinalIgnoreCase))
            {
                inTitle = !closing;
                continue;
            }

            if (!closing && tagName.Equals("script", StringComparison.OrdinalIgnoreCase))
            {
                scriptCount++;
                i = SkipRawElement(html, i, "</script>");
                continue;
            }

            if (!closing && tagName.Equals("style", StringComparison.OrdinalIgnoreCase))
            {
                i = SkipRawElement(html, i, "</style>");
                continue;
            }

            if (!closing && tagName.Equals("a", StringComparison.OrdinalIgnoreCase))
            {
                linkCount++;
            }

            if (IsBlockTag(tagName) && text.Length > 0 && !lastWasSpace)
            {
                text.Append(' ');
                lastWasSpace = true;
            }
        }

        sw.Stop();
        long micros = sw.ElapsedTicks * 1_000_000L / Stopwatch.Frequency;

        return new HtmlScanResult(
            Title: title.ToString().Trim(),
            Text: text.ToString().Trim(),
            LinkCount: linkCount,
            ScriptCount: scriptCount,
            ParseMicroseconds: micros
        );
    }

    private static int SkipRawElement(ReadOnlySpan<char> html, int start, string closeTag)
    {
        int found = html[start..].IndexOf(closeTag, StringComparison.OrdinalIgnoreCase);
        if (found < 0) return html.Length;
        int end = html[(start + found)..].IndexOf('>');
        return end >= 0 ? start + found + end + 1 : html.Length;
    }

    private static void AppendNormalized(ReadOnlySpan<char> slice, StringBuilder target, ref bool lastWasSpace)
    {
        foreach (var ch in slice)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace && target.Length > 0)
                {
                    target.Append(' ');
                    lastWasSpace = true;
                }
            }
            else
            {
                target.Append(ch);
                lastWasSpace = false;
            }
        }
    }

    private static bool StartsWith(ReadOnlySpan<char> span, string value) =>
        span.StartsWith(value, StringComparison.Ordinal);

    private static bool IsBlockTag(ReadOnlySpan<char> tag) =>
        tag.Equals("p", StringComparison.OrdinalIgnoreCase) ||
        tag.Equals("div", StringComparison.OrdinalIgnoreCase) ||
        tag.Equals("br", StringComparison.OrdinalIgnoreCase) ||
        tag.Equals("li", StringComparison.OrdinalIgnoreCase) ||
        tag.Equals("h1", StringComparison.OrdinalIgnoreCase) ||
        tag.Equals("h2", StringComparison.OrdinalIgnoreCase) ||
        tag.Equals("h3", StringComparison.OrdinalIgnoreCase);
}
