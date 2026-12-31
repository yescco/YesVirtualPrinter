using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Updating;

namespace YesVirtualPrinter.Core.UnitTests.Updating;

public sealed class UpdateUrlPolicyTests
{
    [Theory]
    [InlineData("https://api.github.com/repos/yescco/YesVirtualPrinter/releases/latest", true)]
    [InlineData("https://api.github.com/repos/yescco/YesVirtualPrinter/releases?per_page=20", true)]
    [InlineData("http://api.github.com/repos/yescco/YesVirtualPrinter/releases/latest", false)]
    [InlineData("https://api.github.com/repos/other/YesVirtualPrinter/releases/latest", false)]
    [InlineData("https://api.github.com:8443/repos/yescco/YesVirtualPrinter/releases/latest", false)]
    [InlineData("https://user:pass@api.github.com/repos/yescco/YesVirtualPrinter/releases/latest", false)]
    public void IsAllowedApiUri_EnforcesStrictOfficialHttpsPolicy(string url, bool expected)
    {
        UpdateUrlPolicy.IsAllowedApiUri(new Uri(url)).ShouldBe(expected);
    }

    [Theory]
    [InlineData("https://github.com/yescco/YesVirtualPrinter/releases/download/v1.2.0/YesVirtualPrinter-1.2.0-win-x64.msi", true)]
    [InlineData("https://api.github.com/repos/yescco/YesVirtualPrinter/releases/assets/12345", true)]
    [InlineData("https://github.com/yescco/YesVirtualPrinter/releases/download/v1.2.0/../../other/file.msi", false)]
    [InlineData("https://evil.example.com/yescco/YesVirtualPrinter/releases/download/v1.2.0/file.msi", false)]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset/123", false)]
    [InlineData("http://github.com/yescco/YesVirtualPrinter/releases/download/v1.2.0/file.msi", false)]
    public void IsAllowedInitialDownloadUri_EnforcesOfficialRepoAssets(string url, bool expected)
    {
        UpdateUrlPolicy.IsAllowedInitialDownloadUri(new Uri(url)).ShouldBe(expected);
    }

    [Theory]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset/123?sig=abc", true)]
    [InlineData("https://release-assets.githubusercontent.com/asset/123", true)]
    [InlineData("https://github-releases.githubusercontent.com/asset/123", true)]
    [InlineData("https://github.com/yescco/YesVirtualPrinter/releases/download/v1.2.0/file.msi", true)]
    [InlineData("https://attacker.githubusercontent.com/asset/123", false)]
    [InlineData("http://objects.githubusercontent.com/asset/123", false)]
    public void IsAllowedRedirectDownloadUri_AllowsOnlyTrustedAssetHosts(string url, bool expected)
    {
        UpdateUrlPolicy.IsAllowedRedirectDownloadUri(new Uri(url)).ShouldBe(expected);
    }

    [Theory]
    [InlineData("https://github.com/yescco/YesVirtualPrinter/releases", true)]
    [InlineData("https://github.com/yescco/YesVirtualPrinter/releases/tag/v1.2.0", true)]
    [InlineData("https://github.com/yescco/OtherRepo/releases", false)]
    [InlineData("http://github.com/yescco/YesVirtualPrinter/releases", false)]
    [InlineData("https://github.com/yescco/YesVirtualPrinter/releases/tag/../../evil", false)]
    public void IsAllowedReleasePageUri_AllowsOnlyRepoReleasesPages(string url, bool expected)
    {
        UpdateUrlPolicy.IsAllowedReleasePageUri(new Uri(url)).ShouldBe(expected);
    }
}
