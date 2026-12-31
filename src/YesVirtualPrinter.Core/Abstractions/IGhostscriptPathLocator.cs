namespace YesVirtualPrinter.Core.Abstractions;

/// <summary>
/// Probes for the Ghostscript command-line executable (<c>gswin64c.exe</c>).
/// </summary>
public interface IGhostscriptPathLocator
{
    /// <summary>
    /// Resolves a valid Ghostscript executable path using <paramref name="configuredPath"/> or standard install locations.
    /// </summary>
    /// <param name="configuredPath">Optional user-configured executable path.</param>
    /// <returns>The resolved executable path, or <see langword="null"/> if not found.</returns>
    string? ResolvePath(string? configuredPath);
}
