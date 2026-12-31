using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Updating;

namespace YesVirtualPrinter.Core.UnitTests.Updating;

public sealed class GitHubReleaseParserTests
{
    [Fact]
    public void ParseReleaseResponse_StableChannel_IgnoresDraftAndPrereleaseAndSelectsHighestComplete()
    {
        const string json = """
            [
              {
                "tag_name": "v2.0.0-alpha.1",
                "name": "Alpha",
                "draft": false,
                "prerelease": true,
                "html_url": "https://github.com/yescco/YesVirtualPrinter/releases/tag/v2.0.0-alpha.1",
                "body": "- preview feature",
                "assets": [
                  { "name": "YesVirtualPrinter-2.0.0-alpha.1-win-x64.msi", "size": 1000, "browser_download_url": "https://github.com/yescco/YesVirtualPrinter/releases/download/v2.0.0-alpha.1/YesVirtualPrinter-2.0.0-alpha.1-win-x64.msi" },
                  { "name": "SHA256SUMS.txt", "size": 90, "browser_download_url": "https://github.com/yescco/YesVirtualPrinter/releases/download/v2.0.0-alpha.1/SHA256SUMS.txt" }
                ]
              },
              {
                "tag_name": "v1.5.0",
                "name": "Draft Release",
                "draft": true,
                "prerelease": false,
                "html_url": "https://github.com/yescco/YesVirtualPrinter/releases/tag/v1.5.0",
                "assets": [
                  { "name": "YesVirtualPrinter-1.5.0-win-x64.msi", "size": 1000, "browser_download_url": "https://github.com/yescco/YesVirtualPrinter/releases/download/v1.5.0/YesVirtualPrinter-1.5.0-win-x64.msi" },
                  { "name": "SHA256SUMS.txt", "size": 90, "browser_download_url": "https://github.com/yescco/YesVirtualPrinter/releases/download/v1.5.0/SHA256SUMS.txt" }
                ]
              },
              {
                "tag_name": "v1.2.0",
                "name": "Yes Virtual Printer v1.2.0",
                "draft": false,
                "prerelease": false,
                "published_at": "2026-12-30T10:00:00Z",
                "html_url": "https://github.com/yescco/YesVirtualPrinter/releases/tag/v1.2.0",
                "body": "## Changes\r\n- Added **in-app update** with `SHA-256`\r\n* Details: [notes](https://example.com)",
                "assets": [
                  { "name": "YesVirtualPrinter-1.2.0-win-x64.msi", "size": 52428800, "browser_download_url": "https://github.com/yescco/YesVirtualPrinter/releases/download/v1.2.0/YesVirtualPrinter-1.2.0-win-x64.msi" },
                  { "name": "SHA256SUMS.txt", "size": 102, "browser_download_url": "https://github.com/yescco/YesVirtualPrinter/releases/download/v1.2.0/SHA256SUMS.txt" }
                ]
              }
            ]
            """;

        GitHubReleaseParseResult result = GitHubReleaseParser.ParseReleaseResponse(
            json,
            isReleaseList: true,
            SemanticVersion.Parse("1.0.0"),
            includePrereleases: false);

        result.ErrorCode.ShouldBeNull();
        result.BestUpdate.ShouldNotBeNull();
        result.BestUpdate.Version.NormalizedVersion.ShouldBe("1.2.0");
        result.BestUpdate.InstallerFileName.ShouldBe("YesVirtualPrinter-1.2.0-win-x64.msi");
        result.BestUpdate.InstallerSizeBytes.ShouldBe(52_428_800);
        result.BestUpdate.ReleaseNotes.ShouldContain("Changes");
        result.BestUpdate.ReleaseNotes.ShouldContain("• Added in-app update with SHA-256");
        result.BestUpdate.ReleaseNotes.ShouldContain("• Details: notes");
    }

    [Fact]
    public void ParseReleaseResponse_PrereleaseCurrentVersion_TracksNewerPrereleaseAndMatchingStable()
    {
        const string json = """
            [
              {
                "tag_name": "v1.0.0-rc.2",
                "draft": false,
                "prerelease": true,
                "html_url": "https://github.com/yescco/YesVirtualPrinter/releases/tag/v1.0.0-rc.2",
                "assets": [
                  { "name": "YesVirtualPrinter-1.0.0-rc.2-win-x64.msi", "size": 100, "browser_download_url": "https://github.com/yescco/YesVirtualPrinter/releases/download/v1.0.0-rc.2/YesVirtualPrinter-1.0.0-rc.2-win-x64.msi" },
                  { "name": "SHA256SUMS.txt", "size": 90, "browser_download_url": "https://github.com/yescco/YesVirtualPrinter/releases/download/v1.0.0-rc.2/SHA256SUMS.txt" }
                ]
              },
              {
                "tag_name": "v1.0.0",
                "draft": false,
                "prerelease": false,
                "html_url": "https://github.com/yescco/YesVirtualPrinter/releases/tag/v1.0.0",
                "assets": [
                  { "name": "YesVirtualPrinter-1.0.0-win-x64.msi", "size": 100, "browser_download_url": "https://github.com/yescco/YesVirtualPrinter/releases/download/v1.0.0/YesVirtualPrinter-1.0.0-win-x64.msi" },
                  { "name": "SHA256SUMS.txt", "size": 90, "browser_download_url": "https://github.com/yescco/YesVirtualPrinter/releases/download/v1.0.0/SHA256SUMS.txt" }
                ]
              }
            ]
            """;

        GitHubReleaseParseResult result = GitHubReleaseParser.ParseReleaseResponse(
            json,
            isReleaseList: true,
            SemanticVersion.Parse("1.0.0-rc.1"),
            includePrereleases: false);

        result.ErrorCode.ShouldBeNull();
        result.BestUpdate.ShouldNotBeNull();
        result.BestUpdate.Version.NormalizedVersion.ShouldBe("1.0.0");
        result.BestUpdate.IsPrerelease.ShouldBeFalse();
    }

    [Fact]
    public void ParseReleaseResponse_NewerReleaseMissingChecksumOrUntrustedUrl_ReportsIncompleteTag()
    {
        const string json = """
            {
              "tag_name": "v1.3.0",
              "draft": false,
              "prerelease": false,
              "html_url": "https://github.com/yescco/YesVirtualPrinter/releases/tag/v1.3.0",
              "assets": [
                { "name": "YesVirtualPrinter-1.3.0-win-x64.msi", "size": 100, "browser_download_url": "https://github.com/yescco/YesVirtualPrinter/releases/download/v1.3.0/YesVirtualPrinter-1.3.0-win-x64.msi" },
                { "name": "SHA256SUMS.txt", "size": 90, "browser_download_url": "https://evil.example.com/SHA256SUMS.txt" }
              ]
            }
            """;

        GitHubReleaseParseResult result = GitHubReleaseParser.ParseReleaseResponse(
            json,
            isReleaseList: false,
            SemanticVersion.Parse("1.0.0"),
            includePrereleases: false);

        result.BestUpdate.ShouldBeNull();
        result.ErrorCode.ShouldBeNull();
        result.IncompleteNewerVersionTag.ShouldBe("v1.3.0");
    }

    [Fact]
    public void ParseReleaseResponse_InvalidJson_ReturnsErrorCode()
    {
        GitHubReleaseParseResult result = GitHubReleaseParser.ParseReleaseResponse(
            "{ invalid-json",
            isReleaseList: false,
            SemanticVersion.Parse("1.0.0"),
            includePrereleases: false);

        result.BestUpdate.ShouldBeNull();
        result.ErrorCode.ShouldBe("UPDATE_INVALID_RESPONSE");
    }
}
