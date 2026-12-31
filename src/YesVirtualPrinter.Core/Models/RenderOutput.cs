namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Result produced by an <see cref="Abstractions.IPrintRenderer"/> execution.
/// </summary>
/// <param name="Success">Whether rendering produced output pages successfully.</param>
/// <param name="Pages">Ordered list of rendered PNG pages when successful.</param>
/// <param name="ErrorCode">Optional machine-readable error code on failure.</param>
/// <param name="ErrorMessage">Optional diagnostic error message on failure.</param>
public sealed record RenderOutput(
    bool Success,
    IReadOnlyList<RenderedPage> Pages,
    string? ErrorCode = null,
    string? ErrorMessage = null);
