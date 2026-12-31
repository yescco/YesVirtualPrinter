using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using YesVirtualPrinter.UI.ViewModels;
using YesVirtualPrinter.UI.Views;

namespace YesVirtualPrinter.App;

/// <summary>
/// Avalonia application entry class for Yes Virtual Printer.
/// </summary>
[SuppressMessage("Design", "MA0049:Type name should not match containing namespace", Justification = "Conventional Avalonia Application class name.")]
public partial class App : Application
{
    private ServiceProvider? _serviceProvider;
    private MainWindowViewModel? _mainViewModel;

    /// <summary>
    /// Loads the application XAML resources and styles.
    /// </summary>
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>
    /// Configures the main desktop window when framework initialization completes.
    /// </summary>
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _serviceProvider = AppComposition.BuildServiceProvider();
            _mainViewModel = _serviceProvider.GetRequiredService<MainWindowViewModel>();
            var mainWindow = new MainWindow(_mainViewModel);
            mainWindow.Opened += OnMainWindowOpened;
            desktop.MainWindow = mainWindow;
            desktop.Exit += OnDesktopExit;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async void OnMainWindowOpened(object? sender, EventArgs e)
    {
        if (_mainViewModel is not null)
        {
            await _mainViewModel.InitializeAsync().ConfigureAwait(true);
        }
    }

    private async void OnDesktopExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
    {
        if (_mainViewModel is not null)
        {
            await _mainViewModel.DisposeAsync().ConfigureAwait(true);
            _mainViewModel = null;
        }

        if (_serviceProvider is not null)
        {
            await _serviceProvider.DisposeAsync().ConfigureAwait(true);
            _serviceProvider = null;
        }
    }
}
