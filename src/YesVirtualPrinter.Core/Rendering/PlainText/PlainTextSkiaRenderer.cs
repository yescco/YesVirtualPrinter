using System.Text;
using SkiaSharp;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Rendering.PlainText;

/// <summary>
/// Offline monospace SkiaSharp renderer for <see cref="DetectedProtocol.PlainText"/> fallback payloads.
/// </summary>
public sealed class PlainTextSkiaRenderer : IPrintRenderer
{
    private const int CanvasWidth = 780;
    private const int MinCanvasHeight = 120;
    private const int MaxCanvasHeight = 32_768;
    private const float Padding = 20f;
    private const float FontSize = 18f;
    private const float LineHeight = 24f;

    /// <inheritdoc />
    public bool CanRender(DetectedProtocol protocol)
        => protocol == DetectedProtocol.PlainText;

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
        string text = encoding.GetString(rawPayload)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Replace("\t", "    ", StringComparison.Ordinal);

        float maxContentWidth = CanvasWidth - (Padding * 2f);
        int maxLines = Math.Max(1, (int)Math.Floor((MaxCanvasHeight - (Padding * 2f)) / LineHeight));
        List<string> wrappedLines = WrapLines(text, maxContentWidth, maxLines);

        int totalHeight = Math.Clamp(
            (int)Math.Ceiling((Padding * 2f) + (wrappedLines.Count * LineHeight)),
            MinCanvasHeight,
            MaxCanvasHeight);

        Directory.CreateDirectory(pageOutputDir);
        string outputPath = Path.Combine(pageOutputDir, "page_0001.png");

        using var bitmap = new SKBitmap(CanvasWidth, totalHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);

        float baselineY = Padding + FontSize;
        foreach (string line in wrappedLines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (baselineY > totalHeight)
            {
                break;
            }

            if (!string.IsNullOrEmpty(line))
            {
                FontFallbackProvider.DrawText(
                    canvas,
                    line,
                    Padding,
                    baselineY,
                    FontSize,
                    SKColors.Black,
                    bold: false,
                    monospace: true);
            }

            baselineY += LineHeight;
        }

        await SkiaPngWriter.WritePngAsync(bitmap, outputPath, cancellationToken).ConfigureAwait(false);

        var page = new RenderedPage(job.Id, 0, outputPath, CanvasWidth, totalHeight);
        return new RenderOutput(true, [page]);
    }

    private static List<string> WrapLines(string text, float maxContentWidth, int maxLines)
    {
        var result = new List<string>();
        string[] rawLines = text.Split('\n', maxLines + 1);

        foreach (string rawLine in rawLines)
        {
            if (result.Count >= maxLines)
            {
                break;
            }

            if (string.IsNullOrEmpty(rawLine))
            {
                result.Add(string.Empty);
                continue;
            }

            var current = new StringBuilder();
            foreach (Rune rune in rawLine.EnumerateRunes())
            {
                string next = rune.ToString();
                if (current.Length > 0
                    && FontFallbackProvider.MeasureTextWidth(current.ToString() + next, FontSize, bold: false, monospace: true) > maxContentWidth)
                {
                    result.Add(current.ToString());
                    current.Clear();
                    if (result.Count >= maxLines)
                    {
                        break;
                    }
                }

                current.Append(next);
            }

            if (result.Count < maxLines && current.Length > 0)
            {
                result.Add(current.ToString());
            }
        }

        return result;
    }
}
