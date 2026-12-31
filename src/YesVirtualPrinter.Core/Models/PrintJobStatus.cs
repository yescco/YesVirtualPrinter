namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Lifecycle status of a captured <see cref="PrintJob"/>.
/// </summary>
public enum PrintJobStatus
{
    /// <summary>
    /// Raw payload is persisted and queued for rendering.
    /// </summary>
    Queued = 0,

    /// <summary>
    /// A renderer is actively generating output page images.
    /// </summary>
    Rendering = 1,

    /// <summary>
    /// Rendering completed and one or more PNG pages are available.
    /// </summary>
    Succeeded = 2,

    /// <summary>
    /// Rendering failed; raw payload remains preserved with diagnostic details.
    /// </summary>
    Failed = 3,
}
