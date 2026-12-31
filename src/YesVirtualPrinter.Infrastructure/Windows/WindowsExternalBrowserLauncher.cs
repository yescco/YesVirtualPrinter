using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Updating;

namespace YesVirtualPrinter.Infrastructure.Windows;

/// <summary>
/// Opens official GitHub Releases pages in the default browser after URL allowlist validation.
/// </summary>
public sealed partial class WindowsExternalBrowserLauncher : IExternalBrowserLauncher
{
    private readonly ILogger<WindowsExternalBrowserLauncher> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="WindowsExternalBrowserLauncher"/> class.
    /// </summary>
    /// <param name="logger">Logger instance.</param>
    public WindowsExternalBrowserLauncher(ILogger<WindowsExternalBrowserLauncher> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    /// <inheritdoc />
    public bool TryOpenReleasePage(Uri uri)
    {
        if (!UpdateUrlPolicy.IsAllowedReleasePageUri(uri))
        {
            LogBlockedBrowserUri(_logger, uri?.ToString() ?? string.Empty);
            return false;
        }

        try
        {
            var startInfo = new ProcessStartInfo(uri.AbsoluteUri)
            {
                UseShellExecute = true,
            };
            using Process? started = Process.Start(startInfo);
            return started is not null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            LogBrowserOpenFailed(_logger, uri, ex);
            return false;
        }
    }

    [LoggerMessage(EventId = 97, Level = LogLevel.Warning, Message = "Blocked external browser launch for disallowed URI {Uri}")]
    private static partial void LogBlockedBrowserUri(ILogger logger, string uri);

    [LoggerMessage(EventId = 98, Level = LogLevel.Warning, Message = "Failed to open release page {Uri} in default browser")]
    private static partial void LogBrowserOpenFailed(ILogger logger, Uri uri, Exception exception);
}
