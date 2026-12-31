using System.Text;

namespace YesVirtualPrinter.TestSupport.TestData;

/// <summary>
/// Pure, deterministic sample print payloads for protocol sniffing and rendering tests.
/// Has zero dependency on <c>Harness</c>.
/// </summary>
public static class PrintPayloadSamples
{
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    /// <summary>
    /// Creates a standard PostScript payload starting with <c>%!PS-Adobe-3.0</c>.
    /// </summary>
    /// <returns>A fresh byte array containing a PostScript document.</returns>
    public static byte[] CreatePostScriptStandard()
        => Encoding.ASCII.GetBytes("%!PS-Adobe-3.0\n%%BoundingBox: 0 0 595 842\n/Courier findfont 12 scalefont setfont\n72 720 moveto (Hello PS) show\nshowpage\n");

    /// <summary>
    /// Creates a PostScript payload prefixed with UTF-8 BOM, CTRL-D (<c>0x04</c>), and ASCII whitespace.
    /// </summary>
    /// <returns>A fresh byte array containing a prefixed PostScript document.</returns>
    public static byte[] CreatePostScriptWithBomAndCtrlD()
    {
        byte[] body = Encoding.ASCII.GetBytes("\x04\r\n  \t%!PS-Adobe-2.0\nnewpath 0 0 moveto showpage\n");
        return [.. Utf8Bom, .. body];
    }

    /// <summary>
    /// Creates a PostScript payload wrapped with HP UEL (<c>\x1B%-12345X</c>) and PJL language header.
    /// </summary>
    /// <returns>A fresh byte array containing a UEL/PJL-wrapped PostScript job.</returns>
    public static byte[] CreatePostScriptWithUelAndPjl()
        => Encoding.ASCII.GetBytes("\x1B%-12345X@PJL JOB NAME=\"BrowserPrint\"\r\n@PJL ENTER LANGUAGE=POSTSCRIPT\r\n%!PS-Adobe-3.0\nshowpage\n\x1B%-12345X");

    /// <summary>
    /// Creates a standard ZPL label payload bounded by <c>^XA</c> and <c>^XZ</c>.
    /// </summary>
    /// <returns>A fresh byte array containing a ZPL label.</returns>
    public static byte[] CreateZplStandard()
        => Encoding.ASCII.GetBytes("^XA^PW812^LL1218^FO50,50^ADN,36,20^FDHello ZPL^FS^XZ");

    /// <summary>
    /// Creates a ZPL payload with UTF-8 BOM, <c>@PJL</c> prefix, <c>~DG</c> download command, and lowercase tokens.
    /// </summary>
    /// <returns>A fresh byte array containing a prefixed/lowercase ZPL payload.</returns>
    public static byte[] CreateZplWithPjlAndLowercase()
    {
        byte[] body = Encoding.ASCII.GetBytes("  \r\n@PJL COMMENT ZEBRA\r\n~DG000.GRF,1,1,FF\r\n^xa^fo10,10^fdLower^fs^xz");
        return [.. Utf8Bom, .. body];
    }

    /// <summary>
    /// Creates a valid CPCL label payload starting with the 5-token header line.
    /// </summary>
    /// <returns>A fresh byte array containing a CPCL label.</returns>
    public static byte[] CreateCpclStandard()
    {
        byte[] body = Encoding.ASCII.GetBytes("\r\n! 0 200 200 400 1\r\nTEXT 4 0 30 40 HELLO CPCL\r\nPRINT\r\n");
        return [.. Utf8Bom, .. body];
    }

    /// <summary>
    /// Creates a valid ESC/POS thermal receipt payload containing <c>ESC @</c>, <c>ESC a</c>, text, and <c>GS V</c>.
    /// </summary>
    /// <returns>A fresh byte array containing an ESC/POS receipt.</returns>
    public static byte[] CreateEscPosStandard()
    {
        byte[] init = [0x1B, 0x40, 0x1B, 0x61, 0x01];
        byte[] text = Encoding.UTF8.GetBytes("Receipt #1001\nTotal: 42.00\n");
        byte[] cut = [0x1D, 0x56, 0x00];
        return [.. init, .. text, .. cut];
    }

