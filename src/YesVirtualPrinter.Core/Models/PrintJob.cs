namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Persisted print job record combining raw payload metadata, status, and rendered pages.
/// </summary>
public sealed record PrintJob
{
    /// <summary>
    /// Gets the unique job identifier.
    /// </summary>
    public Guid Id { get; init; }

    /// <summary>
    /// Gets the monotonically increasing job sequence number.
    /// </summary>
    public long SequenceNumber { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the raw payload was received.
    /// </summary>
    public DateTimeOffset ReceivedAtUtc { get; init; }

    /// <summary>
    /// Gets the detected protocol of the print payload.
    /// </summary>
    public DetectedProtocol Protocol { get; init; }

    /// <summary>
    /// Gets the current job lifecycle status.
    /// </summary>
    public PrintJobStatus Status { get; init; }

    /// <summary>
    /// Gets the immutable raw payload length in bytes.
    /// </summary>
    public long PayloadByteLength { get; init; }

    /// <summary>
    /// Gets the path to the immutable raw <c>.prn</c> file on disk.
    /// </summary>
    public string RawPayloadPath { get; init; } = string.Empty;

    /// <summary>
    /// Gets the number of rendered pages.
    /// </summary>
    public int PageCount { get; init; }

    /// <summary>
    /// Gets the rendering parameters applied to this job.
    /// </summary>
    public RenderParameters RenderParameters { get; init; } = new();

    /// <summary>
    /// Gets the optional machine-readable error code when <see cref="Status"/> is <see cref="PrintJobStatus.Failed"/>.
    /// </summary>
    public string? ErrorCode { get; init; }

    /// <summary>
    /// Gets the optional diagnostic error message when <see cref="Status"/> is <see cref="PrintJobStatus.Failed"/>.
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Gets the ordered list of rendered pages (empty when not <see cref="PrintJobStatus.Succeeded"/>).
    /// </summary>
    public IReadOnlyList<RenderedPage> Pages { get; init; } = [];
}
