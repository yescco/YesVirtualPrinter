using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Updating;

/// <summary>
/// Result of parsing a GitHub Releases JSON payload.
/// </summary>
/// <param name="BestUpdate">Highest eligible update newer than the current version, if complete.</param>
/// <param name="IncompleteNewerVersionTag">Tag of a newer eligible release missing required MSI or checksum assets.</param>
/// <param name="ErrorCode">Machine-readable parse error code, if JSON parsing failed.</param>
/// <param name="ErrorMessage">Human-readable parse error message, if JSON parsing failed.</param>
public sealed record GitHubReleaseParseResult(
    AppUpdateInfo? BestUpdate,
    string? IncompleteNewerVersionTag = null,
    string? ErrorCode = null,
    string? ErrorMessage = null);
