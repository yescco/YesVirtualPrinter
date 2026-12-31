using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using YesVirtualPrinter.Core.Abstractions;

namespace YesVirtualPrinter.App;

/// <summary>
/// Graceful shutdown implementation for Avalonia classic desktop lifetimes.
/// </summary>
public sealed class AvaloniaApplicationShutdownService : IApplicationShutdownService
{
    private readonly Func<IClassicDesktopStyleApplicationLifetime?> _lifetimeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="AvaloniaApplicationShutdownService"/> class.
    /// </summary>
    /// <param name="lifetimeProvider">Optional delegate returning the active desktop lifetime.</param>
    public AvaloniaApplicationShutdownService(Func<IClassicDesktopStyleApplicationLifetime?>? lifetimeProvider = null)
    {
        _lifetimeProvider = lifetimeProvider ?? ResolveDefaultLifetime;
    }

    /// <inheritdoc />
    public void RequestShutdown()
    {
        Dispatcher.UIThread.Post(() =>
        {
            _lifetimeProvider()?.Shutdown(0);
        });
    }

    private static IClassicDesktopStyleApplicationLifetime? ResolveDefaultLifetime()
        => Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
}
