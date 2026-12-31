namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Event arguments raised when an incoming print frame is rejected before persistence.
/// </summary>
public sealed class FrameRejectedEventArgs : EventArgs
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FrameRejectedEventArgs"/> class.
    /// </summary>
    /// <param name="reason">The rejection reason.</param>
    /// <param name="receivedBytes">Total bytes received before aborting.</param>
    /// <param name="maxPayloadBytes">Configured maximum payload byte limit.</param>
    /// <param name="message">Human-readable rejection message.</param>
    public FrameRejectedEventArgs(
        FrameRejectReason reason,
        long receivedBytes,
        long maxPayloadBytes,
        string message)
    {
        Reason = reason;
        ReceivedBytes = receivedBytes;
        MaxPayloadBytes = maxPayloadBytes;
        Message = message;
    }

    /// <summary>
    /// Gets the reason the frame was rejected.
    /// </summary>
    public FrameRejectReason Reason { get; }

    /// <summary>
    /// Gets the byte count received at the moment of rejection.
    /// </summary>
    public long ReceivedBytes { get; }

    /// <summary>
    /// Gets the configured payload byte cap.
    /// </summary>
    public long MaxPayloadBytes { get; }

    /// <summary>
    /// Gets the human-readable diagnostic message.
    /// </summary>
    public string Message { get; }
}
