using System.Text;
using SkiaSharp;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using ZXing;
using ZXing.Common;

namespace YesVirtualPrinter.Core.Rendering.EscPos;

/// <summary>
/// Offline SkiaSharp and ZXing renderer for <see cref="DetectedProtocol.EscPos"/> payloads.
/// </summary>
public sealed class EscPosSkiaRenderer : IPrintRenderer
{
    private const int Width80MmPixels = 576;
    private const int Width58MmPixels = 384;
    private const float BaseFontSize = 22f;
    private const float LineSpacing = 6f;
    private const float HorizontalPadding = 12f;
    private const float VerticalPadding = 16f;
    private const int MinCanvasHeight = 64;
    private const int MaxCanvasHeight = 32_768;

    /// <inheritdoc />
    public bool CanRender(DetectedProtocol protocol)
        => protocol == DetectedProtocol.EscPos;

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

        int canvasWidth = job.RenderParameters.EscPosPaperWidthMm == 58
            ? Width58MmPixels
            : Width80MmPixels;

        Encoding encoding = FontFallbackProvider.ResolveEncoding(job.RenderParameters.TextEncodingName);
        IReadOnlyList<EscPosInstruction> instructions = EscPosParser.Parse(rawPayload, encoding);

        List<LayoutElement> elements = BuildLayout(instructions, canvasWidth);
        int totalHeight = Math.Clamp(
            (int)Math.Ceiling(VerticalPadding + elements.Sum(static e => e.Height) + VerticalPadding),
            MinCanvasHeight,
            MaxCanvasHeight);

        Directory.CreateDirectory(pageOutputDir);
        string outputPath = Path.Combine(pageOutputDir, "page_0001.png");

        using var bitmap = new SKBitmap(canvasWidth, totalHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);

        float cursorY = VerticalPadding;
        foreach (LayoutElement element in elements)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (cursorY >= totalHeight)
            {
                break;
            }

