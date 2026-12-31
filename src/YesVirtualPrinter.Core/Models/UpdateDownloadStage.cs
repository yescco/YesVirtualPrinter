namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Stage of an in-progress update download and verification workflow.
/// </summary>
public enum UpdateDownloadStage
{
    /// <summary>Downloading <c>SHA256SUMS.txt</c>.</summary>
    DownloadingChecksum,

    /// <summary>Streaming the MSI installer package.</summary>
    DownloadingInstaller,

    /// <summary>Verifying the SHA-256 digest of the downloaded MSI installer.</summary>
    VerifyingChecksum,
}
