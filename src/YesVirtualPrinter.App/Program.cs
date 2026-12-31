using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Infrastructure.Rendering;
using YesVirtualPrinter.Infrastructure.Windows;
using YesVirtualPrinter.UI.Themes;

namespace YesVirtualPrinter.App;

/// <summary>
/// Process entry point for Yes Virtual Printer.
/// </summary>
public partial class Program
{
    private static readonly JsonSerializerOptions AdminJsonOptions = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Initializes a new instance of the <see cref="Program"/> class.
    /// </summary>
    protected Program()
    {
    }

    /// <summary>
    /// Application main entry point.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    /// <returns>Process exit code.</returns>
    [STAThread]
    public static int Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (HasAdminTaskFlag(args))
        {
            return RunAdminTaskAsync(args).GetAwaiter().GetResult();
        }

        if (args.Length > 0 && string.Equals(args[0], "--render-ps", StringComparison.OrdinalIgnoreCase))
        {
            return BundledGhostscriptRenderExecutor.Execute(args[1..], Console.Error);
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    /// <summary>
    /// Configures the Avalonia application builder.
    /// </summary>
    /// <returns>A configured <see cref="AppBuilder"/>.</returns>
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .UseEmbeddedFonts()
            .LogToTrace();

    internal static async Task<int> RunAdminTaskAsync(
        string[] args,
        IWindowsSpoolerAdminService? spoolerAdminOverride = null)
    {
        ArgumentNullException.ThrowIfNull(args);

        string? actionArg = GetArgValue(args, "--admin-task");
        string? resultFilePath = GetArgValue(args, "--result-file");

        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        if (spoolerAdminOverride is not null)
        {
            services.AddSingleton(spoolerAdminOverride);
        }
        else
        {
            services.AddSingleton<IProcessRunner, ProcessRunner>();
            services.AddSingleton<IWindowsSpoolerAdminService, WindowsSpoolerAdminService>();
        }

        ServiceProvider provider = services.BuildServiceProvider();
        await using (provider.ConfigureAwait(false))
        {
            AdminTaskResult result;
            try
            {
                result = await ExecuteAdminActionAsync(args, actionArg, provider).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                result = new AdminTaskResult(
                    Success: false,
                    ErrorCode: "ADMIN_TASK_EXCEPTION",
                    Message: string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message,
                    RegistrationState: PrinterRegistrationState.Error);
            }

            await WriteAdminResultAsync(result, resultFilePath).ConfigureAwait(false);
            return result.Success ? 0 : 1;
        }
    }

    private static bool HasAdminTaskFlag(string[] args)
        => args.Length > 0 && string.Equals(args[0], "--admin-task", StringComparison.OrdinalIgnoreCase);

    private static async Task<AdminTaskResult> ExecuteAdminActionAsync(
        string[] args,
        string? actionArg,
        IServiceProvider provider)
    {
        IWindowsSpoolerAdminService spoolerAdmin = provider.GetRequiredService<IWindowsSpoolerAdminService>();
        string printerName = GetArgValue(args, "--printer") ?? "Yes Virtual Printer";
        int port = ParsePort(GetArgValue(args, "--port"));

        return actionArg?.ToUpperInvariant() switch
        {
            "REGISTER" => await spoolerAdmin.RegisterAsync(printerName, port).ConfigureAwait(false),
            "UNREGISTER" => await spoolerAdmin.UnregisterAsync(printerName, port).ConfigureAwait(false),
            "STATUS" => await spoolerAdmin.GetStatusAsync(printerName, port).ConfigureAwait(false),
            "CLEANUP-UNINSTALL" => await ExecuteCleanupUninstallAsync(args, spoolerAdmin, provider).ConfigureAwait(false),
            _ => new AdminTaskResult(false, "INVALID_ACTION", $"Unknown admin task '{actionArg}'.", PrinterRegistrationState.Error),
        };
    }

    private static async Task<AdminTaskResult> ExecuteCleanupUninstallAsync(
        string[] args,
        IWindowsSpoolerAdminService spoolerAdmin,
        IServiceProvider provider)
    {
        string? cleanedDataDir = NormalizeDataDirectoryArgument(GetArgValue(args, "--data-dir"));
        if (string.IsNullOrWhiteSpace(cleanedDataDir))
        {
            return new AdminTaskResult(
                false,
                "MISSING_DATA_DIR",
                "Missing required --data-dir for cleanup-uninstall.",
                PrinterRegistrationState.Error);
        }

        var cleanupService = new UninstallCleanupService(
            spoolerAdmin,
            provider.GetRequiredService<ILogger<UninstallCleanupService>>());
        return await cleanupService.ExecuteAsync(cleanedDataDir).ConfigureAwait(false);
    }

    private static async Task WriteAdminResultAsync(AdminTaskResult result, string? resultFilePath)
    {
        string json = JsonSerializer.Serialize(result, AdminJsonOptions);
        if (!string.IsNullOrWhiteSpace(resultFilePath))
        {
            string? dir = Path.GetDirectoryName(resultFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            await File.WriteAllTextAsync(resultFilePath, json).ConfigureAwait(false);
        }

        await Console.Out.WriteLineAsync(json).ConfigureAwait(false);
    }

    private static int ParsePort(string? portArg)
        => int.TryParse(portArg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedPort)
            ? parsedPort
            : 9100;

    private static string? NormalizeDataDirectoryArgument(string? rawDataDir)
    {
        if (string.IsNullOrWhiteSpace(rawDataDir))
        {
            return null;
        }

        string cleaned = rawDataDir.Trim().Trim('"').Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? null : cleaned;
    }

    private static string? GetArgValue(string[] args, string flag)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }
}
