namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Persisted application configuration settings.
/// </summary>
public sealed record AppSettings
{
    /// <summary>
    /// Gets the loopback Raw TCP listen port (1..65535).
    /// </summary>
    public int ListenPort { get; init; } = 9100;

    /// <summary>
    /// Gets the idle framing timeout in milliseconds (50..30000).
    /// </summary>
    public int IdleFrameTimeoutMs { get; init; } = 500;

    /// <summary>
    /// Gets the maximum allowed raw payload size in bytes (default 100 MB).
    /// </summary>
    public long MaxPayloadBytes { get; init; } = 104_857_600;

    /// <summary>
    /// Gets the maximum number of historical jobs retained in FIFO order.
    /// </summary>
    public int MaxHistoryJobs { get; init; } = 100;

    /// <summary>
    /// Gets the Windows printer registration display name.
    /// </summary>
    public string PrinterName { get; init; } = "Yes Virtual Printer";

    /// <summary>
    /// Gets the optional user-configured Ghostscript executable path.
    /// </summary>
    public string? GhostscriptPath { get; init; }

    /// <summary>
    /// Gets the base URL of the Labelary ZPL rendering service.
    /// </summary>
    public string LabelaryBaseUrl { get; init; } = "https://api.labelary.com";

    /// <summary>
    /// Gets the default rendering DPI for PostScript jobs.
    /// </summary>
    public int DefaultPostScriptDpi { get; init; } = 150;

    /// <summary>
    /// Gets the default print density in dots-per-millimeter for ZPL jobs.
    /// </summary>
    public int DefaultZplDpmm { get; init; } = 8;

    /// <summary>
    /// Gets the default paper width in millimeters for ESC/POS receipts.
    /// </summary>
    public int DefaultEscPosPaperWidthMm { get; init; } = 80;

    /// <summary>
    /// Gets the default text encoding name for receipt/text rendering.
    /// </summary>
    public string DefaultTextEncodingName { get; init; } = "GB18030";

    /// <summary>
    /// Gets the timeout applied to out-of-process Ghostscript invocations.
    /// </summary>
    public TimeSpan PostScriptTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets the per-page HTTP timeout applied to Labelary API requests.
    /// </summary>
    public TimeSpan LabelaryPageTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Gets a value indicating whether the application silently checks for updates on startup.
    /// </summary>
    public bool AutoCheckForUpdates { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether prerelease versions are included when checking for updates.
    /// </summary>
    public bool IncludePrereleases { get; init; }

    /// <summary>
    /// Gets the normalized semantic version string skipped by the user for automatic update prompts.
    /// </summary>
    public string? SkippedUpdateVersion { get; init; }
}
