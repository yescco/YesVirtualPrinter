namespace YesVirtualPrinter.Core.Updating;

/// <summary>
/// Hardcoded official GitHub repository coordinates and HTTPS URL allowlist rules for updates.
/// </summary>
public static class UpdateUrlPolicy
{
    /// <summary>GitHub repository owner.</summary>
    public const string RepositoryOwner = "yescco";

    /// <summary>GitHub repository name.</summary>
    public const string RepositoryName = "YesVirtualPrinter";

    private const string ApiHost = "api.github.com";
    private const string WebHost = "github.com";
    private const string ApiReleasesPrefix = "/repos/yescco/YesVirtualPrinter/releases";
    private const string ApiAssetsPrefix = "/repos/yescco/YesVirtualPrinter/releases/assets/";
    private const string WebReleasesPrefix = "/yescco/YesVirtualPrinter/releases";
    private const string WebDownloadPrefix = "/yescco/YesVirtualPrinter/releases/download/";

    private static readonly string[] AllowedRedirectAssetHosts =
    [
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "github-releases.githubusercontent.com",
    ];

    /// <summary>Gets the official GitHub Releases page URI.</summary>
    public static Uri ReleasesPageUri { get; } =
        new("https://github.com/yescco/YesVirtualPrinter/releases", UriKind.Absolute);

    /// <summary>Gets the GitHub REST API URI for the latest stable release.</summary>
    public static Uri LatestReleaseApiUri { get; } =
        new("https://api.github.com/repos/yescco/YesVirtualPrinter/releases/latest", UriKind.Absolute);

    /// <summary>Gets the GitHub REST API URI listing recent releases (including prereleases).</summary>
    public static Uri ReleasesListApiUri { get; } =
        new("https://api.github.com/repos/yescco/YesVirtualPrinter/releases?per_page=20", UriKind.Absolute);

    /// <summary>
    /// Validates whether <paramref name="uri"/> is an allowed GitHub Releases API endpoint.
    /// </summary>
    /// <param name="uri">Candidate URI.</param>
    /// <returns><see langword="true"/> when allowed; otherwise <see langword="false"/>.</returns>
    public static bool IsAllowedApiUri(Uri? uri)
        => IsStrictDefaultHttpsUri(uri)
           && string.Equals(uri!.Host, ApiHost, StringComparison.OrdinalIgnoreCase)
           && HasPathSegmentPrefix(uri.AbsolutePath, ApiReleasesPrefix);

    /// <summary>
    /// Validates whether <paramref name="uri"/> is an allowed initial GitHub release asset download URI.
    /// </summary>
    /// <param name="uri">Candidate URI.</param>
    /// <returns><see langword="true"/> when allowed; otherwise <see langword="false"/>.</returns>
    public static bool IsAllowedInitialDownloadUri(Uri? uri)
    {
        if (!IsStrictDefaultHttpsUri(uri))
        {
            return false;
        }

        if (string.Equals(uri!.Host, WebHost, StringComparison.OrdinalIgnoreCase))
        {
            return uri.AbsolutePath.StartsWith(WebDownloadPrefix, StringComparison.OrdinalIgnoreCase)
                   && !ContainsTraversalSegment(uri.AbsolutePath);
        }

        if (string.Equals(uri.Host, ApiHost, StringComparison.OrdinalIgnoreCase))
        {
            return uri.AbsolutePath.StartsWith(ApiAssetsPrefix, StringComparison.OrdinalIgnoreCase)
                   && !ContainsTraversalSegment(uri.AbsolutePath);
        }

        return false;
    }

    /// <summary>
    /// Validates whether <paramref name="uri"/> is an allowed redirect target while downloading release assets.
    /// </summary>
    /// <param name="uri">Candidate redirect target URI.</param>
    /// <returns><see langword="true"/> when allowed; otherwise <see langword="false"/>.</returns>
    public static bool IsAllowedRedirectDownloadUri(Uri? uri)
    {
        if (IsAllowedInitialDownloadUri(uri))
        {
            return true;
        }

        if (!IsStrictDefaultHttpsUri(uri))
        {
            return false;
        }

        return AllowedRedirectAssetHosts.Contains(uri!.Host, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Validates whether <paramref name="uri"/> is an allowed GitHub Releases HTML page URI.
    /// </summary>
    /// <param name="uri">Candidate URI.</param>
    /// <returns><see langword="true"/> when allowed; otherwise <see langword="false"/>.</returns>
    public static bool IsAllowedReleasePageUri(Uri? uri)
        => IsStrictDefaultHttpsUri(uri)
           && string.Equals(uri!.Host, WebHost, StringComparison.OrdinalIgnoreCase)
           && HasPathSegmentPrefix(uri.AbsolutePath, WebReleasesPrefix)
           && !ContainsTraversalSegment(uri.AbsolutePath);

    private static bool IsStrictDefaultHttpsUri(Uri? uri)
        => uri is not null
           && uri.IsAbsoluteUri
           && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
           && uri.IsDefaultPort
           && string.IsNullOrEmpty(uri.UserInfo)
           && !string.IsNullOrWhiteSpace(uri.Host);

    private static bool HasPathSegmentPrefix(string path, string prefix)
        => string.Equals(path, prefix, StringComparison.OrdinalIgnoreCase)
           || path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase);

    private static bool ContainsTraversalSegment(string path)
    {
        string decoded = Uri.UnescapeDataString(path);
        string[] segments = decoded.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Any(static segment =>
            string.Equals(segment, "..", StringComparison.Ordinal) || segment.Contains('\\', StringComparison.Ordinal));
    }
}
