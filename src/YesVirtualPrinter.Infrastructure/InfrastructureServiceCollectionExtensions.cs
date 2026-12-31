using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Rendering.Cpcl;
using YesVirtualPrinter.Core.Rendering.EscPos;
using YesVirtualPrinter.Core.Rendering.PlainText;
using YesVirtualPrinter.Infrastructure.Network;
using YesVirtualPrinter.Infrastructure.Pipeline;
using YesVirtualPrinter.Infrastructure.Rendering;
using YesVirtualPrinter.Infrastructure.Storage;
using YesVirtualPrinter.Infrastructure.Updating;
using YesVirtualPrinter.Infrastructure.Windows;

namespace YesVirtualPrinter.Infrastructure;

/// <summary>
/// Dependency injection registration extensions for <c>YesVirtualPrinter.Infrastructure</c>.
/// </summary>
public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>
    /// Resolves the host <c>YesVirtualPrinter.App.exe</c> path for out-of-process subcommands and UAC elevation.
    /// </summary>
    /// <returns>The resolved executable file path.</returns>
    /// <exception cref="InvalidOperationException">Thrown when no current process executable path can be determined.</exception>
    public static string ResolveDefaultExecutablePath()
    {
        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath)
            && File.Exists(processPath)
            && string.Equals(Path.GetFileName(processPath), "YesVirtualPrinter.App.exe", StringComparison.OrdinalIgnoreCase))
        {
            return processPath;
        }

        string appExeBesideBase = Path.Combine(AppContext.BaseDirectory, "YesVirtualPrinter.App.exe");
        if (File.Exists(appExeBesideBase))
        {
            return appExeBesideBase;
        }

        return processPath
            ?? throw new InvalidOperationException("Unable to determine current executable path.");
    }

    /// <summary>
    /// Registers infrastructure services, storage, renderers, TCP listener, and Windows printer management.
    /// </summary>
    /// <param name="services">Target service collection.</param>
    /// <param name="dataDirectory">Root persistence directory for SQLite, jobs, and settings.</param>
    /// <param name="executablePathProvider">Optional delegate returning the current host executable path for UAC elevation and bundled Ghostscript rendering.</param>
    /// <returns>The updated <see cref="IServiceCollection"/>.</returns>
    public static IServiceCollection AddYesVirtualPrinterInfrastructure(
        this IServiceCollection services,
        string dataDirectory,
        Func<string>? executablePathProvider = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);

        Func<string> resolvedExeProvider = executablePathProvider ?? ResolveDefaultExecutablePath;

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<HttpClient>(static _ => new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
        }));

        services.AddSingleton<ISettingsStore>(_ => new JsonSettingsStore(dataDirectory));
        services.AddSingleton<IJobRepository>(sp => new SqliteJobRepository(
            dataDirectory,
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<SqliteJobRepository>>()));

        services.AddSingleton<IGhostscriptPathLocator, GhostscriptPathLocator>();
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<IWindowsSpoolerAdminService, WindowsSpoolerAdminService>();
        services.AddSingleton<UninstallCleanupService>();
        services.AddSingleton<IWindowsPrinterManager>(sp => new UacPrinterManager(
            sp.GetRequiredService<IProcessRunner>(),
            sp.GetRequiredService<IWindowsSpoolerAdminService>(),
            resolvedExeProvider,
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<UacPrinterManager>>()));

        services.AddSingleton<IPrintRenderer>(sp => new PostScriptGhostscriptRenderer(
            sp.GetRequiredService<IGhostscriptPathLocator>(),
            sp.GetRequiredService<IProcessRunner>(),
            sp.GetRequiredService<ISettingsStore>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<PostScriptGhostscriptRenderer>>(),
            resolvedExeProvider));
        services.AddSingleton<IPrintRenderer, ZplLabelaryRenderer>();
        services.AddSingleton<IPrintRenderer, EscPosSkiaRenderer>();
        services.AddSingleton<IPrintRenderer, CpclSkiaRenderer>();
        services.AddSingleton<IPrintRenderer, PlainTextSkiaRenderer>();

        services.AddSingleton<IPrintJobPipeline, PrintJobPipeline>();
        services.AddSingleton<IRawTcpPrintListener, RawTcpPrintListener>();

        services.TryAddSingleton<IAppVersionProvider>(static _ => new AssemblyAppVersionProvider());
        services.TryAddSingleton<IDetachedProcessStarter, WindowsDetachedProcessStarter>();
        services.TryAddSingleton<IExternalBrowserLauncher, WindowsExternalBrowserLauncher>();
        services.TryAddSingleton<IAppUpdateService>(sp => new GitHubAppUpdateService(
            sp.GetRequiredService<HttpClient>(),
            sp.GetRequiredService<IAppVersionProvider>(),
            dataDirectory,
            resolvedExeProvider,
            sp.GetRequiredService<IDetachedProcessStarter>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<GitHubAppUpdateService>>()));

        return services;
    }
}
