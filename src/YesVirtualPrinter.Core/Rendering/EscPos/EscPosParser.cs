using System.Text;

namespace YesVirtualPrinter.Core.Rendering.EscPos;

/// <summary>
/// Parses ESC/POS binary byte streams into printable instructions.
/// </summary>
public static class EscPosParser
{
    /// <summary>
    /// Parses raw ESC/POS payload bytes using the specified text encoding.
    /// </summary>
    /// <param name="payload">Raw ESC/POS byte span.</param>
    /// <param name="encoding">Text encoding (e.g., <c>GB18030</c> or <c>UTF-8</c>).</param>
    /// <returns>Ordered list of parsed <see cref="EscPosInstruction"/> items.</returns>
    public static IReadOnlyList<EscPosInstruction> Parse(ReadOnlySpan<byte> payload, Encoding encoding)
    {
        ArgumentNullException.ThrowIfNull(encoding);

        var instructions = new List<EscPosInstruction>();
        using var textBuffer = new MemoryStream();
        var state = new ParserState();
        int index = 0;

        while (index < payload.Length)
        {
            byte current = payload[index];

            if (current == 0x1B)
            {
                FlushText(textBuffer, encoding, state, endsWithNewLine: false, instructions);
                index = HandleEscCommand(payload, index, state, instructions);
                continue;
            }

            if (current == 0x1D)
            {
                FlushText(textBuffer, encoding, state, endsWithNewLine: false, instructions);
                index = HandleGsCommand(payload, index, encoding, state, instructions);
                continue;
            }

            if (current == (byte)'\r')
            {
                index++;
                continue;
            }

            if (current == (byte)'\n')
            {
                FlushText(textBuffer, encoding, state, endsWithNewLine: true, instructions);
                index++;
                continue;
            }

            if (current < 0x20 && current != (byte)'\t')
            {
                index++;
                continue;
            }

            textBuffer.WriteByte(current);
            index++;
        }

        FlushText(textBuffer, encoding, state, endsWithNewLine: true, instructions);
        return instructions;
    }

    private static void FlushText(
        MemoryStream textBuffer,
        Encoding encoding,
        ParserState state,
        bool endsWithNewLine,
        List<EscPosInstruction> instructions)
    {
        if (textBuffer.Length == 0 && !endsWithNewLine)
        {
            return;
        }

        string text = textBuffer.Length > 0
            ? encoding.GetString(textBuffer.GetBuffer(), 0, (int)textBuffer.Length)
            : string.Empty;

        textBuffer.SetLength(0);

        if (text.Length > 0 || endsWithNewLine)
        {
            instructions.Add(new EscPosInstruction.TextRun(
                text,
                state.Alignment,
                state.Bold,
                state.Underline,
                state.Reverse,
                state.WidthScale,
                state.HeightScale,
                endsWithNewLine));
        }
    }

    private static int HandleEscCommand(
        ReadOnlySpan<byte> payload,
        int index,
        ParserState state,
        List<EscPosInstruction> instructions)
    {
        if (index + 1 >= payload.Length)
        {
            return payload.Length;
        }

        byte cmd = payload[index + 1];
        if (cmd == 0x40)
        {
            state.Reset();
            return index + 2;
        }

        if (cmd == 0x2A)
        {
            return HandleEscBitImage(payload, index, state, instructions);
        }

        if (cmd is 0x61 or 0x45 or 0x2D or 0x21)
        {
            return HandleEscFormatting(payload, index, cmd, state);
        }

        return cmd switch
        {
            0x70 => Math.Min(payload.Length, index + 5), // ESC p m t1 t2
            0x24 => Math.Min(payload.Length, index + 4), // ESC $ nL nH
            0x20 or 0x33 or 0x4A or 0x4B or 0x4D or 0x52 or 0x64 or 0x74 or 0x7B => Math.Min(payload.Length, index + 3),
            _ => Math.Min(payload.Length, index + 2),
        };
    }

