using SkiaSharp;

namespace YesVirtualPrinter.Core.Rendering;

/// <summary>
/// Encodes <see cref="SKBitmap"/> instances as PNG files asynchronously.
/// </summary>
internal static class SkiaPngWriter
{
    public static async Task WritePngAsync(
        SKBitmap bitmap,
        string outputPath,
        CancellationToken cancellationToken)
    {
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData encoded = image.Encode(SKEncodedImageFormat.Png, 100);

        var dataStream = encoded.AsStream();
        await using (dataStream.ConfigureAwait(false))
        {
            var fileStream = new FileStream(
                outputPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 16_384,
                useAsync: true);
            await using (fileStream.ConfigureAwait(false))
            {
                await dataStream.CopyToAsync(fileStream, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
