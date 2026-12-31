using YesVirtualPrinter.Core.Updating;

namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Describes a validated application release update available from GitHub Releases.
/// </summary>
/// <param name="Version">Parsed semantic version of the release.</param>
/// <param name="TagName">Release tag name (e.g. <c>v1.2.0</c>).</param>
/// <param name="Title">Release display title.</param>
/// <param name="ReleaseNotes">Formatted plain-text release notes.</param>
/// <param name="ReleasePageUri">Official GitHub Releases HTML page URI.</param>
/// <param name="InstallerFileName">Expected MSI asset filename.</param>
/// <param name="InstallerDownloadUri">Validated HTTPS download URI for the MSI asset.</param>
/// <param name="InstallerSizeBytes">Reported MSI asset byte size, if available.</param>
/// <param name="ChecksumDownloadUri">Validated HTTPS download URI for <c>SHA256SUMS.txt</c>.</param>
/// <param name="PublishedAtUtc">UTC publication timestamp, if available.</param>
/// <param name="IsPrerelease">Whether the release is marked as prerelease.</param>
public sealed record AppUpdateInfo(
    SemanticVersion Version,
    string TagName,
    string Title,
    string ReleaseNotes,
    Uri ReleasePageUri,
    string InstallerFileName,
    Uri InstallerDownloadUri,
    long? InstallerSizeBytes,
    Uri ChecksumDownloadUri,
    DateTimeOffset? PublishedAtUtc,
    bool IsPrerelease);
