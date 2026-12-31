using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Abstractions;

/// <summary>
/// Executes external OS processes with timeout enforcement and UAC cancellation handling.
/// </summary>
public interface IProcessRunner
{
    /// <summary>
    /// Runs the process described by <paramref name="request"/>.
    /// </summary>
    /// <param name="request">Process execution parameters.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Execution exit code, captured streams, timeout, and elevation status.</returns>
    Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken = default);
}
