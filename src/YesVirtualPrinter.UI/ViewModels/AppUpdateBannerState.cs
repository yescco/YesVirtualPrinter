namespace YesVirtualPrinter.UI.ViewModels;

/// <summary>
/// Visual state machine for the non-blocking application update banner.
/// </summary>
public enum AppUpdateBannerState
{
    /// <summary>Banner is collapsed/hidden.</summary>
    Hidden,

    /// <summary>A newer release is available to download.</summary>
    Available,

    /// <summary>The release checksum or MSI installer is currently downloading.</summary>
    Downloading,

    /// <summary>The MSI installer has been downloaded and verified via SHA-256.</summary>
    ReadyToInstall,

    /// <summary>Waiting for active print jobs and handing off to <c>msiexec</c>.</summary>
    Installing,

    /// <summary>Update check, download, verification, or handoff encountered an error.</summary>
    Error,
}
