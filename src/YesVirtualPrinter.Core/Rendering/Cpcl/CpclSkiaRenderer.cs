using System.Globalization;
using System.Text;
using SkiaSharp;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using ZXing;
using ZXing.Common;

namespace YesVirtualPrinter.Core.Rendering.Cpcl;

/// <summary>
/// Offline SkiaSharp and ZXing renderer for <see cref="DetectedProtocol.Cpcl"/> payloads.
/// </summary>
public sealed class CpclSkiaRenderer : IPrintRenderer
{
    private const int MaxRenderedPages = 100;

    /// <inheritdoc />
    public bool CanRender(DetectedProtocol protocol)
        => protocol == DetectedProtocol.Cpcl;

    /// <inheritdoc />
    public async Task<RenderOutput> RenderAsync(
        PrintJob job,
        byte[] rawPayload,
        string pageOutputDir,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(rawPayload);
        ArgumentException.ThrowIfNullOrWhiteSpace(pageOutputDir);

        cancellationToken.ThrowIfCancellationRequested();

        Encoding encoding = FontFallbackProvider.ResolveEncoding(job.RenderParameters.TextEncodingName);
        var parser = new CpclByteParser(encoding);
        IReadOnlyList<CpclPage> pages = parser.Parse(rawPayload);

        if (pages.Count == 0)
        {
            pages = [new CpclPage(576, 200, [])];
        }

        int pageCount = Math.Min(pages.Count, MaxRenderedPages);
        Directory.CreateDirectory(pageOutputDir);
        var renderedPages = new List<RenderedPage>(pageCount);

        for (int i = 0; i < pageCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CpclPage page = pages[i];
            int width = Math.Clamp(job.RenderParameters.CpclWidthDotsOverride ?? page.WidthDots, 64, 4096);
            int height = Math.Clamp(page.HeightDots, 64, 8192);

            string outputPath = Path.Combine(
                pageOutputDir,
                string.Create(CultureInfo.InvariantCulture, $"page_{i + 1:D4}.png"));

            await RenderPageToFileAsync(page, width, height, outputPath, cancellationToken).ConfigureAwait(false);
            renderedPages.Add(new RenderedPage(job.Id, i, outputPath, width, height));
        }

        return new RenderOutput(true, renderedPages);
    }

