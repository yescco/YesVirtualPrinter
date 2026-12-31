using System.Globalization;
using System.Text.Json;
using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Updating;

/// <summary>
/// Parses GitHub Releases REST API JSON payloads and selects the highest eligible application update.
/// </summary>
public static class GitHubReleaseParser
{
    private const string ChecksumAssetName = "SHA256SUMS.txt";

    /// <summary>
    /// Parses either a single release JSON object (<c>/releases/latest</c>) or an array (<c>/releases</c>).
    /// </summary>
    /// <param name="json">Raw JSON response payload.</param>
    /// <param name="isReleaseList">Whether <paramref name="json"/> is expected to be a JSON array.</param>
    /// <param name="currentVersion">Current application version.</param>
    /// <param name="includePrereleases">Whether prereleases are permitted regardless of <paramref name="currentVersion"/>.</param>
    /// <param name="initialDownloadUriValidator">Optional download URL validator (defaults to <see cref="UpdateUrlPolicy.IsAllowedInitialDownloadUri"/>).</param>
    /// <param name="releasePageUriValidator">Optional release HTML URL validator (defaults to <see cref="UpdateUrlPolicy.IsAllowedReleasePageUri"/>).</param>
    /// <returns>Structured selection result.</returns>
    public static GitHubReleaseParseResult ParseReleaseResponse(
        string json,
        bool isReleaseList,
        SemanticVersion currentVersion,
        bool includePrereleases,
        Func<Uri, bool>? initialDownloadUriValidator = null,
        Func<Uri, bool>? releasePageUriValidator = null)
    {
        ArgumentNullException.ThrowIfNull(currentVersion);
        if (string.IsNullOrWhiteSpace(json))
        {
            return new GitHubReleaseParseResult(null, ErrorCode: "UPDATE_INVALID_RESPONSE", ErrorMessage: "GitHub 返回了空的更新响应。");
        }

        Func<Uri, bool> downloadValidator = initialDownloadUriValidator ?? UpdateUrlPolicy.IsAllowedInitialDownloadUri;
        Func<Uri, bool> pageValidator = releasePageUriValidator ?? UpdateUrlPolicy.IsAllowedReleasePageUri;
        bool allowPrerelease = includePrereleases || currentVersion.IsPrerelease;

        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            return EvaluateDocument(document.RootElement, isReleaseList, currentVersion, allowPrerelease, downloadValidator, pageValidator);
        }
        catch (JsonException)
        {
            return new GitHubReleaseParseResult(null, ErrorCode: "UPDATE_INVALID_RESPONSE", ErrorMessage: "无法解析 GitHub Releases 响应 JSON。");
        }
    }

    private static GitHubReleaseParseResult EvaluateDocument(
        JsonElement root,
        bool isReleaseList,
        SemanticVersion currentVersion,
        bool allowPrerelease,
        Func<Uri, bool> downloadValidator,
        Func<Uri, bool> pageValidator)
    {
        if (isReleaseList && root.ValueKind != JsonValueKind.Array)
        {
            return new GitHubReleaseParseResult(null, ErrorCode: "UPDATE_INVALID_RESPONSE", ErrorMessage: "GitHub 发布列表格式无效。");
        }

        if (!isReleaseList && root.ValueKind != JsonValueKind.Object)
        {
            return new GitHubReleaseParseResult(null, ErrorCode: "UPDATE_INVALID_RESPONSE", ErrorMessage: "GitHub 最新版本响应格式无效。");
        }

        AppUpdateInfo? bestComplete = null;
        SemanticVersion? bestIncompleteVersion = null;
        string? bestIncompleteTag = null;

        IEnumerable<JsonElement> elements = isReleaseList ? root.EnumerateArray() : [root];
        foreach (JsonElement release in elements)
        {
            if (release.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            EvaluateSingleRelease(
                release,
                currentVersion,
                allowPrerelease,
                downloadValidator,
                pageValidator,
                ref bestComplete,
                ref bestIncompleteVersion,
                ref bestIncompleteTag);
        }

        if (bestComplete is not null)
        {
            return new GitHubReleaseParseResult(bestComplete);
        }

        return new GitHubReleaseParseResult(null, IncompleteNewerVersionTag: bestIncompleteTag);
    }

    private static void EvaluateSingleRelease(
        JsonElement release,
        SemanticVersion currentVersion,
        bool allowPrerelease,
        Func<Uri, bool> downloadValidator,
        Func<Uri, bool> pageValidator,
        ref AppUpdateInfo? bestComplete,
        ref SemanticVersion? bestIncompleteVersion,
        ref string? bestIncompleteTag)
    {
        if (GetBoolean(release, "draft"))
        {
            return;
        }

        string? tagName = GetString(release, "tag_name");
        if (!SemanticVersion.TryParse(tagName, out SemanticVersion? parsedVersion) || parsedVersion is null)
        {
            return;
        }

        bool isPrerelease = GetBoolean(release, "prerelease") || parsedVersion.IsPrerelease;
        if (!allowPrerelease && isPrerelease)
        {
            return;
        }

        if (parsedVersion <= currentVersion)
        {
            return;
        }

        AppUpdateInfo? candidate = TryBuildUpdateInfo(release, tagName!, parsedVersion, isPrerelease, downloadValidator, pageValidator);
        if (candidate is not null)
        {
            if (bestComplete is null || candidate.Version > bestComplete.Version)
            {
                bestComplete = candidate;
            }

            return;
        }

        if (bestIncompleteVersion is null || parsedVersion > bestIncompleteVersion)
        {
            bestIncompleteVersion = parsedVersion;
            bestIncompleteTag = tagName!.Trim();
        }
    }

    private static AppUpdateInfo? TryBuildUpdateInfo(
        JsonElement release,
        string rawTagName,
        SemanticVersion version,
        bool isPrerelease,
        Func<Uri, bool> downloadValidator,
        Func<Uri, bool> pageValidator)
    {
        if (!release.TryGetProperty("assets", out JsonElement assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        string expectedInstallerName = string.Create(
            CultureInfo.InvariantCulture,
            $"YesVirtualPrinter-{version.NormalizedVersion}-win-x64.msi");

        (Uri? installerUri, long? installerSize, Uri? checksumUri) = ExtractValidatedAssets(
            assets,
            expectedInstallerName,
            downloadValidator);

        if (installerUri is null || checksumUri is null)
        {
            return null;
        }

        string? htmlUrlRaw = GetString(release, "html_url");
        Uri releasePageUri = Uri.TryCreate(htmlUrlRaw, UriKind.Absolute, out Uri? parsedPageUri) && pageValidator(parsedPageUri)
            ? parsedPageUri
            : UpdateUrlPolicy.ReleasesPageUri;

        string tagName = rawTagName.Trim();
        string title = GetString(release, "name") is { Length: > 0 } rawTitle
            ? rawTitle.Trim()
            : $"Yes Virtual Printer {tagName}";
        string notes = ReleaseNotesFormatter.Format(GetString(release, "body"));
        DateTimeOffset? publishedAtUtc = GetDateTimeOffset(release, "published_at");

        return new AppUpdateInfo(
            Version: version,
            TagName: tagName,
            Title: title,
            ReleaseNotes: notes,
            ReleasePageUri: releasePageUri,
            InstallerFileName: expectedInstallerName,
            InstallerDownloadUri: installerUri,
            InstallerSizeBytes: installerSize is > 0 ? installerSize : null,
            ChecksumDownloadUri: checksumUri,
            PublishedAtUtc: publishedAtUtc,
            IsPrerelease: isPrerelease);
    }

    private static (Uri? InstallerUri, long? InstallerSize, Uri? ChecksumUri) ExtractValidatedAssets(
        JsonElement assets,
        string expectedInstallerName,
        Func<Uri, bool> downloadValidator)
    {
        Uri? installerUri = null;
        long? installerSize = null;
        Uri? checksumUri = null;

        foreach (JsonElement asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string? assetName = GetString(asset, "name");
            string? downloadUrl = GetString(asset, "browser_download_url");
            if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out Uri? parsedUri) || !downloadValidator(parsedUri))
            {
                continue;
            }

            if (string.Equals(assetName, expectedInstallerName, StringComparison.OrdinalIgnoreCase))
            {
                installerUri = parsedUri;
                installerSize = GetInt64(asset, "size");
            }
            else if (string.Equals(assetName, ChecksumAssetName, StringComparison.OrdinalIgnoreCase))
            {
                checksumUri = parsedUri;
            }
        }

        return (installerUri, installerSize, checksumUri);
    }

    private static string? GetString(JsonElement element, string propertyName)
        => element.TryGetProperty(propertyName, out JsonElement property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static bool GetBoolean(JsonElement element, string propertyName)
        => element.TryGetProperty(propertyName, out JsonElement property) && property.ValueKind == JsonValueKind.True;

    private static long? GetInt64(JsonElement element, string propertyName)
        => element.TryGetProperty(propertyName, out JsonElement property)
           && property.ValueKind == JsonValueKind.Number
           && property.TryGetInt64(out long value)
            ? value
            : null;

    private static DateTimeOffset? GetDateTimeOffset(JsonElement element, string propertyName)
        => element.TryGetProperty(propertyName, out JsonElement property)
           && property.ValueKind == JsonValueKind.String
           && DateTimeOffset.TryParse(
               property.GetString(),
               CultureInfo.InvariantCulture,
               DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
               out DateTimeOffset parsed)
            ? parsed
            : null;
}
