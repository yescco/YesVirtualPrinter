namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Outcome status of an application update check.
/// </summary>
public enum UpdateCheckStatus
{
    /// <summary>No newer eligible release was found.</summary>
    UpToDate,

    /// <summary>A newer eligible release with required assets was found.</summary>
    UpdateAvailable,

    /// <summary>A newer release exists but was skipped by user preference.</summary>
    Skipped,

    /// <summary>The update check failed or returned incomplete assets.</summary>
    Failed,
}
