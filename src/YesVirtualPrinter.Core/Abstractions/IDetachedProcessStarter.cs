using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Abstractions;

/// <summary>
/// Starts an unprivileged detached OS process without waiting for completion.
/// </summary>
public interface IDetachedProcessStarter
{
    /// <summary>
    /// Attempts to start <paramref name="request"/> detached from the current process lifetime.
    /// </summary>
    /// <param name="request">Process launch parameters.</param>
    /// <param name="errorMessage">Diagnostic error message when launch fails.</param>
    /// <returns><see langword="true"/> if started successfully; otherwise <see langword="false"/>.</returns>
    bool TryStartDetached(DetachedProcessRequest request, out string? errorMessage);
}