    private static async Task RenderPageToFileAsync(
        CpclPage page,
        int width,
        int height,
        string outputPath,
        CancellationToken cancellationToken)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);

        foreach (CpclCommand command in page.Commands)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DrawCommand(canvas, width, command);
        }

        await SkiaPngWriter.WritePngAsync(bitmap, outputPath, cancellationToken).ConfigureAwait(false);
    }

    private static void DrawCommand(SKCanvas canvas, int pageWidth, CpclCommand command)
    {
        switch (command)
        {
            case CpclCommand.Text text:
                DrawText(canvas, pageWidth, text);
                break;

            case CpclCommand.Line line:
                DrawLine(canvas, line);
                break;

            case CpclCommand.Box box:
                DrawBox(canvas, box);
                break;

            case CpclCommand.InverseLine inverse:
                DrawInverseLine(canvas, inverse);
                break;

            case CpclCommand.Bitmap bmp:
                DrawBitmap(canvas, bmp);
                break;

            case CpclCommand.Barcode1D barcode:
                DrawBarcode1D(canvas, barcode);
                break;

            case CpclCommand.QrCode qr:
                DrawQrCode(canvas, qr);
                break;
        }
    }

    private static void DrawText(SKCanvas canvas, int pageWidth, CpclCommand.Text text)
    {
        if (string.IsNullOrEmpty(text.Content))
        {
            return;
        }

        float baseSize = ResolveFontSize(text.Font, text.Size);
        float fontSize = baseSize * Math.Max(1, text.MagY);
        float scaleX = Math.Max(1, text.MagX) / (float)Math.Max(1, text.MagY);
        float measuredWidth = FontFallbackProvider.MeasureTextWidth(text.Content, fontSize, text.Bold) * scaleX;

        float x = text.Alignment switch
        {
            CpclAlignment.Center when text.RotationDegrees == 0 => Math.Max(0, (pageWidth - measuredWidth) / 2f),
            CpclAlignment.Right when text.RotationDegrees == 0 => Math.Max(0, pageWidth - measuredWidth - text.X),
            _ => text.X,
        };

        canvas.Save();
        canvas.Translate(x, text.Y);
        if (text.RotationDegrees != 0)
        {
            canvas.RotateDegrees(text.RotationDegrees);
        }

        if (Math.Abs(scaleX - 1f) > 0.01f)
        {
            canvas.Scale(scaleX, 1f);
        }

        FontFallbackProvider.DrawText(canvas, text.Content, 0, fontSize, fontSize, SKColors.Black, text.Bold);
        canvas.Restore();
    }

    private static float ResolveFontSize(int font, int size)
    {
        float basePx = font switch
        {
            0 => 14f,
            1 => 18f,
            2 => 20f,
            4 => 26f,
            5 => 32f,
            7 => 22f,
            _ => 20f,
        };

        return basePx + (Math.Clamp(size, 0, 6) * 4f);
    }

    private static void DrawLine(SKCanvas canvas, CpclCommand.Line line)
    {
        using var paint = new SKPaint
        {
            Color = SKColors.Black,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = line.StrokeWidth,
            IsAntialias = false,
        };
        canvas.DrawLine(line.X0, line.Y0, line.X1, line.Y1, paint);
    }

    private static void DrawBox(SKCanvas canvas, CpclCommand.Box box)
    {
        using var paint = new SKPaint
        {
            Color = SKColors.Black,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = box.StrokeWidth,
            IsAntialias = false,
        };
        float left = Math.Min(box.X0, box.X1);
        float top = Math.Min(box.Y0, box.Y1);
        float right = Math.Max(box.X0, box.X1);
        float bottom = Math.Max(box.Y0, box.Y1);
        canvas.DrawRect(new SKRect(left, top, right, bottom), paint);
    }

    private static void DrawInverseLine(SKCanvas canvas, CpclCommand.InverseLine inverse)
    {
        using var paint = new SKPaint
        {
            Color = SKColors.White,
            Style = SKPaintStyle.Fill,
            BlendMode = SKBlendMode.Difference,
            IsAntialias = false,
        };

        float left = Math.Min(inverse.X0, inverse.X1);
        float right = Math.Max(inverse.X0, inverse.X1);
        float top = Math.Min(inverse.Y0, inverse.Y1);
        float bottom = Math.Max(inverse.Y0, inverse.Y1) + inverse.Thickness;
        if (Math.Abs(right - left) < 1f)
        {
            right = left + inverse.Thickness;
        }

        canvas.DrawRect(new SKRect(left, top, right, bottom), paint);
    }

    private static void DrawBitmap(SKCanvas canvas, CpclCommand.Bitmap bmp)
    {
        int widthBytes = bmp.WidthPixels / 8;
        using var paint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill, IsAntialias = false };

        for (int row = 0; row < bmp.HeightRows; row++)
        {
            int rowOffset = row * widthBytes;
            if (rowOffset >= bmp.Data.Length)
            {
                break;
            }

            for (int xb = 0; xb < widthBytes && rowOffset + xb < bmp.Data.Length; xb++)
            {
                byte b = bmp.Data[rowOffset + xb];
                if (b == 0)
                {
                    continue;
                }

                for (int bit = 0; bit < 8; bit++)
                {
                    if ((b & (0x80 >> bit)) != 0)
                    {
                        float px = bmp.X + (xb * 8) + bit;
                        float py = bmp.Y + row;
                        canvas.DrawRect(new SKRect(px, py, px + 1, py + 1), paint);
                    }
                }
            }
        }
    }

    private static void DrawBarcode1D(SKCanvas canvas, CpclCommand.Barcode1D barcode)
    {
        BarcodeFormat format = barcode.Symbology switch
        {
            "39" => BarcodeFormat.CODE_39,
            "93" => BarcodeFormat.CODE_93,
            "UPCA" => BarcodeFormat.UPC_A,
            "UPCE" => BarcodeFormat.UPC_E,
            "EAN13" => BarcodeFormat.EAN_13,
            "EAN8" => BarcodeFormat.EAN_8,
            "I2OF5" => BarcodeFormat.ITF,
            "CODABAR" => BarcodeFormat.CODABAR,
            _ => BarcodeFormat.CODE_128,
        };

        int width = Math.Clamp(barcode.Data.Length * barcode.NarrowWidth * 14, 120, 480);
        BitMatrix? matrix = BarcodeMatrixRenderer.TryEncode(format, barcode.Data, width, barcode.Height);
        if (matrix is null)
        {
            return;
        }

        canvas.Save();
        canvas.Translate(barcode.X, barcode.Y);
        if (barcode.Vertical)
        {
            canvas.RotateDegrees(90);
        }

        BarcodeMatrixRenderer.DrawMatrix(
            canvas,
            matrix,
            new SKRect(0, 0, width, barcode.Height),
            SKColors.Black,
            SKColors.White);
        canvas.Restore();
    }

    private static void DrawQrCode(SKCanvas canvas, CpclCommand.QrCode qr)
    {
        int size = Math.Clamp(qr.UnitWidth * 26, 96, 280);
        BitMatrix? matrix = BarcodeMatrixRenderer.TryEncode(BarcodeFormat.QR_CODE, qr.Data, size, size);
        if (matrix is null)
        {
            return;
        }

        BarcodeMatrixRenderer.DrawMatrix(
            canvas,
            matrix,
            new SKRect(qr.X, qr.Y, qr.X + size, qr.Y + size),
            SKColors.Black,
            SKColors.White);
    }
}
