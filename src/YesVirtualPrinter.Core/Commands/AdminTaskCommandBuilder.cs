using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Commands;

/// <summary>
/// Validates Windows printer names and builds/parses <c>--admin-task</c> CLI arguments and results.
/// </summary>
public static class AdminTaskCommandBuilder
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Validates a Windows printer display name against unsafe or empty values.
    /// </summary>
    /// <param name="printerName">Printer name to validate.</param>
    /// <exception cref="ArgumentException">Thrown when the printer name is blank or contains disallowed characters.</exception>
    public static void ValidatePrinterName(string printerName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(printerName);

        if (printerName.Any(static ch =>
                char.IsControl(ch)
                || ch is '\\' or '/' or '"'
                    or '\u2018' or '\u2019' or '\u201A' or '\u201B'
                    or '\u201C' or '\u201D' or '\u201E' or '\u201F'))
        {
            throw new ArgumentException("Printer name contains invalid control or path/quote characters.", nameof(printerName));
        }
    }

    /// <summary>
    /// Computes the canonical Standard TCP/IP port name for the given loopback port.
    /// </summary>
    /// <param name="port">Loopback TCP port number.</param>
    /// <returns>Port name in the form <c>YVP_127.0.0.1_{port}</c>.</returns>
    public static string GetPortName(int port)
    {
        ValidatePort(port);
        return string.Create(CultureInfo.InvariantCulture, $"YVP_127.0.0.1_{port}");
    }

    /// <summary>
    /// Builds CLI arguments for <c>--admin-task</c> execution.
    /// </summary>
    /// <param name="action">Administrative action to run.</param>
    /// <param name="printerName">Validated printer name.</param>
    /// <param name="port">Loopback TCP port.</param>
    /// <param name="resultFilePath">Optional result JSON output file path for elevated <c>UseShellExecute</c> IPC.</param>
    /// <returns>Command-line arguments.</returns>
    public static IReadOnlyList<string> BuildArguments(
        AdminTaskAction action,
        string printerName,
        int port,
        string? resultFilePath = null)
    {
        ValidatePrinterName(printerName);
        ValidatePort(port);

        string actionToken = action switch
        {
            AdminTaskAction.Register => "register",
            AdminTaskAction.Unregister => "unregister",
            AdminTaskAction.Status => "status",
            AdminTaskAction.CleanupUninstall => "cleanup-uninstall",
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unsupported admin task action."),
        };

        string portToken = port.ToString(CultureInfo.InvariantCulture);

        if (string.IsNullOrWhiteSpace(resultFilePath))
        {
            return ["--admin-task", actionToken, "--printer", printerName, "--port", portToken];
        }

        return ["--admin-task", actionToken, "--printer", printerName, "--port", portToken, "--result-file", resultFilePath];
    }

    /// <summary>
    /// Builds CLI arguments for <c>--admin-task cleanup-uninstall</c> execution.
    /// </summary>
    /// <param name="dataDirectory">Application data directory to clean up during uninstall.</param>
    /// <param name="resultFilePath">Optional result JSON output file path for elevated IPC.</param>
    /// <returns>Command-line arguments.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="dataDirectory"/> is null, whitespace, or empty after trimming quotes.</exception>
    public static IReadOnlyList<string> BuildCleanupUninstallArguments(
        string dataDirectory,
        string? resultFilePath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);

        string normalizedDataDir = NormalizeDataDirectory(dataDirectory);

        if (string.IsNullOrWhiteSpace(resultFilePath))
        {
            return ["--admin-task", "cleanup-uninstall", "--data-dir", normalizedDataDir];
        }

        return ["--admin-task", "cleanup-uninstall", "--data-dir", normalizedDataDir, "--result-file", resultFilePath];
    }

    private static string NormalizeDataDirectory(string dataDirectory)
    {
        string trimmed = dataDirectory.Trim().Trim('"').Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new ArgumentException("Data directory cannot be empty or whitespace.", nameof(dataDirectory));
        }

        string normalized = Path.TrimEndingDirectorySeparator(trimmed);
        while (true)
        {
            string next = Path.TrimEndingDirectorySeparator(normalized);
            if (string.Equals(next, normalized, StringComparison.Ordinal))
            {
                return normalized;
            }

            normalized = next;
        }
    }

    /// <summary>
    /// Parses an <see cref="AdminTaskResult"/> from process execution results and optional IPC result file content.
    /// </summary>
    /// <param name="result">Process run result.</param>
    /// <param name="resultFileContent">Optional JSON content read from the <c>--result-file</c> path.</param>
    /// <returns>Parsed <see cref="AdminTaskResult"/>.</returns>
    public static AdminTaskResult ParseResult(ProcessRunResult result, string? resultFileContent = null)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.IsElevationCancelled)
        {
            return new AdminTaskResult(
                Success: false,
                ErrorCode: "ELEVATION_CANCELLED",
                Message: string.IsNullOrWhiteSpace(result.LaunchError) ? "用户取消了管理员权限授权。" : result.LaunchError,
                RegistrationState: PrinterRegistrationState.ElevationCancelled);
        }

        string? jsonSource = !string.IsNullOrWhiteSpace(resultFileContent)
            ? resultFileContent
            : result.StandardOutput;

        if (!string.IsNullOrWhiteSpace(jsonSource))
        {
            AdminTaskResult? parsed = TryDeserializeResult(jsonSource);
            if (parsed is not null)
            {
                if (string.Equals(parsed.ErrorCode, "WPP_ENABLED", StringComparison.OrdinalIgnoreCase)
                    && parsed.RegistrationState != PrinterRegistrationState.ProtectedPrintModeBlocked)
                {
                    return parsed with { RegistrationState = PrinterRegistrationState.ProtectedPrintModeBlocked };
                }

                return parsed;
            }
        }

        if (result.TimedOut)
        {
            return new AdminTaskResult(
                Success: false,
                ErrorCode: "ADMIN_TASK_TIMEOUT",
                Message: "管理员操作执行超时。",
                RegistrationState: PrinterRegistrationState.Error);
        }

        return new AdminTaskResult(
            Success: false,
            ErrorCode: "ADMIN_TASK_FAILED",
            Message: ResolveDiagnosticMessage(result),
            RegistrationState: PrinterRegistrationState.Error);
    }

    private static string ResolveDiagnosticMessage(ProcessRunResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.StandardError))
        {
            return result.StandardError;
        }

        if (!string.IsNullOrWhiteSpace(result.LaunchError))
        {
            return result.LaunchError;
        }

        return string.Create(CultureInfo.InvariantCulture, $"管理员命令执行失败（退出码 {result.ExitCode}）。");
    }

    private static void ValidatePort(int port)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
    }

    private static AdminTaskResult? TryDeserializeResult(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<AdminTaskResult>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