    private static int HandleEscFormatting(
        ReadOnlySpan<byte> payload,
        int index,
        byte cmd,
        ParserState state)
    {
        if (index + 2 >= payload.Length)
        {
            return payload.Length;
        }

        byte value = payload[index + 2];
        switch (cmd)
        {
            case 0x61: // ESC a n
                state.Alignment = value switch
                {
                    1 or 49 => EscPosAlignment.Center,
                    2 or 50 => EscPosAlignment.Right,
                    _ => EscPosAlignment.Left,
                };
                break;

            case 0x45: // ESC E n
                state.Bold = (value & 1) != 0;
                break;

            case 0x2D: // ESC - n
                state.Underline = (value & 3) != 0;
                break;

            case 0x21: // ESC ! n
                state.Bold = (value & 0x08) != 0;
                state.HeightScale = (value & 0x10) != 0 ? 2 : 1;
                state.WidthScale = (value & 0x20) != 0 ? 2 : 1;
                state.Underline = (value & 0x80) != 0;
                break;
        }

        return index + 3;
    }

    private static int HandleEscBitImage(
        ReadOnlySpan<byte> payload,
        int index,
        ParserState state,
        List<EscPosInstruction> instructions)
    {
        if (index + 4 >= payload.Length)
        {
            return payload.Length;
        }

        byte mode = payload[index + 2];
        int columns = payload[index + 3] | (payload[index + 4] << 8);
        int bytesPerColumn = mode is 32 or 33 ? 3 : 1;
        int dataStart = index + 5;
        long expectedBytes = (long)Math.Max(0, columns) * bytesPerColumn;
        int remaining = Math.Max(0, payload.Length - dataStart);
        int availableBytes = (int)Math.Min(expectedBytes, remaining);

        if (columns is > 0 and <= 4096 && availableBytes > 0)
        {
            instructions.Add(new EscPosInstruction.BitImage(
                columns,
                bytesPerColumn,
                state.Alignment,
                payload.Slice(dataStart, availableBytes).ToArray()));
        }

        return dataStart + availableBytes;
    }

    private static int HandleGsCommand(
        ReadOnlySpan<byte> payload,
        int index,
        Encoding encoding,
        ParserState state,
        List<EscPosInstruction> instructions)
    {
        if (index + 1 >= payload.Length)
        {
            return payload.Length;
        }

        byte cmd = payload[index + 1];
        if (cmd is 0x21 or 0x42 or 0x68 or 0x77)
        {
            return HandleGsFormatting(payload, index, cmd, state);
        }

        return cmd switch
        {
            0x48 => Math.Min(payload.Length, index + 3), // GS H n
            0x4C or 0x57 => Math.Min(payload.Length, index + 4), // GS L / GS W nL nH
            0x56 => HandleGsCut(payload, index, instructions),
            0x76 => HandleGsRasterBitmap(payload, index, state, instructions),
            0x6B => HandleGsBarcode(payload, index, encoding, state, instructions),
            0x28 => HandleGsParenthesis(payload, index, encoding, state, instructions),
            _ => Math.Min(payload.Length, index + 2),
        };
    }

    private static int HandleGsFormatting(
        ReadOnlySpan<byte> payload,
        int index,
        byte cmd,
        ParserState state)
    {
        if (index + 2 >= payload.Length)
        {
            return payload.Length;
        }

        byte value = payload[index + 2];
        switch (cmd)
        {
            case 0x21: // GS ! n
                state.WidthScale = ((value >> 4) & 0x07) + 1;
                state.HeightScale = (value & 0x07) + 1;
                break;

            case 0x42: // GS B n
                state.Reverse = (value & 1) != 0;
                break;

            case 0x68: // GS h n
                state.BarHeightDots = Math.Clamp((int)value, 24, 255);
                break;

            case 0x77: // GS w n
                state.ModuleWidthDots = Math.Clamp((int)value, 1, 6);
                break;
        }

        return index + 3;
    }

    private static int HandleGsCut(
        ReadOnlySpan<byte> payload,
        int index,
        List<EscPosInstruction> instructions)
    {
        if (index + 2 >= payload.Length)
        {
            return payload.Length;
        }

        byte cutMode = payload[index + 2];
        instructions.Add(new EscPosInstruction.CutLine());
        return cutMode is 65 or 66
            ? Math.Min(payload.Length, index + 4)
            : index + 3;
    }