    /// <summary>
    /// Creates a non-CPCL text payload starting with <c>!</c> that lacks the required 5 integer header tokens.
    /// </summary>
    /// <returns>A fresh byte array containing malformed <c>!</c>-prefixed plain text.</returns>
    public static byte[] CreateMalformedBangText()
        => Encoding.UTF8.GetBytes("! hello world\r\nPRINT\r\n");

    /// <summary>
    /// Creates a payload containing an isolated invalid escape sequence (<c>1B FF</c>) without valid ESC/POS commands.
    /// </summary>
    /// <returns>A fresh byte array containing an unknown escape sequence followed by plain text.</returns>
    public static byte[] CreateIsolatedUnknownEscape()
    {
        byte[] escape = [0x1B, 0xFF];
        byte[] text = Encoding.UTF8.GetBytes("Unknown escape fallback text");
        return [.. escape, .. text];
    }

    /// <summary>
    /// Creates an ordinary plain-text print payload.
    /// </summary>
    /// <returns>A fresh byte array containing plain UTF-8 text.</returns>
    public static byte[] CreatePlainTextSample()
        => Encoding.UTF8.GetBytes("Order Summary\nItem A x2\nItem B x1\nThank you!\n");

    /// <summary>
    /// Creates an ESC/POS payload with center alignment, 2x2 scale, and GB18030-encoded Chinese text (<c>"测试小票\n"</c>).
    /// </summary>
    /// <returns>A fresh byte array containing the GB18030 ESC/POS payload.</returns>
    public static byte[] CreateEscPosGb18030CenteredScaled()
        => [0x1B, 0x40, 0x1B, 0x61, 0x01, 0x1D, 0x21, 0x11, 0xB2, 0xE2, 0xCA, 0xD4, 0xD0, 0xA1, 0xC6, 0xB1, 0x0A, 0x1D, 0x56, 0x00];

    /// <summary>
    /// Creates an ESC/POS payload containing UTF-8 Chinese text (<c>"中文小票测试\n"</c>).
    /// </summary>
    /// <returns>A fresh byte array containing the UTF-8 ESC/POS payload.</returns>
    public static byte[] CreateEscPosUtf8Chinese()
    {
        byte[] init = [0x1B, 0x40];
        byte[] text = Encoding.UTF8.GetBytes("中文小票测试\n");
        byte[] cut = [0x1D, 0x56, 0x00];
        return [.. init, .. text, .. cut];
    }

    /// <summary>
    /// Creates an ESC/POS payload with a <c>GS v 0</c> 2x2-byte checkerboard raster bitmap.
    /// </summary>
    /// <returns>A fresh byte array containing the raster bitmap ESC/POS payload.</returns>
    public static byte[] CreateEscPosRasterCheckerboard()
        => [0x1B, 0x40, 0x1D, 0x76, 0x30, 0x00, 0x02, 0x00, 0x02, 0x00, 0xAA, 0x55, 0x55, 0xAA, 0x1D, 0x56, 0x00];

    /// <summary>
    /// Creates an ESC/POS payload with a Code128 <c>GS k</c> barcode and a QR <c>GS ( k</c> store+print sequence.
    /// </summary>
    /// <returns>A fresh byte array containing 1D and 2D ESC/POS barcodes.</returns>
    public static byte[] CreateEscPosBarcodeAndQr()
    {
        byte[] init = [0x1B, 0x40];
        byte[] code128 = [0x1D, 0x6B, 0x49, 0x08, (byte)'{', (byte)'B', (byte)'1', (byte)'2', (byte)'3', (byte)'4', (byte)'5', (byte)'6'];
        byte[] qrData = Encoding.ASCII.GetBytes("https://yes.example");
        int storeLen = qrData.Length + 3;
        byte[] qrStore = [0x1D, 0x28, 0x6B, (byte)(storeLen & 0xFF), (byte)(storeLen >> 8), 0x31, 0x50, 0x30, .. qrData];
        byte[] qrPrint = [0x1D, 0x28, 0x6B, 0x03, 0x00, 0x31, 0x51, 0x30];
        byte[] cut = [0x1D, 0x56, 0x00];
        return [.. init, .. code128, .. qrStore, .. qrPrint, .. cut];
    }