            element.Draw(canvas, canvasWidth, cursorY);
            cursorY += element.Height;
        }

        await SkiaPngWriter.WritePngAsync(bitmap, outputPath, cancellationToken).ConfigureAwait(false);

        var page = new RenderedPage(job.Id, 0, outputPath, canvasWidth, totalHeight);
        return new RenderOutput(true, [page]);
    }

    private static List<LayoutElement> BuildLayout(
        IReadOnlyList<EscPosInstruction> instructions,
        int canvasWidth)
    {
        var elements = new List<LayoutElement>();
        var currentLineRuns = new List<EscPosInstruction.TextRun>();
        float maxContentWidth = canvasWidth - (HorizontalPadding * 2f);
        float accumulatedHeight = VerticalPadding * 2f;

        foreach (EscPosInstruction instruction in instructions)
        {
            if (accumulatedHeight >= MaxCanvasHeight)
            {
                currentLineRuns.Clear();
                break;
            }

            switch (instruction)
            {
                case EscPosInstruction.TextRun run:
                    currentLineRuns.Add(run);
                    if (run.EndsWithNewLine)
                    {
                        AddWrappedTextLines(currentLineRuns, maxContentWidth, elements, ref accumulatedHeight);
                        currentLineRuns.Clear();
                    }
                    break;

                case EscPosInstruction.RasterBitmap raster:
                    FlushPendingRuns(currentLineRuns, maxContentWidth, elements, ref accumulatedHeight);
                    float rasterHeight = (raster.HeightPixels * raster.ScaleY) + 8f;
                    TryAddElement(elements, ref accumulatedHeight, new RasterBitmapElement(raster, rasterHeight));
                    break;

                case EscPosInstruction.BitImage bitImage:
                    FlushPendingRuns(currentLineRuns, maxContentWidth, elements, ref accumulatedHeight);
                    float bitHeight = (bitImage.BytesPerColumn * 8) + 8f;
                    TryAddElement(elements, ref accumulatedHeight, new BitImageElement(bitImage, bitHeight));
                    break;

                case EscPosInstruction.Barcode barcode:
                    FlushPendingRuns(currentLineRuns, maxContentWidth, elements, ref accumulatedHeight);
                    float barcodeHeight = Math.Clamp(barcode.BarHeightDots, 48, 160) + 28f;
                    TryAddElement(elements, ref accumulatedHeight, new BarcodeElement(barcode, barcodeHeight));
                    break;

                case EscPosInstruction.QrCode qrCode:
                    FlushPendingRuns(currentLineRuns, maxContentWidth, elements, ref accumulatedHeight);
                    int qrSize = Math.Clamp(qrCode.ModuleSize * 29, 120, Math.Min(240, (int)maxContentWidth));
                    TryAddElement(elements, ref accumulatedHeight, new QrCodeElement(qrCode, qrSize + 16f, qrSize));
                    break;

                case EscPosInstruction.CutLine:
                    FlushPendingRuns(currentLineRuns, maxContentWidth, elements, ref accumulatedHeight);
                    TryAddElement(elements, ref accumulatedHeight, new CutLineElement(24f));
                    break;
            }
        }

        FlushPendingRuns(currentLineRuns, maxContentWidth, elements, ref accumulatedHeight);
        return elements;
    }

    private static bool TryAddElement(
        List<LayoutElement> elements,
        ref float accumulatedHeight,
        LayoutElement element)
    {
        if (accumulatedHeight >= MaxCanvasHeight)
        {
            return false;
        }

        elements.Add(element);
        accumulatedHeight += element.Height;
        return accumulatedHeight < MaxCanvasHeight;
    }

    private static void FlushPendingRuns(
        List<EscPosInstruction.TextRun> runs,
        float maxContentWidth,
        List<LayoutElement> elements,
        ref float accumulatedHeight)
    {
        if (runs.Count == 0 || accumulatedHeight >= MaxCanvasHeight)
        {
            runs.Clear();
            return;
        }

        AddWrappedTextLines(runs, maxContentWidth, elements, ref accumulatedHeight);
        runs.Clear();
    }

    private static void AddWrappedTextLines(
        List<EscPosInstruction.TextRun> runs,
        float maxContentWidth,
        List<LayoutElement> elements,
        ref float accumulatedHeight)
    {
        EscPosInstruction.TextRun primary = runs[^1];
        string combined = string.Concat(runs.Select(static r => r.Text));

        if (string.IsNullOrEmpty(combined))
        {
            float emptyHeight = (BaseFontSize * Math.Max(1, primary.HeightScale)) + LineSpacing;
            TryAddElement(elements, ref accumulatedHeight, new TextLineElement(string.Empty, primary, emptyHeight));
            return;
        }

        float effectiveFontSize = BaseFontSize * Math.Max(1, Math.Min(4, primary.HeightScale));
        float scaleX = Math.Max(1, Math.Min(4, primary.WidthScale)) / (float)Math.Max(1, Math.Min(4, primary.HeightScale));

        var sb = new StringBuilder();
        foreach (Rune rune in combined.EnumerateRunes())
        {
            string candidate = sb.ToString() + rune.ToString();
            float width = FontFallbackProvider.MeasureTextWidth(candidate, effectiveFontSize, primary.Bold) * scaleX;
            if (sb.Length > 0 && width > maxContentWidth)
            {
                if (!TryAddElement(elements, ref accumulatedHeight, new TextLineElement(sb.ToString(), primary, effectiveFontSize + LineSpacing)))
                {
                    return;
                }

                sb.Clear();
            }

            sb.Append(rune.ToString());
        }

        if (sb.Length > 0)
        {
            TryAddElement(elements, ref accumulatedHeight, new TextLineElement(sb.ToString(), primary, effectiveFontSize + LineSpacing));
        }
    }

    private static float ResolveAlignedX(EscPosAlignment alignment, int canvasWidth, float elementWidth)
        => alignment switch
        {
            EscPosAlignment.Center => Math.Max(HorizontalPadding, (canvasWidth - elementWidth) / 2f),
            EscPosAlignment.Right => Math.Max(HorizontalPadding, canvasWidth - HorizontalPadding - elementWidth),
            _ => HorizontalPadding,
        };

    private abstract class LayoutElement(float height)
    {
        public float Height { get; } = height;

        public abstract void Draw(SKCanvas canvas, int canvasWidth, float topY);
    }

    private sealed class TextLineElement(string text, EscPosInstruction.TextRun style, float height) : LayoutElement(height)
    {
        public override void Draw(SKCanvas canvas, int canvasWidth, float topY)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            int hScale = Math.Max(1, Math.Min(4, style.HeightScale));
            int wScale = Math.Max(1, Math.Min(4, style.WidthScale));
            float fontSize = BaseFontSize * hScale;
            float xScaleRatio = wScale / (float)hScale;
            float measuredWidth = FontFallbackProvider.MeasureTextWidth(text, fontSize, style.Bold) * xScaleRatio;
            float startX = ResolveAlignedX(style.Alignment, canvasWidth, measuredWidth);
            float baselineY = topY + fontSize;

            if (style.Reverse)
            {
                using var bgPaint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill };
                canvas.DrawRect(new SKRect(startX - 2, topY, startX + measuredWidth + 2, topY + fontSize + 2), bgPaint);
            }

            SKColor textColor = style.Reverse ? SKColors.White : SKColors.Black;

            canvas.Save();
            if (Math.Abs(xScaleRatio - 1f) > 0.01f)
            {
                canvas.Translate(startX, 0);
                canvas.Scale(xScaleRatio, 1f);
                FontFallbackProvider.DrawText(canvas, text, 0, baselineY, fontSize, textColor, style.Bold);
            }
            else
            {
                FontFallbackProvider.DrawText(canvas, text, startX, baselineY, fontSize, textColor, style.Bold);
            }
            canvas.Restore();

            if (style.Underline)
            {
                using var linePaint = new SKPaint
                {
                    Color = textColor,
                    StrokeWidth = Math.Max(1.5f, hScale),
                };
                canvas.DrawLine(startX, baselineY + 2f, startX + measuredWidth, baselineY + 2f, linePaint);
            }
        }
    }

    private sealed class RasterBitmapElement(EscPosInstruction.RasterBitmap raster, float height) : LayoutElement(height)
    {
        public override void Draw(SKCanvas canvas, int canvasWidth, float topY)
        {
            int drawWidth = raster.WidthPixels * raster.ScaleX;
            float startX = ResolveAlignedX(raster.Alignment, canvasWidth, drawWidth);
            int widthBytes = raster.WidthPixels / 8;

            using var paint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill, IsAntialias = false };

            for (int y = 0; y < raster.HeightPixels; y++)
            {
                int rowOffset = y * widthBytes;
                if (rowOffset >= raster.Data.Length)
                {
                    break;
                }

                for (int xb = 0; xb < widthBytes && rowOffset + xb < raster.Data.Length; xb++)
                {
                    byte b = raster.Data[rowOffset + xb];
                    if (b == 0)
                    {
                        continue;
                    }

                    for (int bit = 0; bit < 8; bit++)
                    {
                        if ((b & (0x80 >> bit)) == 0)
                        {
                            continue;
                        }

                        float px = startX + (((xb * 8) + bit) * raster.ScaleX);
                        float py = topY + (y * raster.ScaleY);
                        canvas.DrawRect(new SKRect(px, py, px + raster.ScaleX, py + raster.ScaleY), paint);
                    }
                }
            }
        }
    }

    private sealed class BitImageElement(EscPosInstruction.BitImage bitImage, float height) : LayoutElement(height)
    {
        public override void Draw(SKCanvas canvas, int canvasWidth, float topY)
        {
            float startX = ResolveAlignedX(bitImage.Alignment, canvasWidth, bitImage.Columns);
            using var paint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill, IsAntialias = false };

            for (int col = 0; col < bitImage.Columns; col++)
            {
                int colOffset = col * bitImage.BytesPerColumn;
                if (colOffset >= bitImage.Data.Length)
                {
                    break;
                }

                for (int bIdx = 0; bIdx < bitImage.BytesPerColumn && colOffset + bIdx < bitImage.Data.Length; bIdx++)
                {
                    byte b = bitImage.Data[colOffset + bIdx];
                    if (b == 0)
                    {
                        continue;
                    }

                    for (int bit = 0; bit < 8; bit++)
                    {
                        if ((b & (0x80 >> bit)) != 0)
                        {
                            float py = topY + (bIdx * 8) + bit;
                            canvas.DrawRect(new SKRect(startX + col, py, startX + col + 1, py + 1), paint);
                        }
                    }
                }
            }
        }
    }

    private sealed class BarcodeElement(EscPosInstruction.Barcode barcode, float height) : LayoutElement(height)
    {
        public override void Draw(SKCanvas canvas, int canvasWidth, float topY)
        {
            (BarcodeFormat format, string normalizedData) = MapSymbology(barcode.SymbologyCode, barcode.Data);
            float maxW = canvasWidth - (HorizontalPadding * 2f);
            float targetW = Math.Min(maxW, Math.Max(180f, normalizedData.Length * 18f));
            float barHeight = Height - 26f;
            float startX = ResolveAlignedX(barcode.Alignment, canvasWidth, targetW);

            BitMatrix? matrix = BarcodeMatrixRenderer.TryEncode(format, normalizedData, (int)targetW, (int)barHeight);
            if (matrix is not null)
            {
                BarcodeMatrixRenderer.DrawMatrix(
                    canvas,
                    matrix,
                    new SKRect(startX, topY, startX + targetW, topY + barHeight),
                    SKColors.Black,
                    SKColors.White);
            }

            float textW = FontFallbackProvider.MeasureTextWidth(normalizedData, 14f);
            float textX = ResolveAlignedX(barcode.Alignment, canvasWidth, textW);
            FontFallbackProvider.DrawText(canvas, normalizedData, textX, topY + barHeight + 16f, 14f, SKColors.Black);
        }

        private static (BarcodeFormat Format, string Data) MapSymbology(byte symbologyCode, string rawData)
        {
            return symbologyCode switch
            {
                0 or 65 => (BarcodeFormat.UPC_A, rawData),
                1 or 66 => (BarcodeFormat.UPC_E, rawData),
                2 or 67 => (BarcodeFormat.EAN_13, rawData),
                3 or 68 => (BarcodeFormat.EAN_8, rawData),
                4 or 69 => (BarcodeFormat.CODE_39, rawData),
                5 or 70 => (BarcodeFormat.ITF, rawData),
                6 or 71 => (BarcodeFormat.CODABAR, rawData),
                72 => (BarcodeFormat.CODE_93, rawData),
                73 => (BarcodeFormat.CODE_128, StripCode128SubsetPrefix(rawData)),
                _ => (BarcodeFormat.CODE_128, StripCode128SubsetPrefix(rawData)),
            };
        }

        private static string StripCode128SubsetPrefix(string data)
        {
            if (data.Length >= 2 && data[0] == '{' && data[1] is 'A' or 'B' or 'C')
            {
                return data[2..];
            }

            return data;
        }
    }

    private sealed class QrCodeElement(EscPosInstruction.QrCode qrCode, float height, int qrSize) : LayoutElement(height)
    {
        public override void Draw(SKCanvas canvas, int canvasWidth, float topY)
        {
            float startX = ResolveAlignedX(qrCode.Alignment, canvasWidth, qrSize);
            BitMatrix? matrix = BarcodeMatrixRenderer.TryEncode(BarcodeFormat.QR_CODE, qrCode.Data, qrSize, qrSize);
            if (matrix is not null)
            {
                BarcodeMatrixRenderer.DrawMatrix(
                    canvas,
                    matrix,
                    new SKRect(startX, topY + 4f, startX + qrSize, topY + 4f + qrSize),
                    SKColors.Black,
                    SKColors.White);
            }
        }
    }

    private sealed class CutLineElement(float height) : LayoutElement(height)
    {
        public override void Draw(SKCanvas canvas, int canvasWidth, float topY)
        {
            float y = topY + (Height / 2f);
            using var paint = new SKPaint
            {
                Color = SKColors.Gray,
                StrokeWidth = 1.5f,
                PathEffect = SKPathEffect.CreateDash([8f, 6f], 0f),
            };
            canvas.DrawLine(HorizontalPadding, y, canvasWidth - HorizontalPadding, y, paint);
        }
    }
}
