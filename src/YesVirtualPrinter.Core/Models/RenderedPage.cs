namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Metadata describing a single rendered PNG page belonging to a <see cref="PrintJob"/>.
/// </summary>
/// <param name="JobId">Parent print job identifier.</param>
/// <param name="PageIndex">Zero-based contiguous page index.</param>
/// <param name="ImagePath">Absolute path to the rendered PNG image on disk.</param>
/// <param name="PixelWidth">Rendered image width in pixels.</param>
/// <param name="PixelHeight">Rendered image height in pixels.</param>
public sealed record RenderedPage(
    Guid JobId,
    int PageIndex,
    string ImagePath,
    int PixelWidth,
    int PixelHeight);
