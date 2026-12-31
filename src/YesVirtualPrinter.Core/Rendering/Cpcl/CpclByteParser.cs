using System.Globalization;
using System.Text;

namespace YesVirtualPrinter.Core.Rendering.Cpcl;

/// <summary>
/// Parses raw CPCL byte streams while preserving embedded binary bitmap segments (<c>CG</c>).
/// </summary>
public sealed class CpclByteParser
{
    private const int MaxExpandedGraphicsWidthBytes = 512;
    private const int MaxExpandedGraphicsHeightRows = 8192;
    private const long MaxExpandedGraphicsHexChars = 8L * 1024 * 1024;

    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];
    private readonly Encoding _encoding;

    /// <summary>
    /// Initializes a new instance of the <see cref="CpclByteParser"/> class.
    /// </summary>
    /// <param name="encoding">Text encoding used for CPCL text commands (defaults to UTF-8).</param>
    public CpclByteParser(Encoding? encoding = null)
    {
        _encoding = encoding ?? Encoding.UTF8;
    }

    /// <summary>
    /// Parses raw CPCL payload bytes.
    /// </summary>
    /// <param name="payload">Raw CPCL byte span.</param>
    /// <returns>Ordered list of parsed <see cref="CpclPage"/> instances.</returns>
    public IReadOnlyList<CpclPage> Parse(ReadOnlySpan<byte> payload)
        => Parse(payload, _encoding);

    /// <summary>
    /// Parses raw CPCL payload bytes using the specified text encoding.
    /// </summary>
    /// <param name="payload">Raw CPCL byte span.</param>
    /// <param name="encoding">Text encoding for text commands.</param>
    /// <returns>Ordered list of parsed <see cref="CpclPage"/> instances.</returns>
    private static List<CpclPage> Parse(ReadOnlySpan<byte> payload, Encoding encoding)
    {
        ArgumentNullException.ThrowIfNull(encoding);

        ReadOnlySpan<byte> span = payload.StartsWith(Utf8Bom) ? payload[Utf8Bom.Length..] : payload;
        var pages = new List<CpclPage>();
        var state = new PageState();
        int pos = 0;

        while (pos < span.Length)
        {
            SkipLineBreaks(span, ref pos);
            if (pos >= span.Length)
            {
                break;
            }

            if (TryHandleCgCommand(span, ref pos, state))
            {
                continue;
            }

            string line = ReadTextLine(span, ref pos, encoding);
            ProcessLine(line, span, ref pos, encoding, state, pages);
        }

        if (state.HasHeader || state.Commands.Count > 0)
        {
            pages.Add(state.ToPage());
        }

        return pages;
    }

    private static void ProcessLine(
        string line,
        ReadOnlySpan<byte> span,
        ref int pos,
        Encoding encoding,
        PageState state,
        List<CpclPage> pages)
    {
        string trimmed = line.Trim();
        if (trimmed.Length == 0 || trimmed[0] == ';')
        {
            return;
        }

        if (TrySplitFirstToken(trimmed, out string command, out string remainder))
        {
            DispatchCommand(command, remainder, span, ref pos, encoding, state, pages);
        }
    }

    private static void DispatchCommand(
        string command,
        string remainder,
        ReadOnlySpan<byte> span,
        ref int pos,
        Encoding encoding,
        PageState state,
        List<CpclPage> pages)
    {
        string upper = command.ToUpperInvariant();
        if (TryDispatchPageOrStyleCommand(upper, remainder, state, pages))
        {
            return;
        }

        switch (upper)
        {
            case "TEXT" or "T" or "T90" or "TEXT90" or "T180" or "TEXT180" or "T270" or "TEXT270":
                HandleTextCommand(upper, remainder, state);
                break;

            case "LINE" or "L":
                HandleLineOrBox(remainder, isBox: false, state);
                break;

            case "BOX":
                HandleLineOrBox(remainder, isBox: true, state);
                break;

            case "INVERSE-LINE" or "IL":
                HandleInverseLine(remainder, state);
                break;

            case "EG" or "EXPANDED-GRAPHICS":
                HandleExpandedGraphics(remainder, state);
                break;

            case "BARCODE" or "B" or "VBARCODE" or "VB":
                bool vertical = upper is "VBARCODE" or "VB";
                HandleBarcode(remainder, vertical, span, ref pos, encoding, state);
                break;
        }
    }

    private static bool TryDispatchPageOrStyleCommand(
        string upperCommand,
        string remainder,
        PageState state,
        List<CpclPage> pages)
    {
        switch (upperCommand)
        {
            case "!":
                HandleBangHeader(remainder, state, pages);
                return true;

            case "PRINT" or "FORM":
                pages.Add(state.ToPage());
                state.Reset();
                return true;

            case "PAGE-WIDTH" or "PW":
                if (TryParseInt(remainder, out int pageWidth) && pageWidth > 0)
                {
                    state.WidthDots = pageWidth;
                }
                return true;

            case "SETMAG":
                HandleSetMag(remainder, state);
                return true;

            case "SETBOLD":
                if (TryParseInt(remainder, out int boldVal))
                {
                    state.Bold = boldVal > 0;
                }
                return true;

            case "CENTER":
                state.Alignment = CpclAlignment.Center;
                return true;

            case "LEFT":
                state.Alignment = CpclAlignment.Left;
                return true;

            case "RIGHT":
                state.Alignment = CpclAlignment.Right;
                return true;

            default:
                return false;
        }
    }

    private static bool TryHandleCgCommand(ReadOnlySpan<byte> span, ref int pos, PageState state)
    {
        int scan = pos;
        SkipSpacesAndTabs(span, ref scan);

        if (!TryReadTokenBytes(span, ref scan, out string keyword)
            || (!keyword.Equals("CG", StringComparison.OrdinalIgnoreCase)
                && !keyword.Equals("COMPRESSED-GRAPHICS", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (!TryReadIntToken(span, ref scan, out int widthBytes)
            || !TryReadIntToken(span, ref scan, out int heightRows)
            || !TryReadIntToken(span, ref scan, out int x)
            || !TryReadIntToken(span, ref scan, out int y))
        {
            return false;
        }

        if (scan < span.Length && span[scan] is (byte)' ' or (byte)'\t')
        {
            scan++;
        }

        long expectedBytes = (long)Math.Max(0, widthBytes) * Math.Max(0, heightRows);
        int remaining = Math.Max(0, span.Length - scan);
        int available = (int)Math.Min(expectedBytes, remaining);
        if (widthBytes is > 0 and <= 1024 && heightRows is > 0 and <= 8192 && available > 0)
        {
            byte[] data = span.Slice(scan, available).ToArray();
            state.Commands.Add(new CpclCommand.Bitmap(widthBytes * 8, heightRows, x, y, data));
        }

        pos = scan + available;
        return true;
    }

    private static void HandleBangHeader(string remainder, PageState state, List<CpclPage> pages)
    {
        if (state.HasHeader || state.Commands.Count > 0)
        {
            pages.Add(state.ToPage());
            state.Reset();
        }

        state.HasHeader = true;
        string[] tokens = SplitTokens(remainder);
        if (tokens.Length >= 4 && TryParseInt(tokens[3], out int height) && height > 0)
        {
            state.HeightDots = height;
        }
    }

    private static void HandleSetMag(string remainder, PageState state)
    {
        string[] tokens = SplitTokens(remainder);
        if (tokens.Length >= 2
            && TryParseInt(tokens[0], out int magX)
            && TryParseInt(tokens[1], out int magY))
        {
            state.MagX = Math.Clamp(magX, 1, 8);
            state.MagY = Math.Clamp(magY, 1, 8);
        }
    }

    private static void HandleTextCommand(string command, string remainder, PageState state)
    {
        int cursor = 0;
        if (!TryTakeStringToken(remainder, ref cursor, out string fontTok)
            || !TryTakeStringToken(remainder, ref cursor, out string sizeTok)
            || !TryTakeStringToken(remainder, ref cursor, out string xTok)
            || !TryTakeStringToken(remainder, ref cursor, out string yTok)
            || !TryParseInt(fontTok, out int font)
            || !TryParseInt(sizeTok, out int size)
            || !TryParseInt(xTok, out int x)
            || !TryParseInt(yTok, out int y))
        {
            return;
        }

        while (cursor < remainder.Length && remainder[cursor] is ' ' or '\t')
        {
            cursor++;
        }

        string text = remainder[cursor..];
        int rotation = command switch
        {
            "T90" or "TEXT90" => 90,
            "T180" or "TEXT180" => 180,
            "T270" or "TEXT270" => 270,
            _ => 0,
        };

        state.Commands.Add(new CpclCommand.Text(
            font,
            size,
            x,
            y,
            rotation,
            state.MagX,
            state.MagY,
            state.Bold,
            state.Alignment,
            text));
    }

    private static void HandleLineOrBox(string remainder, bool isBox, PageState state)
    {
        string[] tokens = SplitTokens(remainder);
        if (tokens.Length < 5
            || !TryParseInt(tokens[0], out int x0)
            || !TryParseInt(tokens[1], out int y0)
            || !TryParseInt(tokens[2], out int x1)
            || !TryParseInt(tokens[3], out int y1)
            || !TryParseInt(tokens[4], out int width))
        {
            return;
        }

        CpclCommand cmd = isBox
            ? new CpclCommand.Box(x0, y0, x1, y1, Math.Max(1, width))
            : new CpclCommand.Line(x0, y0, x1, y1, Math.Max(1, width));
        state.Commands.Add(cmd);
    }

    private static void HandleInverseLine(string remainder, PageState state)
    {
        string[] tokens = SplitTokens(remainder);
        if (tokens.Length < 5
            || !TryParseInt(tokens[0], out int x0)
            || !TryParseInt(tokens[1], out int y0)
            || !TryParseInt(tokens[2], out int x1)
            || !TryParseInt(tokens[3], out int y1)
            || !TryParseInt(tokens[4], out int thickness))
        {
            return;
        }

        state.Commands.Add(new CpclCommand.InverseLine(x0, y0, x1, y1, Math.Max(1, thickness)));
    }

    private static void HandleExpandedGraphics(string remainder, PageState state)
    {
        string[] tokens = SplitTokens(remainder);
        if (tokens.Length < 5
            || !TryParseInt(tokens[0], out int widthBytes)
            || !TryParseInt(tokens[1], out int heightRows)
            || !TryParseInt(tokens[2], out int x)
            || !TryParseInt(tokens[3], out int y)
            || widthBytes is <= 0 or > MaxExpandedGraphicsWidthBytes
            || heightRows is <= 0 or > MaxExpandedGraphicsHeightRows)
        {
            return;
        }

        long expectedHexCharsLong = (long)widthBytes * heightRows * 2L;
        if (expectedHexCharsLong > MaxExpandedGraphicsHexChars)
        {
            return;
        }

        int expectedHexChars = (int)expectedHexCharsLong;
        string hexPayload = string.Concat(tokens.Skip(4));
        if (hexPayload.Length < expectedHexChars)
        {
            return;
        }

        try
        {
            byte[] data = Convert.FromHexString(hexPayload.AsSpan(0, expectedHexChars));
            state.Commands.Add(new CpclCommand.Bitmap(widthBytes * 8, heightRows, x, y, data));
        }
        catch (FormatException)
        {
            // Ignore malformed EG hex block and keep parsing subsequent commands.
        }
    }

    private static void HandleBarcode(
        string remainder,
        bool vertical,
        ReadOnlySpan<byte> span,
        ref int pos,
        Encoding encoding,
        PageState state)
    {
        string[] tokens = SplitTokens(remainder);
        if (tokens.Length == 0)
        {
            return;
        }

        if (tokens[0].Equals("QR", StringComparison.OrdinalIgnoreCase))
        {
            HandleQrBarcode(tokens, span, ref pos, encoding, state);
            return;
        }

        if (tokens.Length < 7
            || !TryParseInt(tokens[1], out int narrowWidth)
            || !TryParseInt(tokens[3], out int height)
            || !TryParseInt(tokens[4], out int x)
            || !TryParseInt(tokens[5], out int y))
        {
            return;
        }

        string data = string.Join(' ', tokens.Skip(6));
        if (!string.IsNullOrEmpty(data))
        {
            state.Commands.Add(new CpclCommand.Barcode1D(
                tokens[0].ToUpperInvariant(),
                Math.Max(1, narrowWidth),
                Math.Max(12, height),
                x,
                y,
                vertical,
                data));
        }
    }

    private static void HandleQrBarcode(
        string[] tokens,
        ReadOnlySpan<byte> span,
        ref int pos,
        Encoding encoding,
        PageState state)
    {
        if (tokens.Length < 3
            || !TryParseInt(tokens[1], out int x)
            || !TryParseInt(tokens[2], out int y))
        {
            return;
        }

        int unitWidth = 4;
        for (int i = 3; i < tokens.Length - 1; i++)
        {
            if (tokens[i].Equals("U", StringComparison.OrdinalIgnoreCase)
                && TryParseInt(tokens[i + 1], out int parsedUnit))
            {
                unitWidth = Math.Clamp(parsedUnit, 1, 16);
                break;
            }
        }

        var lines = new List<string>();
        while (pos < span.Length)
        {
            SkipLineBreaks(span, ref pos);
            if (pos >= span.Length)
            {
                break;
            }

            string dataLine = ReadTextLine(span, ref pos, encoding).Trim();
            if (dataLine.Equals("ENDQR", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            if (dataLine.Length > 0)
            {
                lines.Add(StripQrPrefix(dataLine));
            }
        }

        string qrData = string.Join("\n", lines);
        if (!string.IsNullOrEmpty(qrData))
        {
            state.Commands.Add(new CpclCommand.QrCode(x, y, unitWidth, qrData));
        }
    }

    private static string StripQrPrefix(string line)
    {
        int commaIndex = line.IndexOf(',', StringComparison.Ordinal);
        if (commaIndex is >= 1 and <= 2 && line[..commaIndex].All(char.IsLetter))
        {
            return line[(commaIndex + 1)..];
        }

        return line;
    }

    private static void SkipLineBreaks(ReadOnlySpan<byte> span, ref int pos)
    {
        while (pos < span.Length && span[pos] is (byte)'\r' or (byte)'\n')
        {
            pos++;
        }
    }

    private static void SkipSpacesAndTabs(ReadOnlySpan<byte> span, ref int pos)
    {
        while (pos < span.Length && span[pos] is (byte)' ' or (byte)'\t')
        {
            pos++;
        }
    }

    private static string ReadTextLine(ReadOnlySpan<byte> span, ref int pos, Encoding encoding)
    {
        int start = pos;
        while (pos < span.Length && span[pos] is not (byte)'\r' and not (byte)'\n')
        {
            pos++;
        }

        string line = encoding.GetString(span[start..pos]);
        SkipLineBreaks(span, ref pos);
        return line;
    }

    private static bool TryReadTokenBytes(ReadOnlySpan<byte> span, ref int pos, out string token)
    {
        SkipSpacesAndTabs(span, ref pos);
        int start = pos;
        while (pos < span.Length && span[pos] is not (byte)' ' and not (byte)'\t' and not (byte)'\r' and not (byte)'\n')
        {
            pos++;
        }

        if (pos == start)
        {
            token = string.Empty;
            return false;
        }

        token = Encoding.ASCII.GetString(span[start..pos]);
        return true;
    }

    private static bool TryReadIntToken(ReadOnlySpan<byte> span, ref int pos, out int value)
    {
        if (!TryReadTokenBytes(span, ref pos, out string token))
        {
            value = 0;
            return false;
        }

        return TryParseInt(token, out value);
    }

    private static bool TrySplitFirstToken(string line, out string first, out string remainder)
    {
        int sep = line.IndexOfAny([' ', '\t']);
        if (sep < 0)
        {
            first = line;
            remainder = string.Empty;
            return true;
        }

        first = line[..sep];
        remainder = line[(sep + 1)..].TrimStart(' ', '\t');
        return true;
    }

    private static bool TryTakeStringToken(string text, ref int cursor, out string token)
    {
        while (cursor < text.Length && text[cursor] is ' ' or '\t')
        {
            cursor++;
        }

        int start = cursor;
        while (cursor < text.Length && text[cursor] is not ' ' and not '\t')
        {
            cursor++;
        }

        if (cursor == start)
        {
            token = string.Empty;
            return false;
        }

        token = text[start..cursor];
        return true;
    }

    private static string[] SplitTokens(string text)
        => text.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

    private static bool TryParseInt(string text, out int value)
        => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    private sealed class PageState
    {
        public bool HasHeader { get; set; }

        public int WidthDots { get; set; } = 576;

        public int HeightDots { get; set; } = 400;

        public int MagX { get; set; } = 1;

        public int MagY { get; set; } = 1;

        public bool Bold { get; set; }

        public CpclAlignment Alignment { get; set; } = CpclAlignment.Left;

        public List<CpclCommand> Commands { get; } = [];

        public void Reset()
        {
            HasHeader = false;
            WidthDots = 576;
            HeightDots = 400;
            MagX = 1;
            MagY = 1;
            Bold = false;
            Alignment = CpclAlignment.Left;
            Commands.Clear();
        }

        public CpclPage ToPage()
            => new(WidthDots, HeightDots, [.. Commands]);
    }
}
