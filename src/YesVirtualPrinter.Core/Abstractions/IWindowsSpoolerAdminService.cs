using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Abstractions;

/// <summary>
/// Performs Windows Print Spooler and WPP status checks as well as printer/port registration.
/// </summary>
public interface IWindowsSpoolerAdminService
{
    /// <summary>
    /// Queries registration status and Windows 11 Protected Print Mode state.
    /// </summary>
    /// <param name="printerName">Target Windows printer name.</param>
    /// <param name="port">Configured loopback Raw TCP port.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Current registration status.</returns>
    Task<AdminTaskResult> GetStatusAsync(string printerName, int port, CancellationToken cancellationToken = default);

    /// <summary>
    /// Registers the Standard TCP/IP Raw port (SNMP disabled) and V3 PostScript printer.
    /// </summary>
    /// <param name="printerName">Target Windows printer name.</param>
    /// <param name="port">Target loopback Raw TCP port.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Registration result.</returns>
    Task<AdminTaskResult> RegisterAsync(string printerName, int port, CancellationToken cancellationToken = default);

    /// <summary>
    /// Unregisters the Windows printer and removes its Standard TCP/IP Raw port.
    /// </summary>
    /// <param name="printerName">Target Windows printer name.</param>
    /// <param name="port">Target loopback Raw TCP port.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Unregistration result.</returns>
    Task<AdminTaskResult> UnregisterAsync(string printerName, int port, CancellationToken cancellationToken = default);
}
