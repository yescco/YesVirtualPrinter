using YesVirtualPrinter.Core.Updating;

namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Result returned when checking GitHub Releases for a newer application version.
/// </summary>
/// <param name="Status">Check outcome classification.</param>
/// <param name="CurrentVersion">Current running application version.</param>
/// <param name="AvailableUpdate">Update metadata when a newer release was detected.</param>
/// <param name="ErrorCode">Machine-readable error code when <paramref name="Status"/> is <see cref="UpdateCheckStatus.Failed"/>.</param>
/// <param name="ErrorMessage">User-facing failure message when <paramref name="Status"/> is <see cref="UpdateCheckStatus.Failed"/>.</param>
/// <param name="ReleasesPageUri">Fallback GitHub Releases page URI.</param>
public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    SemanticVersion CurrentVersion,
    AppUpdateInfo? AvailableUpdate = null,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    Uri? ReleasesPageUri = null);
