using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Abstractions;

/// <summary>
/// Coordinates GitHub Releases update discovery, SHA-256 verified MSI download, cleanup, and handoff launch.
/// </summary>
public interface IAppUpdateService
{
    /// <summary>
    /// Checks GitHub Releases for a newer eligible version.
    /// </summary>
    /// <param name="includePrereleases">Whether prereleases are allowed even if the running version is stable.</param>
    /// <param name="skippedVersion">Optional version string previously skipped by the user.</param>
    /// <param name="ignoreSkippedVersion">When <see langword="true"/>, returns updates even if matching <paramref name="skippedVersion"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The update check result.</returns>
    Task<UpdateCheckResult> CheckForUpdatesAsync(
        bool includePrereleases,
        string? skippedVersion,
        bool ignoreSkippedVersion,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Downloads <c>SHA256SUMS.txt</c> and the MSI installer into user-private storage and verifies SHA-256.
    /// </summary>
    /// <param name="update">Target update metadata.</param>
    /// <param name="progress">Optional progress receiver.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The download and verification outcome.</returns>
    Task<UpdateDownloadResult> DownloadAndVerifyAsync(
        AppUpdateInfo update,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts the unprivileged detached handoff script to upgrade using a verified MSI inside the updates directory.
    /// </summary>
    /// <param name="verifiedInstallerPath">Absolute path to the verified MSI installer.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The launch outcome.</returns>
    Task<UpdateLaunchResult> LaunchInstallerAndHandoffAsync(
        string verifiedInstallerPath,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes stale installer and temporary download files from the updates directory on a best-effort basis.
    /// </summary>
    void CleanupStaleUpdateFiles();
}
