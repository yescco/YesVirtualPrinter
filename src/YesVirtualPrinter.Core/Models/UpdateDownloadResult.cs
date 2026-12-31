namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Outcome of downloading and SHA-256 verifying an update MSI installer.
/// </summary>
/// <param name="Success">Whether the MSI was downloaded and verified successfully.</param>
/// <param name="InstallerFilePath">Full path to the verified MSI file when successful.</param>
/// <param name="VerifiedSha256">Lowercase 64-character verified SHA-256 hex digest when successful.</param>
/// <param name="ErrorCode">Machine-readable error code when unsuccessful.</param>
/// <param name="ErrorMessage">User-facing failure message when unsuccessful.</param>
/// <param name="IsCancelled">Whether the operation ended due to caller cancellation.</param>
public sealed record UpdateDownloadResult(
    bool Success,
    string? InstallerFilePath = null,
    string? VerifiedSha256 = null,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    bool IsCancelled = false);
