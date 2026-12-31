using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Infrastructure;
using YesVirtualPrinter.Infrastructure.Updating;
using YesVirtualPrinter.UI.ViewModels;
using YesVirtualPrinter.UI.Views;

namespace YesVirtualPrinter.App;

/// <summary>
/// Dependency injection composition root shared between the desktop host and integration tests.
/// </summary>
public static class AppComposition
{
    /// <summary>
    /// Builds the application <see cref="ServiceProvider"/> with optional test overrides.
    /// </summary>
    /// <param name="testOverrides">Optional delegate overriding outermost boundary services for integration tests.</param>
    /// <param name="dataDirectoryOverride">Optional override for the persistence root directory.</param>
    /// <returns>Configured <see cref="ServiceProvider"/>.</returns>
    public static ServiceProvider BuildServiceProvider(
        Action<IServiceCollection>? testOverrides = null,
        string? dataDirectoryOverride = null)
    {
        string dataDirectory = string.IsNullOrWhiteSpace(dataDirectoryOverride)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "YesVirtualPrinter")
            : dataDirectoryOverride;

        var services = new ServiceCollection();
        services.TryAddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddSingleton<IAppVersionProvider>(new AssemblyAppVersionProvider(typeof(AppComposition).Assembly));
        services.AddYesVirtualPrinterInfrastructure(dataDirectory);
        services.AddSingleton<IFileDialogService>(new AvaloniaFileDialogService(ResolveActiveMainWindow));
        services.AddSingleton<IApplicationShutdownService>(new AvaloniaApplicationShutdownService());
        services.AddSingleton<MainWindowViewModel>();
        services.AddTransient<MainWindow>();

        testOverrides?.Invoke(services);

        return services.BuildServiceProvider();
    }

    private static Window? ResolveActiveMainWindow()
        => Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.MainWindow
            : null;
}
