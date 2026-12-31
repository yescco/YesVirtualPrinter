namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Result of executing an external process.
/// </summary>
/// <param name="ExitCode">Process exit code when exited normally.</param>
/// <param name="StandardOutput">Captured standard output text.</param>
/// <param name="StandardError">Captured standard error text.</param>
/// <param name="TimedOut">Whether execution exceeded the requested timeout and was terminated.</param>
/// <param name="IsElevationCancelled">Whether a UAC elevation request was cancelled by the user.</param>
/// <param name="LaunchError">Optional error message when process launch failed.</param>
/// <param name="ProcessId">Optional OS process identifier of the launched process.</param>
public sealed record ProcessRunResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool TimedOut,
    bool IsElevationCancelled,
    string? LaunchError,
    int? ProcessId = null);
