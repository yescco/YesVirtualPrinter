namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Registration state of the Windows virtual printer.
/// </summary>
public enum PrinterRegistrationState
{
    /// <summary>
    /// Registration status has not been determined yet.
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// The virtual printer is not currently installed in Windows Print Spooler.
    /// </summary>
    NotRegistered = 1,

    /// <summary>
    /// The virtual printer and Raw TCP port are registered.
    /// </summary>
    Registered = 2,

    /// <summary>
    /// Registration is blocked by Windows 11 Protected Print Mode (WPP).
    /// </summary>
    ProtectedPrintModeBlocked = 3,

    /// <summary>
    /// The user cancelled the UAC elevation prompt.
    /// </summary>
    ElevationCancelled = 4,

    /// <summary>
    /// An unexpected error occurred during status query or registration.
    /// </summary>
    Error = 5,
}
