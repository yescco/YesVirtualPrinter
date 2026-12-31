using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Abstractions;

/// <summary>
/// Renders a raw print job payload into PNG page images.
/// </summary>
public interface IPrintRenderer
{
    /// <summary>
    /// Determines whether this renderer handles the specified <see cref="DetectedProtocol"/>.
    /// </summary>
    /// <param name="protocol">The detected print stream protocol.</param>
    /// <returns><see langword="true"/> if supported; otherwise <see langword="false"/>.</returns>
    bool CanRender(DetectedProtocol protocol);

    /// <summary>
    /// Renders <paramref name="rawPayload"/> into one or more PNG images inside <paramref name="pageOutputDir"/>.
    /// </summary>
    /// <param name="job">Target print job metadata and render parameters.</param>
    /// <param name="rawPayload">Immutable raw payload bytes.</param>
    /// <param name="pageOutputDir">Directory where output PNG pages should be written.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The rendering outcome and generated pages.</returns>
    Task<RenderOutput> RenderAsync(
        PrintJob job,
        byte[] rawPayload,
        string pageOutputDir,
        CancellationToken cancellationToken = default);
}
