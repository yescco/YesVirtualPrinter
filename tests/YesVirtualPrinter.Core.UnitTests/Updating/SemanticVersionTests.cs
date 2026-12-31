using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Updating;

namespace YesVirtualPrinter.Core.UnitTests.Updating;

public sealed class SemanticVersionTests
{
    [Theory]
    [InlineData("1.0.0", 1, 0, 0, false, "1.0.0", "v1.0.0")]
    [InlineData("v1.2.3", 1, 2, 3, false, "1.2.3", "v1.2.3")]
    [InlineData(" V2.3.4-rc.1+build.42 ", 2, 3, 4, true, "2.3.4-rc.1", "v2.3.4-rc.1")]
    [InlineData("0.0.1-alpha.1", 0, 0, 1, true, "0.0.1-alpha.1", "v0.0.1-alpha.1")]
    public void TryParse_ValidSemVer_ExtractsComponentsAndNormalizedStrings(
        string raw,
        int major,
        int minor,
        int patch,
        bool isPrerelease,
        string expectedNormalized,
        string expectedDisplayTag)
    {
        bool parsed = SemanticVersion.TryParse(raw, out SemanticVersion? version);

        parsed.ShouldBeTrue();
        version.ShouldNotBeNull();
        version.Major.ShouldBe(major);
        version.Minor.ShouldBe(minor);
        version.Patch.ShouldBe(patch);
        version.IsPrerelease.ShouldBe(isPrerelease);
        version.NormalizedVersion.ShouldBe(expectedNormalized);
        version.DisplayTag.ShouldBe(expectedDisplayTag);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("vv1.0.0")]
    [InlineData("1.0")]
    [InlineData("01.2.3")]
    [InlineData("1.2.3-01")]
    [InlineData("1.2.3-")]
    [InlineData("1.2.3+")]
    [InlineData("latest")]
    public void TryParse_InvalidSemVer_ReturnsFalse(string? raw)
    {
        bool parsed = SemanticVersion.TryParse(raw, out SemanticVersion? version);

        parsed.ShouldBeFalse();
        version.ShouldBeNull();
    }

    [Fact]
    public void CompareTo_FollowsExactSemVer2PrecedenceRules()
    {
        SemanticVersion[] ordered =
        [
            SemanticVersion.Parse("1.0.0-alpha"),
            SemanticVersion.Parse("1.0.0-alpha.1"),
            SemanticVersion.Parse("1.0.0-alpha.beta"),
            SemanticVersion.Parse("1.0.0-beta"),
            SemanticVersion.Parse("1.0.0-beta.2"),
            SemanticVersion.Parse("1.0.0-beta.11"),
            SemanticVersion.Parse("1.0.0-rc.1"),
            SemanticVersion.Parse("1.0.0-rc.9999999999999999999999"),
            SemanticVersion.Parse("1.0.0"),
            SemanticVersion.Parse("1.0.1"),
            SemanticVersion.Parse("1.1.0-alpha.1"),
            SemanticVersion.Parse("1.1.0"),
            SemanticVersion.Parse("2.0.0"),
        ];

        for (int i = 0; i < ordered.Length; i++)
        {
            for (int j = i + 1; j < ordered.Length; j++)
            {
                (ordered[i] < ordered[j]).ShouldBeTrue($"Expected {ordered[i]} < {ordered[j]}");
                (ordered[j] > ordered[i]).ShouldBeTrue($"Expected {ordered[j]} > {ordered[i]}");
            }
        }
    }

    [Fact]
    public void Equality_IgnoresBuildMetadata()
    {
        SemanticVersion left = SemanticVersion.Parse("1.2.3-rc.1+abc");
        SemanticVersion right = SemanticVersion.Parse("1.2.3-rc.1+xyz");

        left.ShouldBe(right);
        (left == right).ShouldBeTrue();
        left.CompareTo(right).ShouldBe(0);
        left.GetHashCode().ShouldBe(right.GetHashCode());
    }
}
