namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Elevated administrative action executed via <c>--admin-task</c>.
/// </summary>
public enum AdminTaskAction
{
    /// <summary>
    /// Registers the Windows Standard TCP/IP port and V3 PostScript printer.
    /// </summary>
    Register = 0,

    /// <summary>
    /// Unregisters the Windows printer and its TCP/IP port.
    /// </summary>
    Unregister = 1,

    /// <summary>
    /// Queries registration and Windows Protected Print Mode status.
    /// </summary>
    Status = 2,

    /// <summary>
    /// Cleans up printer registration and local application data during uninstall.
    /// </summary>
    CleanupUninstall = 3,
}
