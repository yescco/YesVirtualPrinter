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
    private const string ExpectedDataDirectoryName = "YesVirtualPrinter";
    private const string SettingsFileName = "settings.json";
    private const string JobsDatabaseFileName = "jobs.db";
    private const string JobsDirectoryName = "jobs";
    private const string UpdatesDirectoryName = "updates";

    private static readonly EnumerationOptions InspectAllEntriesOptions = new()
    {
        AttributesToSkip = FileAttributes.None,
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    private static readonly EnumerationOptions InspectAllDescendantsOptions = new()
    {
        AttributesToSkip = FileAttributes.None,
        IgnoreInaccessible = false,
        RecurseSubdirectories = true,
        ReturnSpecialDirectories = false,
    };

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
        Environment.SpecialFolder.Desktop,
        Environment.SpecialFolder.DesktopDirectory,
        Environment.SpecialFolder.MyDocuments,
        Environment.SpecialFolder.System,
        Environment.SpecialFolder.SystemX86,
        Environment.SpecialFolder.CommonProgramFiles,
        Environment.SpecialFolder.CommonProgramFilesX86,
    ];

    private static readonly Environment.SpecialFolder[] ProtectedSystemRootFolders =
    [
        Environment.SpecialFolder.Windows,
        Environment.SpecialFolder.System,
        Environment.SpecialFolder.SystemX86,
        Environment.SpecialFolder.ProgramFiles,
        Environment.SpecialFolder.ProgramFilesX86,
        Environment.SpecialFolder.CommonProgramFiles,
        Environment.SpecialFolder.CommonProgramFilesX86,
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
        if (!TryNormalizeDeletableDirectory(dataDirectory, out string? normalizedDir) || string.IsNullOrWhiteSpace(normalizedDir))
        {
            return null;
        }

        string settingsPath;
        try
        {
            settingsPath = Path.Combine(normalizedDir, SettingsFileName);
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

        if (IsReparsePoint(settingsPath))
        {
            LogUnsafeDataDirectory(_logger, settingsPath);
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
        if (!TryNormalizeDeletableDirectory(dataDirectory, out string? fullPath) || string.IsNullOrWhiteSpace(fullPath))
        {
            return;
        }

        SqliteConnection.ClearAllPools();

        try
        {
            if (!Directory.Exists(fullPath))
            {
                return;
            }

            if (!IsSafeDataDirectoryLayout(fullPath))
            {
                LogUnsafeDataDirectory(_logger, fullPath);
                return;
            }

            Directory.Delete(fullPath, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogDirectoryDeleteWarning(_logger, fullPath, ex);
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
        if (string.IsNullOrWhiteSpace(trimmed) || IsUncPath(trimmed))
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

        if (IsUncPath(normalized))
        {
            LogUnsafeDataDirectory(_logger, normalized);
            return false;
        }

        string? root = Path.GetPathRoot(normalized);
        if (string.Equals(normalized, root, StringComparison.OrdinalIgnoreCase))
        {
            LogUnsafeDataDirectory(_logger, normalized);
            return false;
        }

        if (IsExactMatchOrAncestorOfProtectedFolder(normalized)
            || IsInsideProtectedSystemSubtree(normalized)
            || HasReparsePointInPathOrAncestors(normalized))
        {
            LogUnsafeDataDirectory(_logger, normalized);
            return false;
        }

        fullPath = normalized;
        return true;
    }

    private static bool IsSafeDataDirectoryLayout(string fullPath)
    {
        var directoryInfo = new DirectoryInfo(fullPath);
        bool hasLayoutMarker = false;

        foreach (FileSystemInfo entry in directoryInfo.EnumerateFileSystemInfos("*", InspectAllEntriesOptions))
        {
            if ((entry.Attributes & FileAttributes.ReparsePoint) != FileAttributes.None)
            {
                return false;
            }

            if (entry is DirectoryInfo subDirectory)
            {
                if (!string.Equals(subDirectory.Name, JobsDirectoryName, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(subDirectory.Name, UpdatesDirectoryName, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                hasLayoutMarker = true;
                if (ContainsReparsePointDescendant(subDirectory))
                {
                    return false;
                }

                continue;
            }

            if (!IsKnownDataFile(entry.Name, out bool isMarkerFile))
            {
                return false;
            }

            if (isMarkerFile)
            {
                hasLayoutMarker = true;
            }
        }

        string leafName = Path.GetFileName(fullPath);
        bool isExpectedLeafName = string.Equals(leafName, ExpectedDataDirectoryName, StringComparison.OrdinalIgnoreCase);
        return isExpectedLeafName || hasLayoutMarker;
    }

    private static bool ContainsReparsePointDescendant(DirectoryInfo directory)
    {
        foreach (FileSystemInfo descendant in directory.EnumerateFileSystemInfos("*", InspectAllDescendantsOptions))
        {
            if ((descendant.Attributes & FileAttributes.ReparsePoint) != FileAttributes.None)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsKnownDataFile(string fileName, out bool isMarkerFile)
    {
        if (string.Equals(fileName, SettingsFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, JobsDatabaseFileName, StringComparison.OrdinalIgnoreCase))
        {
            isMarkerFile = true;
            return true;
        }

        isMarkerFile = false;
        return string.Equals(fileName, "jobs.db-wal", StringComparison.OrdinalIgnoreCase)
               || string.Equals(fileName, "jobs.db-shm", StringComparison.OrdinalIgnoreCase)
               || string.Equals(fileName, "jobs.db-journal", StringComparison.OrdinalIgnoreCase)
               || (fileName.StartsWith("settings.", StringComparison.OrdinalIgnoreCase)
                   && fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                   && fileName.Length > "settings..tmp".Length);
    }

    private static bool IsExactMatchOrAncestorOfProtectedFolder(string normalizedPath)
    {
        foreach (Environment.SpecialFolder specialFolder in ProtectedSpecialFolders)
        {
            string? normalizedProtected = GetNormalizedSpecialFolderPath(specialFolder);
            if (normalizedProtected is not null && IsSameOrAncestorDirectory(normalizedPath, normalizedProtected))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsInsideProtectedSystemSubtree(string normalizedPath)
    {
        foreach (Environment.SpecialFolder specialFolder in ProtectedSystemRootFolders)
        {
            string? normalizedProtected = GetNormalizedSpecialFolderPath(specialFolder);
            if (normalizedProtected is not null && IsSameOrAncestorDirectory(normalizedProtected, normalizedPath))
            {
                return true;
            }
        }

        return false;
    }

    private static string? GetNormalizedSpecialFolderPath(Environment.SpecialFolder specialFolder)
    {
        string protectedPath = Environment.GetFolderPath(specialFolder);
        if (string.IsNullOrWhiteSpace(protectedPath))
        {
            return null;
        }

        return TrimTrailingSeparators(Path.GetFullPath(protectedPath));
    }

    private static bool IsSameOrAncestorDirectory(string candidatePath, string targetPath)
    {
        if (string.Equals(candidatePath, targetPath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string candidateWithSeparator = candidatePath.EndsWith(Path.DirectorySeparatorChar)
            ? candidatePath
            : candidatePath + Path.DirectorySeparatorChar;
        return targetPath.StartsWith(candidateWithSeparator, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUncPath(string path)
        => path.StartsWith(@"\\", StringComparison.Ordinal)
           || path.StartsWith("//", StringComparison.Ordinal);

    private static bool HasReparsePointInPathOrAncestors(string fullPath)
    {
        string? current = fullPath;
        while (!string.IsNullOrWhiteSpace(current))
        {
            if (IsReparsePoint(current))
            {
                return true;
            }

            string? parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            current = TrimTrailingSeparators(parent);
        }

        return false;
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            FileAttributes attributes = File.GetAttributes(path);
            return (attributes & FileAttributes.ReparsePoint) != FileAttributes.None;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return true;
        }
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
