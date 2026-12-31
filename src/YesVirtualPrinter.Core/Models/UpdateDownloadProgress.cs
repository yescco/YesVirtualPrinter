namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Progress snapshot emitted while downloading and verifying an update package.
/// </summary>
/// <param name="BytesReceived">Number of bytes received so far for the current stage.</param>
/// <param name="TotalBytes">Total expected byte length, if known.</param>
/// <param name="Stage">Current download/verification stage.</param>
public sealed record UpdateDownloadProgress(
    long BytesReceived,
    long? TotalBytes,
    UpdateDownloadStage Stage);
