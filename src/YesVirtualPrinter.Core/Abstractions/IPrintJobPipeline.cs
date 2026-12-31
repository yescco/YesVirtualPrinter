using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Abstractions;

/// <summary>
/// Coordinates raw job persistence, protocol sniffing, bounded concurrent rendering, and notifications.
/// </summary>
public interface IPrintJobPipeline : IAsyncDisposable
{
    /// <summary>
    /// Occurs whenever a job is queued, starts rendering, succeeds, or fails.
    /// </summary>
    event EventHandler<PrintJobChangedEventArgs>? JobChanged;

    /// <summary>
    /// Occurs when an incoming frame is rejected before persistence.
    /// </summary>
    event EventHandler<FrameRejectedEventArgs>? FrameRejected;

    /// <summary>
    /// Initializes underlying job storage.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists a raw payload, enforces FIFO retention, and schedules rendering.
    /// </summary>
    /// <param name="rawPayload">Captured raw print stream bytes.</param>
    /// <param name="overrideParameters">Optional rendering parameters overriding protocol defaults.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The queued <see cref="PrintJob"/>.</returns>
    Task<PrintJob> EnqueueRawAsync(
        byte[] rawPayload,
        RenderParameters? overrideParameters = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Re-renders an existing job using its immutable <c>.prn</c> payload and new parameters.
    /// </summary>
    /// <param name="jobId">Existing job identifier.</param>
    /// <param name="newParameters">Updated rendering parameters.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The updated <see cref="PrintJob"/> after re-rendering.</returns>
    Task<PrintJob> ReRenderAsync(
        Guid jobId,
        RenderParameters newParameters,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Replays an existing job's immutable raw payload as a new queued job.
    /// </summary>
    /// <param name="jobId">Source job identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The newly queued <see cref="PrintJob"/>.</returns>
    Task<PrintJob> ReplayAsync(Guid jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Publishes a frame rejection notification to UI subscribers.
    /// </summary>
    /// <param name="args">Rejection details.</param>
    void NotifyFrameRejected(FrameRejectedEventArgs args);

    /// <summary>
    /// Waits for currently active background rendering tasks to complete, up to <paramref name="timeout"/>.
    /// </summary>
    /// <param name="timeout">Maximum duration to wait for active renders to finish.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if all active renders finished before timeout; otherwise <see langword="false"/>.</returns>
    Task<bool> WaitForIdleAsync(TimeSpan timeout, CancellationToken cancellationToken = default);
}
