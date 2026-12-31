using YesVirtualPrinter.Core.Updating;

namespace YesVirtualPrinter.Infrastructure.Updating;

/// <summary>
/// Endpoint and validation policy configuration for <see cref="GitHubAppUpdateService"/>.
/// Hardcoded to official GitHub URLs in production and overridable only by internal tests.
/// </summary>
internal sealed record GitHubUpdateEndpointOptions
{
    public const long DefaultMaxInstallerBytes = 512L * 1024L * 1024L;

    public required Uri LatestReleaseApiUri { get; init; }

    public required Uri ReleasesListApiUri { get; init; }

    public required Uri ReleasesPageUri { get; init; }

    public required Func<Uri, bool> ApiUriValidator { get; init; }

    public required Func<Uri, bool> InitialDownloadUriValidator { get; init; }

    public required Func<Uri, bool> RedirectDownloadUriValidator { get; init; }

    public required Func<Uri, bool> ReleasePageUriValidator { get; init; }

    public long MaxInstallerBytes { get; init; } = DefaultMaxInstallerBytes;

    public static GitHubUpdateEndpointOptions Official { get; } = new()
    {
        LatestReleaseApiUri = UpdateUrlPolicy.LatestReleaseApiUri,
        ReleasesListApiUri = UpdateUrlPolicy.ReleasesListApiUri,
        ReleasesPageUri = UpdateUrlPolicy.ReleasesPageUri,
        ApiUriValidator = UpdateUrlPolicy.IsAllowedApiUri,
        InitialDownloadUriValidator = UpdateUrlPolicy.IsAllowedInitialDownloadUri,
        RedirectDownloadUriValidator = UpdateUrlPolicy.IsAllowedRedirectDownloadUri,
        ReleasePageUriValidator = UpdateUrlPolicy.IsAllowedReleasePageUri,
        MaxInstallerBytes = DefaultMaxInstallerBytes,
    };
}
