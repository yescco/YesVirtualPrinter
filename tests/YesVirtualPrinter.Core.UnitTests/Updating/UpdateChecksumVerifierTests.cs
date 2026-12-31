using System.Security.Cryptography;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Updating;

namespace YesVirtualPrinter.Core.UnitTests.Updating;

public sealed class UpdateChecksumVerifierTests
{
    private const string InstallerName = "YesVirtualPrinter-1.2.0-win-x64.msi";
    private const string SampleHashUpper = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private const string SampleHashLower = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string OtherHash = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [Theory]
    [InlineData($"{SampleHashLower}  {InstallerName}\n")]
    [InlineData($"{SampleHashUpper} *{InstallerName}\r\n")]
    [InlineData($"{OtherHash}  OtherFile.msi\n{SampleHashLower}  {InstallerName}\n")]
    public void TryParseExpectedSha256_ValidManifest_ReturnsLowercaseHex(string manifest)
    {
        bool ok = UpdateChecksumVerifier.TryParseExpectedSha256(manifest, InstallerName, out string? hex, out string? error);

        ok.ShouldBeTrue();
        error.ShouldBeNull();
        hex.ShouldBe(SampleHashLower);
    }

    [Fact]
    public void TryParseExpectedSha256_DuplicateIdenticalEntry_Succeeds()
    {
        string manifest = $"{SampleHashUpper}  {InstallerName}\n{SampleHashLower}  {InstallerName}\n";

        bool ok = UpdateChecksumVerifier.TryParseExpectedSha256(manifest, InstallerName, out string? hex, out string? error);

        ok.ShouldBeTrue();
        error.ShouldBeNull();
        hex.ShouldBe(SampleHashLower);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \r\n")]
    [InlineData("not-a-valid-line")]
    [InlineData($"{OtherHash}  DifferentInstaller.msi\n")]
    [InlineData($"{SampleHashLower}  sub/{InstallerName}\n")]
    [InlineData($"{SampleHashLower}  ..\\{InstallerName}\n")]
    [InlineData($"{SampleHashLower}  {InstallerName}\n{OtherHash}  {InstallerName}\n")]
    public void TryParseExpectedSha256_InvalidOrMissingOrConflicting_FailsClosed(string manifest)
    {
        bool ok = UpdateChecksumVerifier.TryParseExpectedSha256(manifest, InstallerName, out string? hex, out string? error);

        ok.ShouldBeFalse();
        hex.ShouldBeNull();
        error.ShouldNotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData("../evil.msi")]
    [InlineData(@"sub\evil.msi")]
    [InlineData("C:evil.msi")]
    [InlineData("")]
    public void IsSafePlainFileName_RejectsUnsafeNames(string fileName)
    {
        UpdateChecksumVerifier.IsSafePlainFileName(fileName).ShouldBeFalse();
    }

    [Fact]
    public void VerifyHashMatches_MatchesExactBytesAndRejectsTamperedBytes()
    {
        byte[] content = "valid-installer-bytes"u8.ToArray();
        byte[] actualHash = SHA256.HashData(content);
        string expectedHex = Convert.ToHexString(actualHash);

        UpdateChecksumVerifier.VerifyHashMatches(expectedHex, actualHash).ShouldBeTrue();

        byte[] tamperedHash = SHA256.HashData("tampered-bytes"u8);
        UpdateChecksumVerifier.VerifyHashMatches(expectedHex, tamperedHash).ShouldBeFalse();
        UpdateChecksumVerifier.VerifyHashMatches("short", actualHash).ShouldBeFalse();
    }
}
