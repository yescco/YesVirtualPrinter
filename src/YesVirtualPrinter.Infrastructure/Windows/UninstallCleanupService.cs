using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Commands;
using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Infrastructure.Windows;

/// <summary>
/// Performs best-effort Windows printer unregistration and user data cleanup during uninstallation.
/// </summary>
/// <param name="spoolerAdmin">Windows Print Spooler administrative service.</param>
/// <param name="logger">Logger instance.</param>
public sealed partial class UninstallCleanupService(
    IWindowsSpoolerAdminService spoolerAdmin,
    ILogger<UninstallCleanupService> logger)
{
    private const string DefaultPrinterName = "Yes Virtual Printer";
    private const int DefaultListenPort = 9100;

    private static readonly JsonSerializerOptions SettingsJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly Environment.SpecialFolder[] ProtectedSpecialFolders =
    [
        Environment.SpecialFolder.LocalApplicationData,
        Environment.SpecialFolder.ApplicationData,
        Environment.SpecialFolder.CommonApplicationData,
        Environment.SpecialFolder.UserProfile,
        Environment.SpecialFolder.Windows,
        Environment.SpecialFolder.ProgramFiles,
        Environment.SpecialFolder.ProgramFilesX86,
    ];

    private readonly IWindowsSpoolerAdminService _spoolerAdmin =
        spoolerAdmin ?? throw new ArgumentNullException(nameof(spoolerAdmin));

    private readonly ILogger<UninstallCleanupService> _logger =
        logger ?? throw new ArgumentNullException(nameof(logger));

    /// <summary>
    /// Unregisters configured and default virtual printer targets and deletes the application data directory.
    /// </summary>
    /// <param name="dataDirectory">Application data directory path to delete.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An <see cref="AdminTaskResult"/> summarizing cleanup outcome.</returns>
    public async Task<AdminTaskResult> ExecuteAsync(string? dataDirectory, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<(string PrinterName, int Port)> targets = await ResolveCleanupTargetsAsync(dataDirectory, cancellationToken).ConfigureAwait(false);
        await UnregisterTargetsBestEffortAsync(targets, cancellationToken).ConfigureAwait(false);
        DeleteDataDirectorySafely(dataDirectory);

        return new AdminTaskResult(
            Success: true,
            ErrorCode: null,
            Message: "Uninstall cleanup completed.",
            RegistrationState: PrinterRegistrationState.NotRegistered);
    }

    private async Task<IReadOnlyList<(string PrinterName, int Port)>> ResolveCleanupTargetsAsync(
        string? dataDirectory,
        CancellationToken cancellationToken)
    {
        var targets = new List<(string PrinterName, int Port)>();

        if (!string.IsNullOrWhiteSpace(dataDirectory))
        {
            AppSettings? loaded = await TryLoadSettingsAsync(dataDirectory, cancellationToken).ConfigureAwait(false);
            if (loaded is not null)
            {
                string customPrinterName = IsValidPrinterName(loaded.PrinterName) ? loaded.PrinterName : DefaultPrinterName;
                int customPort = loaded.ListenPort is >= 1 and <= 65535 ? loaded.ListenPort : DefaultListenPort;
                AddUniqueTarget(targets, customPrinterName, customPort);
            }
        }

        AddUniqueTarget(targets, DefaultPrinterName, DefaultListenPort);
        return targets;
    }

    private async Task<AppSettings?> TryLoadSettingsAsync(string dataDirectory, CancellationToken cancellationToken)
    {
        string settingsPath;
        try
        {
            string normalizedDir = dataDirectory.Trim().Trim('"');
            settingsPath = Path.Combine(normalizedDir, "settings.json");
            if (!File.Exists(settingsPath))
            {
                return null;
            }
        }
        catch (ArgumentException ex)
        {
            LogSettingsReadWarning(_logger, dataDirectory, ex);
            return null;
        }

        try
        {
            var stream = new FileStream(
                settingsPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                bufferSize: 4096,
                useAsync: true);
            await using (stream.ConfigureAwait(false))
            {
                return await JsonSerializer
                    .DeserializeAsync<AppSettings>(stream, SettingsJsonOptions, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            LogSettingsReadWarning(_logger, settingsPath, ex);
            return null;
        }
    }

    private async Task UnregisterTargetsBestEffortAsync(
        IReadOnlyList<(string PrinterName, int Port)> targets,
        CancellationToken cancellationToken)
    {
        foreach ((string printerName, int port) in targets)
        {
            try
            {
                AdminTaskResult result = await _spoolerAdmin.UnregisterAsync(printerName, port, cancellationToken).ConfigureAwait(false);
                if (!result.Success)
                {
                    LogUnregisterReturnedFailure(_logger, printerName, port, result.Message);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException)
            {
                LogUnregisterException(_logger, printerName, port, ex);
            }
        }
    }

    private void DeleteDataDirectorySafely(string? dataDirectory)
    {
        if (!TryNormalizeDeletableDirectory(dataDirectory, out string? fullPath))
        {
            return;
        }

        SqliteConnection.ClearAllPools();

        try
        {
            if (Directory.Exists(fullPath))
            {
                Directory.Delete(fullPath, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogDirectoryDeleteWarning(_logger, fullPath!, ex);
        }
    }

    private bool TryNormalizeDeletableDirectory(string? dataDirectory, out string? fullPath)
    {
        fullPath = null;
        if (string.IsNullOrWhiteSpace(dataDirectory))
        {
            LogUnsafeDataDirectory(_logger, dataDirectory ?? string.Empty);
            return false;
        }

        string trimmed = dataDirectory.Trim().Trim('"').Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            LogUnsafeDataDirectory(_logger, dataDirectory);
            return false;
        }

        string normalized;
        try
        {
            normalized = TrimTrailingSeparators(Path.GetFullPath(trimmed));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            LogUnsafeDataDirectory(_logger, dataDirectory);
            LogDirectoryDeleteWarning(_logger, dataDirectory, ex);
            return false;
        }

        string? root = Path.GetPathRoot(normalized);
        if (string.Equals(normalized, root, StringComparison.OrdinalIgnoreCase))
        {
            LogUnsafeDataDirectory(_logger, normalized);
            return false;
        }

        foreach (Environment.SpecialFolder specialFolder in ProtectedSpecialFolders)
        {
            string protectedPath = Environment.GetFolderPath(specialFolder);
            if (string.IsNullOrWhiteSpace(protectedPath))
            {
                continue;
            }

            string normalizedProtected = TrimTrailingSeparators(Path.GetFullPath(protectedPath));
            if (string.Equals(normalized, normalizedProtected, StringComparison.OrdinalIgnoreCase))
            {
                LogUnsafeDataDirectory(_logger, normalized);
                return false;
            }
        }

        fullPath = normalized;
        return true;
    }

    private static string TrimTrailingSeparators(string path)
    {
        string current = path;
        while (true)
        {
            string next = Path.TrimEndingDirectorySeparator(current);
            if (string.Equals(next, current, StringComparison.Ordinal))
            {
                return current;
            }

            current = next;
        }
    }

    private static void AddUniqueTarget(List<(string PrinterName, int Port)> targets, string printerName, int port)
    {
        bool exists = targets.Exists(t =>
            string.Equals(t.PrinterName, printerName, StringComparison.OrdinalIgnoreCase) && t.Port == port);
        if (!exists)
        {
            targets.Add((printerName, port));
        }
    }

    private static bool IsValidPrinterName(string? printerName)
    {
        if (string.IsNullOrWhiteSpace(printerName))
        {
            return false;
        }

        try
        {
            AdminTaskCommandBuilder.ValidatePrinterName(printerName);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    [LoggerMessage(EventId = 60, Level = LogLevel.Warning, Message = "Failed to read settings file during uninstall cleanup at {Path}")]
    private static partial void LogSettingsReadWarning(ILogger logger, string path, Exception exception);

    [LoggerMessage(EventId = 61, Level = LogLevel.Warning, Message = "Best-effort printer unregistration failed for '{PrinterName}' on port {Port}: {Reason}")]
    private static partial void LogUnregisterReturnedFailure(ILogger logger, string printerName, int port, string reason);

    [LoggerMessage(EventId = 62, Level = LogLevel.Warning, Message = "Best-effort printer unregistration threw for '{PrinterName}' on port {Port}")]
    private static partial void LogUnregisterException(ILogger logger, string printerName, int port, Exception exception);

    [LoggerMessage(EventId = 63, Level = LogLevel.Warning, Message = "Refusing to delete unsafe or empty uninstall data directory '{Path}'")]
    private static partial void LogUnsafeDataDirectory(ILogger logger, string path);

    [LoggerMessage(EventId = 64, Level = LogLevel.Warning, Message = "Failed to delete uninstall data directory '{Path}'")]
    private static partial void LogDirectoryDeleteWarning(ILogger logger, string path, Exception exception);
}
