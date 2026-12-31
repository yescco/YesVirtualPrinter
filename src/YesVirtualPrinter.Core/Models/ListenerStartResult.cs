namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Outcome of starting the loopback Raw TCP print listener.
/// </summary>
/// <param name="Success">Whether the listener bound and started accepting connections.</param>
/// <param name="ErrorCode">Optional machine-readable error code (e.g., <c>PORT_IN_USE</c>).</param>
/// <param name="ErrorMessage">Optional diagnostic message on startup failure.</param>
/// <param name="BoundPort">Actual bound TCP port when listening.</param>
public sealed record ListenerStartResult(
    bool Success,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    int BoundPort = 0);
