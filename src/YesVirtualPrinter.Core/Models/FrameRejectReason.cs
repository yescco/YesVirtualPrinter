namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Reason a print stream frame was rejected during TCP ingestion.
/// </summary>
public enum FrameRejectReason
{
    /// <summary>
    /// The frame was accepted without rejection.
    /// </summary>
    None = 0,

    /// <summary>
    /// The incoming stream exceeded the configured maximum payload byte cap.
    /// </summary>
    PayloadTooLarge = 1,
}
