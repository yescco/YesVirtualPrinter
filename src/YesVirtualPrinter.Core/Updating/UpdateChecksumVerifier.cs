using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace YesVirtualPrinter.Core.Updating;

/// <summary>
/// Parses <c>SHA256SUMS.txt</c> manifests and verifies installer digests in constant time.
/// </summary>
public static partial class UpdateChecksumVerifier
{
    private const int ExpectedHexLength = 64;
    private const int ExpectedHashByteLength = 32;

    /// <summary>
    /// Validates that <paramref name="fileName"/> is a plain single-segment filename without traversal or separators.
    /// </summary>
    /// <param name="fileName">Candidate filename.</param>
    /// <returns><see langword="true"/> if safe; otherwise <see langword="false"/>.</returns>
    public static bool IsSafePlainFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        string trimmed = fileName.Trim();
        if (!string.Equals(trimmed, fileName, StringComparison.Ordinal))
        {
            return false;
        }

        if (string.Equals(trimmed, ".", StringComparison.Ordinal)
            || string.Equals(trimmed, "..", StringComparison.Ordinal)
            || trimmed.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        return trimmed.All(static ch => ch is not ('/' or '\\' or ':') && !char.IsControl(ch));
    }

    /// <summary>
    /// Extracts the expected lowercase SHA-256 hex digest for <paramref name="expectedFileName"/> from <c>SHA256SUMS.txt</c>.
    /// </summary>
    /// <param name="content">Text content of <c>SHA256SUMS.txt</c>.</param>
    /// <param name="expectedFileName">Exact target asset filename.</param>
    /// <param name="expectedSha256Hex">Extracted lowercase 64-character SHA-256 hex string on success.</param>
    /// <param name="errorMessage">Diagnostic error message on failure.</param>
    /// <returns><see langword="true"/> when a unique valid digest entry was found; otherwise <see langword="false"/>.</returns>
    public static bool TryParseExpectedSha256(
        string? content,
        string expectedFileName,
        out string? expectedSha256Hex,
        out string? errorMessage)
    {
        expectedSha256Hex = null;
        errorMessage = null;

        if (!IsSafePlainFileName(expectedFileName))
        {
            errorMessage = "目标安装包文件名无效。";
            return false;
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            errorMessage = "SHA256SUMS.txt 内容为空。";
            return false;
        }

        string? matchedHash = null;
        string[] lines = content.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

        foreach (string rawLine in lines)
        {
            if (!TryProcessManifestLine(rawLine, expectedFileName, ref matchedHash, out errorMessage))
            {
                return false;
            }
        }

        if (matchedHash is null)
        {
            errorMessage = $"SHA256SUMS.txt 中未找到 {expectedFileName} 的校验值。";
            return false;
        }

        expectedSha256Hex = matchedHash;
        return true;
    }

    private static bool TryProcessManifestLine(
        string rawLine,
        string expectedFileName,
        ref string? matchedHash,
        out string? errorMessage)
    {
        errorMessage = null;
        string line = rawLine.Trim();
        if (line.Length == 0)
        {
            return true;
        }

        Match match = ChecksumLineRegex().Match(line);
        if (!match.Success)
        {
            errorMessage = "SHA256SUMS.txt 格式无效。";
            return false;
        }

        string fileToken = match.Groups["file"].Value.Trim();
        if (!IsSafePlainFileName(fileToken))
        {
            errorMessage = "SHA256SUMS.txt 包含非法文件路径。";
            return false;
        }

        if (!string.Equals(fileToken, expectedFileName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string candidateHash = match.Groups["hash"].Value.ToLowerInvariant();
        if (matchedHash is not null && !string.Equals(matchedHash, candidateHash, StringComparison.Ordinal))
        {
            errorMessage = "SHA256SUMS.txt 存在冲突的重复校验项。";
            return false;
        }

        matchedHash = candidateHash;
        return true;
    }

    /// <summary>
    /// Compares an expected 64-character SHA-256 hex digest with computed hash bytes in constant time.
    /// </summary>
    /// <param name="expectedHex">Expected SHA-256 hex string.</param>
    /// <param name="actualHashBytes">Computed 32-byte SHA-256 digest.</param>
    /// <returns><see langword="true"/> if both digests match; otherwise <see langword="false"/>.</returns>
    public static bool VerifyHashMatches(string? expectedHex, ReadOnlySpan<byte> actualHashBytes)
    {
        if (string.IsNullOrEmpty(expectedHex)
            || expectedHex.Length != ExpectedHexLength
            || actualHashBytes.Length != ExpectedHashByteLength)
        {
            return false;
        }

        string actualHex = Convert.ToHexStringLower(actualHashBytes);
        byte[] expectedBytes = Encoding.ASCII.GetBytes(expectedHex.ToLowerInvariant());
        byte[] actualBytes = Encoding.ASCII.GetBytes(actualHex);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }

    [GeneratedRegex(@"^(?<hash>[0-9a-fA-F]{64})[ \t]+\*?(?<file>[^\r\n]+)$", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 250)]
    private static partial Regex ChecksumLineRegex();
}
