namespace YesVirtualPrinter.Core.Abstractions;

/// <summary>
/// Requests graceful termination of the hosting desktop application.
/// </summary>
public interface IApplicationShutdownService
{
    /// <summary>
    /// Schedules a graceful shutdown of the application.
    /// </summary>
    void RequestShutdown();
}
