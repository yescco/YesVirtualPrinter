namespace YesVirtualPrinter.Core.Rendering.Cpcl;

/// <summary>
/// Base type for parsed CPCL drawing commands within a label page.
/// </summary>
public abstract record CpclCommand
{
    /// <summary>
    /// Text command (<c>TEXT</c>, <c>T</c>, <c>T90</c>, <c>T180</c>, <c>T270</c>).
    /// </summary>
    /// <param name="Font">CPCL font number.</param>
    /// <param name="Size">CPCL font size index.</param>
    /// <param name="X">X coordinate in dots.</param>
    /// <param name="Y">Y coordinate in dots.</param>
    /// <param name="RotationDegrees">Clockwise rotation angle (0, 90, 180, or 270).</param>
    /// <param name="MagX">Horizontal magnification multiplier.</param>
    /// <param name="MagY">Vertical magnification multiplier.</param>
    /// <param name="Bold">Whether bold text is enabled.</param>
    /// <param name="Alignment">Horizontal alignment mode.</param>
    /// <param name="Content">Text content to render.</param>
    public sealed record Text(
        int Font,
        int Size,
        int X,
        int Y,
        int RotationDegrees,
        int MagX,
        int MagY,
        bool Bold,
        CpclAlignment Alignment,
        string Content) : CpclCommand;

    /// <summary>
    /// Line command (<c>LINE</c>).
    /// </summary>
    /// <param name="X0">Start X in dots.</param>
    /// <param name="Y0">Start Y in dots.</param>
    /// <param name="X1">End X in dots.</param>
    /// <param name="Y1">End Y in dots.</param>
    /// <param name="StrokeWidth">Line thickness in dots.</param>
    public sealed record Line(int X0, int Y0, int X1, int Y1, int StrokeWidth) : CpclCommand;

    /// <summary>
    /// Box outline command (<c>BOX</c>).
    /// </summary>
    /// <param name="X0">Top-left X in dots.</param>
    /// <param name="Y0">Top-left Y in dots.</param>
    /// <param name="X1">Bottom-right X in dots.</param>
    /// <param name="Y1">Bottom-right Y in dots.</param>
    /// <param name="StrokeWidth">Border thickness in dots.</param>
    public sealed record Box(int X0, int Y0, int X1, int Y1, int StrokeWidth) : CpclCommand;

    /// <summary>
    /// Inverted region command (<c>INVERSE-LINE</c>).
    /// </summary>
    /// <param name="X0">Start X in dots.</param>
    /// <param name="Y0">Start Y in dots.</param>
    /// <param name="X1">End X in dots.</param>
    /// <param name="Y1">End Y in dots.</param>
    /// <param name="Thickness">Band thickness in dots.</param>
    public sealed record InverseLine(int X0, int Y0, int X1, int Y1, int Thickness) : CpclCommand;

    /// <summary>
    /// Monochrome bitmap command (<c>CG</c> or <c>EG</c>).
    /// </summary>
    /// <param name="WidthPixels">Bitmap width in pixels.</param>
    /// <param name="HeightRows">Bitmap height in rows.</param>
    /// <param name="X">Top-left X in dots.</param>
    /// <param name="Y">Top-left Y in dots.</param>
    /// <param name="Data">Row-major packed monochrome pixel bytes.</param>
    public sealed record Bitmap(int WidthPixels, int HeightRows, int X, int Y, byte[] Data) : CpclCommand;

    /// <summary>
    /// 1D barcode command (<c>BARCODE</c> / <c>B</c>).
    /// </summary>
    /// <param name="Symbology">CPCL barcode type name.</param>
    /// <param name="NarrowWidth">Narrow bar width in dots.</param>
    /// <param name="Height">Barcode height in dots.</param>
    /// <param name="X">Top-left X in dots.</param>
    /// <param name="Y">Top-left Y in dots.</param>
    /// <param name="Vertical">Whether the barcode is vertical (<c>VBARCODE</c>).</param>
    /// <param name="Data">Barcode payload string.</param>
    public sealed record Barcode1D(
        string Symbology,
        int NarrowWidth,
        int Height,
        int X,
        int Y,
        bool Vertical,
        string Data) : CpclCommand;

    /// <summary>
    /// QR code command (<c>BARCODE QR ... ENDQR</c>).
    /// </summary>
    /// <param name="X">Top-left X in dots.</param>
    /// <param name="Y">Top-left Y in dots.</param>
    /// <param name="UnitWidth">Module unit width.</param>
    /// <param name="Data">QR payload string.</param>
    public sealed record QrCode(int X, int Y, int UnitWidth, string Data) : CpclCommand;
}
