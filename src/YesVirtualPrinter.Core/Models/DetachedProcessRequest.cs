namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Parameters for launching an unprivileged detached process without waiting for exit.
/// </summary>
/// <param name="FileName">Executable file name or path.</param>
/// <param name="Arguments">Argument list passed directly without shell concatenation.</param>
/// <param name="EnvironmentVariables">Optional environment variables passed to the detached process.</param>
public sealed record DetachedProcessRequest(
    string FileName,
    IReadOnlyList<string> Arguments,
    IReadOnlyDictionary<string, string>? EnvironmentVariables = null);