    private static int HandleGsRasterBitmap(
        ReadOnlySpan<byte> payload,
        int index,
        ParserState state,
        List<EscPosInstruction> instructions)
    {
        if (index + 7 >= payload.Length || payload[index + 2] != 0x30)
        {
            return payload.Length;
        }

        byte mode = payload[index + 3];
        int widthBytes = payload[index + 4] | (payload[index + 5] << 8);
        int heightDots = payload[index + 6] | (payload[index + 7] << 8);
        int dataStart = index + 8;
        long expectedBytes = (long)Math.Max(0, widthBytes) * Math.Max(0, heightDots);
        int remaining = Math.Max(0, payload.Length - dataStart);
        int availableBytes = (int)Math.Min(expectedBytes, remaining);

        if (widthBytes is > 0 and <= 1024 && heightDots is > 0 and <= 8192 && availableBytes > 0)
        {
            int scaleX = mode is 1 or 3 ? 2 : 1;
            int scaleY = mode is 2 or 3 ? 2 : 1;
            instructions.Add(new EscPosInstruction.RasterBitmap(
                widthBytes * 8,
                heightDots,
                scaleX,
                scaleY,
                state.Alignment,
                payload.Slice(dataStart, availableBytes).ToArray()));
        }

        return dataStart + availableBytes;
    }

    private static int HandleGsBarcode(
        ReadOnlySpan<byte> payload,
        int index,
        Encoding encoding,
        ParserState state,
        List<EscPosInstruction> instructions)
    {
        if (index + 2 >= payload.Length)
        {
            return payload.Length;
        }

        byte symbology = payload[index + 2];
        if (symbology <= 6)
        {
            int start = index + 3;
            int nulOffset = payload[start..].IndexOf((byte)0x00);
            int length = nulOffset >= 0 ? nulOffset : payload.Length - start;
            string data = encoding.GetString(payload.Slice(start, length));
            if (!string.IsNullOrEmpty(data))
            {
                instructions.Add(new EscPosInstruction.Barcode(
                    symbology,
                    data,
                    state.Alignment,
                    state.BarHeightDots,
                    state.ModuleWidthDots));
            }

            return nulOffset >= 0 ? start + nulOffset + 1 : payload.Length;
        }

        if (index + 3 >= payload.Length)
        {
            return payload.Length;
        }

        int dataLength = payload[index + 3];
        int dataStart = index + 4;
        int clampedLength = Math.Min(dataLength, payload.Length - dataStart);
        string barcodeData = encoding.GetString(payload.Slice(dataStart, clampedLength));
        if (!string.IsNullOrEmpty(barcodeData))
        {
            instructions.Add(new EscPosInstruction.Barcode(
                symbology,
                barcodeData,
                state.Alignment,
                state.BarHeightDots,
                state.ModuleWidthDots));
        }

        return dataStart + clampedLength;
    }

    private static int HandleGsParenthesis(
        ReadOnlySpan<byte> payload,
        int index,
        Encoding encoding,
        ParserState state,
        List<EscPosInstruction> instructions)
    {
        if (index + 4 >= payload.Length || payload[index + 2] != 0x6B)
        {
            return Math.Min(payload.Length, index + 3);
        }

        int paramLen = payload[index + 3] | (payload[index + 4] << 8);
        int blockStart = index + 5;
        if (paramLen < 2 || blockStart + paramLen > payload.Length)
        {
            return payload.Length;
        }

        byte cn = payload[blockStart];
        byte fn = payload[blockStart + 1];

        if (cn == 0x31)
        {
            if (fn == 0x50 && paramLen >= 3)
            {
                state.QrData = encoding.GetString(payload.Slice(blockStart + 3, paramLen - 3));
            }
            else if (fn == 0x51 && !string.IsNullOrEmpty(state.QrData))
            {
                instructions.Add(new EscPosInstruction.QrCode(
                    state.QrData,
                    state.Alignment,
                    state.QrModuleSize));
            }
            else if (fn == 0x43 && paramLen >= 3)
            {
                state.QrModuleSize = Math.Clamp((int)payload[blockStart + 2], 2, 16);
            }
        }

        return blockStart + paramLen;
    }

    private sealed class ParserState
    {
        public EscPosAlignment Alignment { get; set; } = EscPosAlignment.Left;

        public bool Bold { get; set; }

        public bool Underline { get; set; }

        public bool Reverse { get; set; }

        public int WidthScale { get; set; } = 1;

        public int HeightScale { get; set; } = 1;

        public int BarHeightDots { get; set; } = 80;

        public int ModuleWidthDots { get; set; } = 3;

        public int QrModuleSize { get; set; } = 5;

        public string QrData { get; set; } = string.Empty;

        public void Reset()
        {
            Alignment = EscPosAlignment.Left;
            Bold = false;
            Underline = false;
            Reverse = false;
            WidthScale = 1;
            HeightScale = 1;
            BarHeightDots = 80;
            ModuleWidthDots = 3;
            QrModuleSize = 5;
            QrData = string.Empty;
        }
    }
}
