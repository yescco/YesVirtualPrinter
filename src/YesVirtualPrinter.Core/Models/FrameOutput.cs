namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Output emitted by <see cref="Framing.PrintStreamFramer"/> for a completed or rejected frame.
/// </summary>
/// <param name="Payload">Captured payload bytes when accepted; <see langword="null"/> when rejected.</param>
/// <param name="RejectReason">Rejection reason when payload capture was aborted.</param>
public sealed record FrameOutput(
    byte[]? Payload,
    FrameRejectReason RejectReason);
