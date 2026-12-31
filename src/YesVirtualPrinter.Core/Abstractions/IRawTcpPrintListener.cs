using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Abstractions;

/// <summary>
/// Loopback-only Raw TCP print listener bound strictly to <c>127.0.0.1</c>.
/// </summary>
public interface IRawTcpPrintListener : IAsyncDisposable
{
    /// <summary>
    /// Gets a value indicating whether the listener is actively accepting connections.
    /// </summary>
    bool IsListening { get; }

    /// <summary>
    /// Gets the actual bound port when listening, or <c>0</c> when stopped.
    /// </summary>
    int BoundPort { get; }

    /// <summary>
    /// Gets the last startup or socket error message, if any.
    /// </summary>
    string? LastError { get; }

    /// <summary>
    /// Gets the monotonically incremented count of chunks buffered into active framers.
    /// </summary>
    long BufferedChunkCount { get; }

    /// <summary>
    /// Occurs when listening state or error status changes.
    /// </summary>
    event EventHandler? StateChanged;

    /// <summary>
    /// Occurs whenever a non-empty chunk is buffered and the idle timer is armed or reset.
    /// </summary>
    event EventHandler? ChunkBuffered;

    /// <summary>
    /// Occurs when an incoming stream frame is rejected (e.g., payload exceeds maximum cap).
    /// </summary>
    event EventHandler<FrameRejectedEventArgs>? FrameRejected;

    /// <summary>
    /// Starts listening on <c>127.0.0.1</c> at the specified port.
    /// </summary>
    /// <param name="port">TCP port (<c>0</c> selects an ephemeral loopback port).</param>
    /// <param name="idleFrameTimeoutMs">Idle framing timeout in milliseconds.</param>
    /// <param name="maxPayloadBytes">Maximum allowed payload bytes per frame.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The startup outcome including bound port or conflict details.</returns>
    Task<ListenerStartResult> StartAsync(
        int port,
        int idleFrameTimeoutMs,
        long maxPayloadBytes,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Stops accepting new connections, drains active framing loops, and releases the socket.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task StopAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates framing parameters applied to incoming connections.
    /// </summary>
    /// <param name="idleFrameTimeoutMs">New idle timeout in milliseconds.</param>
    /// <param name="maxPayloadBytes">New maximum payload size in bytes.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task UpdateFramingAsync(
        int idleFrameTimeoutMs,
        long maxPayloadBytes,
        CancellationToken cancellationToken = default);
}
