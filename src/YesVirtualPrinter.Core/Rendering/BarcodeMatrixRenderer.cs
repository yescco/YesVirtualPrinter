using SkiaSharp;
using ZXing;
using ZXing.Common;

namespace YesVirtualPrinter.Core.Rendering;

/// <summary>
/// Draws ZXing <see cref="BitMatrix"/> barcodes and QR codes onto a SkiaSharp <see cref="SKCanvas"/>.
/// </summary>
public static class BarcodeMatrixRenderer
{
    /// <summary>
    /// Renders <paramref name="matrix"/> into the specified <paramref name="destination"/> rectangle on <paramref name="canvas"/>.
    /// </summary>
    /// <param name="canvas">Target Skia canvas.</param>
    /// <param name="matrix">ZXing barcode bit matrix.</param>
    /// <param name="destination">Target drawing rectangle.</param>
    /// <param name="foreground">Foreground module color.</param>
    /// <param name="background">Background fill color.</param>
    public static void DrawMatrix(
        SKCanvas canvas,
        BitMatrix matrix,
        SKRect destination,
        SKColor foreground,
        SKColor background)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(matrix);

        if (matrix.Width <= 0 || matrix.Height <= 0 || destination.Width <= 0 || destination.Height <= 0)
        {
            return;
        }

        using var bgPaint = new SKPaint
        {
            Color = background,
            Style = SKPaintStyle.Fill,
            IsAntialias = false,
        };
        canvas.DrawRect(destination, bgPaint);

        using var fgPaint = new SKPaint
        {
            Color = foreground,
            Style = SKPaintStyle.Fill,
            IsAntialias = false,
        };

        float cellWidth = destination.Width / matrix.Width;
        float cellHeight = destination.Height / matrix.Height;

        for (int y = 0; y < matrix.Height; y++)
        {
            float top = destination.Top + (y * cellHeight);
            float bottom = destination.Top + ((y + 1) * cellHeight);

            int runStart = -1;
            for (int x = 0; x <= matrix.Width; x++)
            {
                bool isSet = x < matrix.Width && matrix[x, y];
                if (isSet && runStart < 0)
                {
                    runStart = x;
                }
                else if (!isSet && runStart >= 0)
                {
                    float left = destination.Left + (runStart * cellWidth);
                    float right = destination.Left + (x * cellWidth);
                    canvas.DrawRect(new SKRect(left, top, right, bottom), fgPaint);
                    runStart = -1;
                }
            }
        }
    }

    /// <summary>
    /// Encodes <paramref name="content"/> into a <see cref="BitMatrix"/> using ZXing.Net, returning <see langword="null"/> if encoding fails.
    /// </summary>
    /// <param name="format">Target barcode format.</param>
    /// <param name="content">Payload string to encode.</param>
    /// <param name="width">Requested matrix width in modules/pixels.</param>
    /// <param name="height">Requested matrix height in modules/pixels.</param>
    /// <returns>The encoded <see cref="BitMatrix"/>, or <see langword="null"/> on invalid input.</returns>
    public static BitMatrix? TryEncode(BarcodeFormat format, string content, int width, int height)
    {
        if (string.IsNullOrEmpty(content))
        {
            return null;
        }

        try
        {
            var writer = new MultiFormatWriter();
            var hints = new Dictionary<EncodeHintType, object>
            {
                [EncodeHintType.MARGIN] = 1,
            };

            return writer.encode(content, format, Math.Max(1, width), Math.Max(1, height), hints);
        }
        catch (WriterException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
