namespace YesVirtualPrinter.Core.Rendering.EscPos;

/// <summary>
/// Base type for parsed ESC/POS rendering instructions.
/// </summary>
public abstract record EscPosInstruction
{
    /// <summary>
    /// Styled text line segment emitted at the current alignment.
    /// </summary>
    /// <param name="Text">Decoded text string.</param>
    /// <param name="Alignment">Horizontal alignment.</param>
    /// <param name="Bold">Whether bold text is active.</param>
    /// <param name="Underline">Whether underline is active.</param>
    /// <param name="Reverse">Whether reverse white-on-black mode is active.</param>
    /// <param name="WidthScale">Horizontal character multiplier (1..8).</param>
    /// <param name="HeightScale">Vertical character multiplier (1..8).</param>
    /// <param name="EndsWithNewLine">Whether this run terminates the current line.</param>
    public sealed record TextRun(
        string Text,
        EscPosAlignment Alignment,
        bool Bold,
        bool Underline,
        bool Reverse,
        int WidthScale,
        int HeightScale,
        bool EndsWithNewLine) : EscPosInstruction;

    /// <summary>
    /// Raster monochrome bitmap emitted by <c>GS v 0</c>.
    /// </summary>
    /// <param name="WidthPixels">Bitmap width in pixels (8 dots per byte).</param>
    /// <param name="HeightPixels">Bitmap height in rows.</param>
    /// <param name="ScaleX">Horizontal scale factor (1 or 2).</param>
    /// <param name="ScaleY">Vertical scale factor (1 or 2).</param>
    /// <param name="Alignment">Horizontal alignment.</param>
    /// <param name="Data">Row-major packed monochrome pixel bytes (MSB first).</param>
    public sealed record RasterBitmap(
        int WidthPixels,
        int HeightPixels,
        int ScaleX,
        int ScaleY,
        EscPosAlignment Alignment,
        byte[] Data) : EscPosInstruction;

    /// <summary>
    /// Column-major bit-image emitted by <c>ESC *</c>.
    /// </summary>
    /// <param name="Columns">Number of horizontal dot columns.</param>
    /// <param name="BytesPerColumn">Bytes per column (1 for 8-dot, 3 for 24-dot).</param>
    /// <param name="Alignment">Horizontal alignment.</param>
    /// <param name="Data">Column-major bit-image bytes.</param>
    public sealed record BitImage(
        int Columns,
        int BytesPerColumn,
        EscPosAlignment Alignment,
        byte[] Data) : EscPosInstruction;

    /// <summary>
    /// 1D barcode emitted by <c>GS k</c>.
    /// </summary>
    /// <param name="SymbologyCode">ESC/POS barcode symbology code.</param>
    /// <param name="Data">Barcode payload string.</param>
    /// <param name="Alignment">Horizontal alignment.</param>
    /// <param name="BarHeightDots">Bar height in dots.</param>
    /// <param name="ModuleWidthDots">Module width multiplier.</param>
    public sealed record Barcode(
        byte SymbologyCode,
        string Data,
        EscPosAlignment Alignment,
        int BarHeightDots,
        int ModuleWidthDots) : EscPosInstruction;

    /// <summary>
    /// QR code emitted by <c>GS ( k</c> print function.
    /// </summary>
    /// <param name="Data">QR payload string.</param>
    /// <param name="Alignment">Horizontal alignment.</param>
    /// <param name="ModuleSize">QR module size in pixels.</param>
    public sealed record QrCode(
        string Data,
        EscPosAlignment Alignment,
        int ModuleSize) : EscPosInstruction;

    /// <summary>
    /// Paper cut marker emitted by <c>GS V</c>.
    /// </summary>
    public sealed record CutLine : EscPosInstruction;
}