    /// <summary>
    /// Creates an ESC/POS payload containing an unknown <c>ESC p</c> command, <c>GS V 0</c> cut, and truncated <c>GS v 0</c>.
    /// </summary>
    /// <returns>A fresh byte array containing resilient ESC/POS commands.</returns>
    public static byte[] CreateEscPosWithUnknownAndTruncatedCommands()
        => [0x1B, 0x40, 0x1B, 0x70, 0x00, 0x19, 0xFA, 0x1D, 0x56, 0x00, 0x1D, 0x76, 0x30];

    /// <summary>
    /// Creates a basic CPCL label with a box and text (<c>Height = 300</c>).
    /// </summary>
    /// <returns>A fresh byte array containing a basic CPCL label.</returns>
    public static byte[] CreateCpclBasicLabel()
        => Encoding.ASCII.GetBytes("! 0 200 200 300 1\r\nBOX 10 10 200 150 2\r\nTEXT 4 0 20 20 ABC\r\nPRINT\r\n");

    /// <summary>
    /// Creates a CPCL label containing a binary <c>CG</c> command with embedded <c>0x0A</c> and <c>0x0D</c> bytes
    /// followed by a <c>TEXT</c> command.
    /// </summary>
    /// <returns>A fresh byte array containing binary <c>CG</c> data followed by <c>TEXT</c>.</returns>
    public static byte[] CreateCpclBinaryCgWithCrLfBytes()
    {
        byte[] prefix = Encoding.ASCII.GetBytes("! 0 200 200 120 1\r\nPAGE-WIDTH 300\r\nCG 2 2 10 10 ");
        byte[] binary = [0xFF, 0x0A, 0x0D, 0xFF];
        byte[] suffix = Encoding.ASCII.GetBytes("\r\nTEXT 4 0 10 50 AFTER\r\nPRINT\r\n");
        return [.. prefix, .. binary, .. suffix];
    }

    /// <summary>
    /// Creates a CPCL stream containing two consecutive <c>! ... PRINT</c> label blocks.
    /// </summary>
    /// <returns>A fresh byte array containing two CPCL label pages.</returns>
    public static byte[] CreateCpclMultiPage()
        => Encoding.ASCII.GetBytes(
            "! 0 200 200 200 1\r\nPAGE-WIDTH 300\r\nTEXT 4 0 20 20 PAGE1\r\nPRINT\r\n" +
            "! 0 200 200 220 1\r\nPAGE-WIDTH 300\r\nTEXT 4 0 20 20 PAGE2\r\nPRINT\r\n");

    /// <summary>
    /// Creates a CPCL label containing <c>BARCODE QR</c>, <c>T90</c>, and <c>INVERSE-LINE</c>.
    /// </summary>
    /// <returns>A fresh byte array containing advanced CPCL drawing commands.</returns>
    public static byte[] CreateCpclQrRotatedAndInverseLine()
        => Encoding.ASCII.GetBytes(
            "! 0 200 200 400 1\r\nPAGE-WIDTH 400\r\n" +
            "BARCODE QR 20 20 M 2 U 6\r\nMA,https://yes.example\r\nENDQR\r\n" +
            "T90 4 0 320 220 ROTATED\r\n" +
            "INVERSE-LINE 10 280 250 280 24\r\nPRINT\r\n");

    /// <summary>
    /// Creates a CPCL label with a malformed <c>EG</c> hex block followed by a valid <c>TEXT</c> command.
    /// </summary>
    /// <returns>A fresh byte array containing malformed <c>EG</c> and trailing <c>TEXT</c>.</returns>
    public static byte[] CreateCpclMalformedEgFollowedByText()
        => Encoding.ASCII.GetBytes("! 0 200 200 200 1\r\nPAGE-WIDTH 400\r\nEG 2 2 0 0 ZZZZ\r\nTEXT 4 0 20 60 VALID AFTER EG\r\nPRINT\r\n");

    /// <summary>
    /// Creates a GB18030-encoded plain-text payload (<c>"测试\n"</c>).
    /// </summary>
    /// <returns>A fresh byte array containing GB18030 plain text.</returns>
    public static byte[] CreatePlainTextGb18030Sample()
        => [0xB2, 0xE2, 0xCA, 0xD4, 0x0A];
}
