namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Outcome of launching the detached unprivileged installer handoff process.
/// </summary>
/// <param name="Success">Whether the handoff process was started successfully.</param>
/// <param name="ErrorCode">Machine-readable error code when unsuccessful.</param>
/// <param name="ErrorMessage">User-facing failure message when unsuccessful.</param>
public sealed record UpdateLaunchResult(
    bool Success,
    string? ErrorCode = null,
    string? ErrorMessage = null);
