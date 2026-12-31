using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Infrastructure.Windows;

/// <summary>
/// Launches unprivileged detached processes without waiting for completion or elevating privileges.
/// </summary>
public sealed partial class WindowsDetachedProcessStarter : IDetachedProcessStarter
{
    private readonly ILogger<WindowsDetachedProcessStarter> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="WindowsDetachedProcessStarter"/> class.
    /// </summary>
    /// <param name="logger">Logger instance.</param>
    public WindowsDetachedProcessStarter(ILogger<WindowsDetachedProcessStarter> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    /// <inheritdoc />
    public bool TryStartDetached(DetachedProcessRequest request, out string? errorMessage)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.FileName))
        {
            errorMessage = "Detached process file name cannot be empty.";
            return false;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = request.FileName,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (string arg in request.Arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        if (request.EnvironmentVariables is not null)
        {
            foreach (KeyValuePair<string, string> entry in request.EnvironmentVariables)
            {
                startInfo.Environment[entry.Key] = entry.Value;
            }
        }

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                errorMessage = "Process.Start returned null.";
                return false;
            }

            errorMessage = null;
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            LogDetachedStartFailed(_logger, request.FileName, ex);
            errorMessage = ex.Message;
            return false;
        }
    }

    [LoggerMessage(EventId = 96, Level = LogLevel.Warning, Message = "Failed to start detached process {FileName}")]
    private static partial void LogDetachedStartFailed(ILogger logger, string fileName, Exception exception);
}
