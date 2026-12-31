using System.Text;
using System.Text.RegularExpressions;
using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Protocol;

/// <summary>
/// Detects the print protocol of a non-empty raw payload.
/// </summary>
public static partial class ProtocolSniffer
{
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];
    private static readonly byte[] UelHeader = "\x1B%-12345X"u8.ToArray();
    private static readonly byte[] PostScriptMagic = "%!PS"u8.ToArray();

    /// <summary>
    /// Sniffs the protocol of <paramref name="payload"/> according to priority order.
    /// </summary>
    /// <param name="payload">Non-empty raw print payload bytes.</param>
    /// <returns>The detected <see cref="DetectedProtocol"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="payload"/> is empty.</exception>
    public static DetectedProtocol Sniff(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty)
        {
            throw new ArgumentException("Print payload cannot be empty.", nameof(payload));
        }

        ReadOnlySpan<byte> body = SkipPrefixAndPjl(payload, out bool hasPjlPostScript);

        if (IsPostScript(body, hasPjlPostScript))
        {
            return DetectedProtocol.PostScript;
        }

        if (IsZpl(body))
        {
            return DetectedProtocol.Zpl;
        }

        if (IsCpcl(body))
        {
            return DetectedProtocol.Cpcl;
        }

        if (ContainsEscPosSequence(payload))
        {
            return DetectedProtocol.EscPos;
        }

        return DetectedProtocol.PlainText;
    }

    private static ReadOnlySpan<byte> SkipPrefixAndPjl(
        ReadOnlySpan<byte> payload,
        out bool hasPjlPostScript)
    {
        hasPjlPostScript = false;
        ReadOnlySpan<byte> span = payload;

        if (span.StartsWith(Utf8Bom))
        {
            span = span[Utf8Bom.Length..];
        }

        while (!span.IsEmpty)
        {
            span = TrimLeadingControlAndWhitespace(span);

            if (StartsWithUel(span))
            {
                span = span[UelHeader.Length..];
                continue;
            }

            if (StartsWithAsciiIgnoreCase(span, "@PJL"u8))
            {
                int newlineIndex = span.IndexOf((byte)'\n');
                ReadOnlySpan<byte> line = newlineIndex >= 0 ? span[..newlineIndex] : span;
                if (IsPjlPostScriptDirective(line))
                {
                    hasPjlPostScript = true;
                }

                span = newlineIndex >= 0 ? span[(newlineIndex + 1)..] : ReadOnlySpan<byte>.Empty;
                continue;
            }

            break;
        }

        return span;
    }

    private static ReadOnlySpan<byte> TrimLeadingControlAndWhitespace(ReadOnlySpan<byte> span)
    {
        int index = 0;
        while (index < span.Length && IsIgnorableLeadingByte(span[index]))
        {
            index++;
        }

        return span[index..];
    }

    private static bool IsIgnorableLeadingByte(byte value)
        => value is 0x04 or (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';

    private static bool StartsWithUel(ReadOnlySpan<byte> span)
        => span.Length >= UelHeader.Length
            && span[..(UelHeader.Length - 1)].SequenceEqual(UelHeader.AsSpan(0, UelHeader.Length - 1))
            && (span[UelHeader.Length - 1] is (byte)'X' or (byte)'x');

    private static bool IsPjlPostScriptDirective(ReadOnlySpan<byte> line)
    {
        string text = Encoding.ASCII.GetString(line);
        return text.Contains("LANGUAGE", StringComparison.OrdinalIgnoreCase)
            && text.Contains("POSTSCRIPT", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPostScript(ReadOnlySpan<byte> body, bool hasPjlPostScript)
        => hasPjlPostScript || body.StartsWith(PostScriptMagic);

    private static bool IsZpl(ReadOnlySpan<byte> body)
    {
        if (StartsWithAsciiIgnoreCase(body, "^XA"u8)
            || StartsWithAsciiIgnoreCase(body, "~DG"u8)
            || StartsWithAsciiIgnoreCase(body, "~DY"u8))
        {
            return true;
        }

        int startIdx = IndexOfAsciiIgnoreCase(body, "^XA"u8);
        if (startIdx < 0)
        {
            return false;
        }

        return IndexOfAsciiIgnoreCase(body[(startIdx + 3)..], "^XZ"u8) >= 0;
    }

    private static bool IsCpcl(ReadOnlySpan<byte> body)
    {
        if (body.IsEmpty || body[0] != (byte)'!')
        {
            return false;
        }

        int lineEnd = body.IndexOfAny((byte)'\r', (byte)'\n');
        ReadOnlySpan<byte> firstLine = lineEnd >= 0 ? body[..lineEnd] : body;
        if (firstLine.Length > 256)
        {
            return false;
        }

        string lineText = Encoding.ASCII.GetString(firstLine);
        return CpclHeaderRegex().IsMatch(lineText);
    }

    private static bool ContainsEscPosSequence(ReadOnlySpan<byte> payload)
    {
        int offset = 0;
        while (offset < payload.Length - 1)
        {
            int relative = payload[offset..].IndexOfAny((byte)0x1B, (byte)0x1D);
            if (relative < 0)
            {
                return false;
            }

            int index = offset + relative;
            if (index >= payload.Length - 1)
            {
                return false;
            }

            byte current = payload[index];
            if ((current == 0x1B && IsValidEscCommand(payload, index))
                || (current == 0x1D && IsValidGsCommand(payload, index)))
            {
                return true;
            }

            offset = index + 1;
        }

        return false;
    }

    private static bool IsValidEscCommand(ReadOnlySpan<byte> payload, int index)
    {
        byte cmd = payload[index + 1];
        return cmd switch
        {
            0x40 => true, // ESC @
            0x61 => index + 2 < payload.Length && payload[index + 2] is 0x00 or 0x01 or 0x02 or 0x30 or 0x31 or 0x32, // ESC a
            0x45 or 0x21 or 0x2D => index + 2 < payload.Length, // ESC E, ESC !, ESC -
            0x2A => index + 4 < payload.Length, // ESC *
            _ => false,
        };
    }

    private static bool IsValidGsCommand(ReadOnlySpan<byte> payload, int index)
    {
        byte cmd = payload[index + 1];
        return cmd switch
        {
            0x21 or 0x56 or 0x6B or 0x42 => index + 2 < payload.Length, // GS !, GS V, GS k, GS B
            0x76 => index + 2 < payload.Length && payload[index + 2] == 0x30, // GS v 0
            0x28 => index + 2 < payload.Length && payload[index + 2] == 0x6B, // GS ( k
            _ => false,
        };
    }

    private static bool StartsWithAsciiIgnoreCase(ReadOnlySpan<byte> span, ReadOnlySpan<byte> asciiToken)
    {
        if (span.Length < asciiToken.Length)
        {
            return false;
        }

        for (int i = 0; i < asciiToken.Length; i++)
        {
            if (ToUpperAscii(span[i]) != ToUpperAscii(asciiToken[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static int IndexOfAsciiIgnoreCase(ReadOnlySpan<byte> span, ReadOnlySpan<byte> asciiToken)
    {
        if (asciiToken.IsEmpty || span.Length < asciiToken.Length)
        {
            return -1;
        }

        byte firstUpper = ToUpperAscii(asciiToken[0]);
        byte firstLower = firstUpper is >= (byte)'A' and <= (byte)'Z'
            ? (byte)(firstUpper + 32)
            : firstUpper;

        int offset = 0;
        int limit = span.Length - asciiToken.Length;
        while (offset <= limit)
        {
            int relative = span[offset..(limit + 1)].IndexOfAny(firstUpper, firstLower);
            if (relative < 0)
            {
                return -1;
            }

            int index = offset + relative;
            if (StartsWithAsciiIgnoreCase(span[index..], asciiToken))
            {
                return index;
            }

            offset = index + 1;
        }

        return -1;
    }

    private static byte ToUpperAscii(byte value)
        => value is >= (byte)'a' and <= (byte)'z'
            ? (byte)(value - 32)
            : value;

    [GeneratedRegex(@"^!\s+\d+\s+\d+\s+\d+\s+\d+\s+\d+\s*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex CpclHeaderRegex();
}
