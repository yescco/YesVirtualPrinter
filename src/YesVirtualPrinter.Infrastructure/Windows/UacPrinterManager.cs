using Microsoft.Extensions.Logging;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Commands;
using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Infrastructure.Windows;

/// <summary>
/// Coordinates unprivileged status queries and on-demand UAC <c>--admin-task</c> printer registration.
/// </summary>
public sealed partial class UacPrinterManager : IWindowsPrinterManager
{
    private static readonly TimeSpan ElevationTimeout = TimeSpan.FromSeconds(60);

    private readonly IProcessRunner _processRunner;
    private readonly IWindowsSpoolerAdminService _spoolerAdmin;
    private readonly Func<string> _executablePathProvider;
    private readonly ILogger<UacPrinterManager> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="UacPrinterManager"/> class.
    /// </summary>
    /// <param name="processRunner">Process runner for elevated UAC launches.</param>
    /// <param name="spoolerAdmin">In-process spooler status service.</param>
    /// <param name="executablePathProvider">Delegate returning the current application executable path.</param>
    /// <param name="logger">Logger instance.</param>
    public UacPrinterManager(
        IProcessRunner processRunner,
        IWindowsSpoolerAdminService spoolerAdmin,
        Func<string> executablePathProvider,
        ILogger<UacPrinterManager> logger)
    {
        ArgumentNullException.ThrowIfNull(processRunner);
        ArgumentNullException.ThrowIfNull(spoolerAdmin);
        ArgumentNullException.ThrowIfNull(executablePathProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _processRunner = processRunner;
        _spoolerAdmin = spoolerAdmin;
        _executablePathProvider = executablePathProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task<AdminTaskResult> GetStatusAsync(string printerName, int port, CancellationToken cancellationToken = default)
        => _spoolerAdmin.GetStatusAsync(printerName, port, cancellationToken);

    /// <inheritdoc />
    public Task<AdminTaskResult> RegisterPrinterAsync(string printerName, int port, CancellationToken cancellationToken = default)
        => ExecuteElevatedAsync(AdminTaskAction.Register, printerName, port, cancellationToken);

    /// <inheritdoc />
    public Task<AdminTaskResult> UnregisterPrinterAsync(string printerName, int port, CancellationToken cancellationToken = default)
        => ExecuteElevatedAsync(AdminTaskAction.Unregister, printerName, port, cancellationToken);

    private async Task<AdminTaskResult> ExecuteElevatedAsync(
        AdminTaskAction action,
        string printerName,
        int port,
        CancellationToken cancellationToken)
    {
        AdminTaskCommandBuilder.ValidatePrinterName(printerName);
        string resultFilePath = Path.Combine(Path.GetTempPath(), $"yvp-admin-{Guid.NewGuid():N}.json");

        try
        {
            string executablePath = _executablePathProvider();
            IReadOnlyList<string> args = AdminTaskCommandBuilder.BuildArguments(action, printerName, port, resultFilePath);

            var request = new ProcessRunRequest(
                executablePath,
                args,
                ElevationTimeout,
                UseShellExecute: true,
                Verb: "runas");

            ProcessRunResult runResult = await _processRunner.RunAsync(request, cancellationToken).ConfigureAwait(false);
            string? resultFileContent = File.Exists(resultFilePath)
                ? await File.ReadAllTextAsync(resultFilePath, cancellationToken).ConfigureAwait(false)
                : null;

            return AdminTaskCommandBuilder.ParseResult(runResult, resultFileContent);
        }
        finally
        {
            TryDeleteTempResultFile(resultFilePath);
        }
    }

    private void TryDeleteTempResultFile(string resultFilePath)
    {
        try
        {
            if (File.Exists(resultFilePath))
            {
                File.Delete(resultFilePath);
            }
        }
        catch (IOException ex)
        {
            LogTempFileCleanupFailed(_logger, resultFilePath, ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            LogTempFileCleanupFailed(_logger, resultFilePath, ex);
        }
    }

    [LoggerMessage(EventId = 50, Level = LogLevel.Warning, Message = "Failed to delete temporary admin result file {FilePath}")]
    private static partial void LogTempFileCleanupFailed(ILogger logger, string filePath, Exception exception);
}
