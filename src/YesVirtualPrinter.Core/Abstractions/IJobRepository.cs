using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Abstractions;

/// <summary>
/// Persists print job metadata, immutable raw <c>.prn</c> files, and rendered PNG pages.
/// </summary>
public interface IJobRepository
{
    /// <summary>
    /// Initializes storage directories and database schema.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists the raw payload to disk and records a <see cref="PrintJobStatus.Queued"/> entry before rendering begins.
    /// </summary>
    /// <param name="jobId">Unique job identifier.</param>
    /// <param name="receivedAtUtc">UTC timestamp when the payload was received.</param>
    /// <param name="protocol">Detected protocol.</param>
    /// <param name="rawPayload">Immutable raw payload bytes.</param>
    /// <param name="renderParameters">Initial rendering parameters.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The persisted <see cref="PrintJob"/> record.</returns>
    Task<PrintJob> CreateQueuedJobAsync(
        Guid jobId,
        DateTimeOffset receivedAtUtc,
        DetectedProtocol protocol,
        byte[] rawPayload,
        RenderParameters renderParameters,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks an existing job as <see cref="PrintJobStatus.Rendering"/> with updated parameters.
    /// </summary>
    /// <param name="jobId">Job identifier.</param>
    /// <param name="renderParameters">Parameters used for this render attempt.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task UpdateJobRenderingAsync(
        Guid jobId,
        RenderParameters renderParameters,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the terminal status, rendered pages, or error diagnostics of a job.
    /// </summary>
    /// <param name="jobId">Job identifier.</param>
    /// <param name="status">Terminal status (<see cref="PrintJobStatus.Succeeded"/> or <see cref="PrintJobStatus.Failed"/>).</param>
    /// <param name="pages">Rendered pages when succeeded; empty otherwise.</param>
    /// <param name="errorCode">Optional error code when failed.</param>
    /// <param name="errorMessage">Optional error message when failed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task UpdateJobResultAsync(
        Guid jobId,
        PrintJobStatus status,
        IReadOnlyList<RenderedPage> pages,
        string? errorCode,
        string? errorMessage,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a job and its rendered pages by identifier.
    /// </summary>
    /// <param name="jobId">Job identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matching <see cref="PrintJob"/>, or <see langword="null"/> if not found.</returns>
    Task<PrintJob?> GetJobAsync(Guid jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists persisted jobs ordered by descending sequence number.
    /// </summary>
    /// <param name="limit">Maximum number of jobs to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Ordered list of persisted jobs.</returns>
    Task<IReadOnlyList<PrintJob>> ListJobsAsync(int limit = 100, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the immutable raw payload bytes for an existing job.
    /// </summary>
    /// <param name="jobId">Job identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The raw payload byte array.</returns>
    Task<byte[]> ReadRawPayloadAsync(Guid jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Enforces bounded FIFO retention by deleting the oldest jobs and their disk artifacts beyond <paramref name="maxHistoryJobs"/>.
    /// </summary>
    /// <param name="maxHistoryJobs">Maximum number of jobs to retain.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of evicted jobs.</returns>
    Task<int> EnforceFifoLimitAsync(int maxHistoryJobs, CancellationToken cancellationToken = default);
}
