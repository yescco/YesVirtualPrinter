using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Abstractions;

/// <summary>
/// UI-facing coordinator for querying, registering, and unregistering the Windows virtual printer.
/// </summary>
public interface IWindowsPrinterManager
{
    /// <summary>
    /// Queries current printer registration status without requiring UAC elevation.
    /// </summary>
    /// <param name="printerName">Target Windows printer name.</param>
    /// <param name="port">Configured loopback Raw TCP port.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Status result.</returns>
    Task<AdminTaskResult> GetStatusAsync(string printerName, int port, CancellationToken cancellationToken = default);

    /// <summary>
    /// Elevates via UAC on demand to register the Windows virtual printer.
    /// </summary>
    /// <param name="printerName">Target Windows printer name.</param>
    /// <param name="port">Configured loopback Raw TCP port.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Registration result.</returns>
    Task<AdminTaskResult> RegisterPrinterAsync(string printerName, int port, CancellationToken cancellationToken = default);

    /// <summary>
    /// Elevates via UAC on demand to unregister the Windows virtual printer.
    /// </summary>
    /// <param name="printerName">Target Windows printer name.</param>
    /// <param name="port">Configured loopback Raw TCP port.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Unregistration result.</returns>
    Task<AdminTaskResult> UnregisterPrinterAsync(string printerName, int port, CancellationToken cancellationToken = default);
}
