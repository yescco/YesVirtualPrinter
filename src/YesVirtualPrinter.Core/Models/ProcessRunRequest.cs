namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Parameters describing an external process execution request.
/// </summary>
/// <param name="FileName">Executable path or file name.</param>
/// <param name="Arguments">Command-line arguments passed to the process.</param>
/// <param name="Timeout">Maximum allowed execution duration before termination.</param>
/// <param name="UseShellExecute">Whether to start via OS shell (required for <c>runas</c> UAC elevation).</param>
/// <param name="Verb">Optional shell verb such as <c>runas</c>.</param>
/// <param name="EnvironmentVariables">Optional environment variables added to the child process when <paramref name="UseShellExecute"/> is <see langword="false"/>.</param>
public sealed record ProcessRunRequest(
    string FileName,
    IReadOnlyList<string> Arguments,
    TimeSpan Timeout,
    bool UseShellExecute = false,
    string? Verb = null,
    IReadOnlyDictionary<string, string>? EnvironmentVariables = null);
