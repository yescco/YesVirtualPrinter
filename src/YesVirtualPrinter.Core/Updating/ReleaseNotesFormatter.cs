using System.Text;
using System.Text.RegularExpressions;

namespace YesVirtualPrinter.Core.Updating;

/// <summary>
/// Converts GitHub release markdown notes into compact, readable plain text for the desktop banner.
/// </summary>
public static partial class ReleaseNotesFormatter
{
    private const int MaxFormattedLength = 16_384;
    private const string EmptyPlaceholder = "暂无更新说明。";

    /// <summary>
    /// Formats markdown release notes into bounded plain text.
    /// </summary>
    /// <param name="markdownBody">Raw markdown release notes from GitHub.</param>
    /// <returns>Formatted plain-text notes.</returns>
    public static string Format(string? markdownBody)
    {
        if (string.IsNullOrWhiteSpace(markdownBody))
        {
            return EmptyPlaceholder;
        }

        string normalized = markdownBody
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');

        string[] rawLines = normalized.Split('\n');
        var builder = new StringBuilder(Math.Min(normalized.Length, MaxFormattedLength));
        int consecutiveBlankLines = 0;

        foreach (string rawLine in rawLines)
        {
            string formattedLine = FormatLine(rawLine);
            if (formattedLine.Length == 0)
            {
                consecutiveBlankLines++;
                if (builder.Length == 0 || consecutiveBlankLines > 1)
                {
                    continue;
                }

                builder.Append('\n');
                continue;
            }

            consecutiveBlankLines = 0;
            if (builder.Length > 0 && builder[^1] != '\n')
            {
                builder.Append('\n');
            }

            builder.Append(formattedLine);
            if (builder.Length >= MaxFormattedLength)
            {
                break;
            }
        }

        string result = builder.ToString().Trim();
        if (result.Length == 0)
        {
            return EmptyPlaceholder;
        }

        if (result.Length > MaxFormattedLength)
        {
            int cutLength = char.IsHighSurrogate(result[MaxFormattedLength - 1])
                ? MaxFormattedLength - 1
                : MaxFormattedLength;
            result = string.Concat(result.AsSpan(0, cutLength), "…");
        }

        return result;
    }

    private static string FormatLine(string rawLine)
    {
        string trimmed = rawLine.Trim();
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        Match headingMatch = HeadingRegex().Match(trimmed);
        if (headingMatch.Success)
        {
            trimmed = headingMatch.Groups["title"].Value.Trim();
        }
        else if (trimmed.StartsWith("- ", StringComparison.Ordinal)
                 || trimmed.StartsWith("* ", StringComparison.Ordinal))
        {
            trimmed = $"• {trimmed[2..].Trim()}";
        }

        string unlinked = MarkdownLinkRegex().Replace(trimmed, static m => m.Groups["text"].Value);
        return unlinked
            .Replace("**", string.Empty, StringComparison.Ordinal)
            .Replace("__", string.Empty, StringComparison.Ordinal)
            .Replace("`", string.Empty, StringComparison.Ordinal)
            .Trim();
    }

    [GeneratedRegex(@"^#{1,6}\s+(?<title>.+)$", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 250)]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"\[(?<text>[^\]]+)\]\((?<url>[^)\s]+)\)", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 250)]
    private static partial Regex MarkdownLinkRegex();
}
