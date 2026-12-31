using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.UI.ComponentTests.Harness;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;
using YesVirtualPrinter.UI.Views;

namespace YesVirtualPrinter.UI.ComponentTests.Controls.PrinterStatusBarViewTests;

public sealed class StatusBarWindowControlsLayoutTests
{
    [AvaloniaTheory]
    [InlineData(1280, 800)]
    [InlineData(1024, 640)]
    public async Task MainWindow_NormalRegisteredState_PlacesWindowButtonsTopRightWithoutOverlapOrClipping(int width, int height)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using MainWindowViewModel vm = CreateViewModel(
            new ListenerStartResult(true, BoundPort: 9100),
            PrinterRegistrationState.Registered,
            ghostscriptPath: @"C:\tools\gs\bin\gswin64c.exe");

        await vm.InitializeAsync(ct).ConfigureAwait(true);

        MainWindow window = CreateShownMainWindow(vm, width, height);
        try
        {
            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            Border primaryToolbar = RequireControl<Border>(statusBar, "PrimaryStatusToolbar");
            primaryToolbar.Bounds.Height.ShouldBeLessThanOrEqualTo(44);

            AssertPrimaryStripWindowButtonsLayout(window, statusBar, primaryToolbar);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(1280, 800)]
    [InlineData(1024, 640)]
    public async Task MainWindow_WithErrorBannerMissingGhostscriptAndWppState_KeepsWindowButtonsTopRightWithoutOverlap(int width, int height)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using MainWindowViewModel vm = CreateViewModel(
            new ListenerStartResult(false, "PORT_IN_USE", "Port 9100 is already in use by another process."),
            PrinterRegistrationState.ProtectedPrintModeBlocked,
            ghostscriptPath: null);

        await vm.InitializeAsync(ct).ConfigureAwait(true);

        MainWindow window = CreateShownMainWindow(vm, width, height);
        try
        {
            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            Border primaryToolbar = RequireControl<Border>(statusBar, "PrimaryStatusToolbar");

            AssertPrimaryStripWindowButtonsLayout(window, statusBar, primaryToolbar);
            AssertWrappedBannersDoNotOverlapWindowButtons(window, statusBar, primaryToolbar);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertPrimaryStripWindowButtonsLayout(
        MainWindow window,
        PrinterStatusBarView statusBar,
        Border primaryToolbar)
    {
        TextBlock listenerBadge = RequireControl<TextBlock>(statusBar, "ListenerStatusBadge");
        TextBox portInput = RequireControl<TextBox>(statusBar, "PortInputTextBox");
        statusBar.FindControl<Button>("ApplyPortButton").ShouldBeNull();
        Button toggleListener = RequireControl<Button>(statusBar, "ToggleListenerButton");
        TextBlock regBadge = RequireControl<TextBlock>(statusBar, "RegistrationStatusBadge");
        Button registerPrinter = RequireControl<Button>(statusBar, "RegisterPrinterButton");
        Button unregisterPrinter = RequireControl<Button>(statusBar, "UnregisterPrinterButton");
        registerPrinter.IsVisible.ShouldNotBe(unregisterPrinter.IsVisible);
        Button activePrinterButton = registerPrinter.IsVisible ? registerPrinter : unregisterPrinter;
        Button minimizeButton = RequireControl<Button>(statusBar, "MinimizeWindowButton");
        Button maximizeRestoreButton = RequireControl<Button>(statusBar, "MaximizeRestoreWindowButton");
        Button closeButton = RequireControl<Button>(statusBar, "CloseWindowButton");

        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(primaryToolbar, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(minimizeButton, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(maximizeRestoreButton, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(closeButton, window);

        LayoutGeometryAssert.ControlsAreNotClipped(
            primaryToolbar,
            listenerBadge,
            portInput,
            toggleListener,
            regBadge,
            activePrinterButton,
            minimizeButton,
            maximizeRestoreButton,
            closeButton);

        LayoutGeometryAssert.ControlsDoNotOverlap(
            window,
            listenerBadge,
            portInput,
            toggleListener,
            regBadge,
            activePrinterButton,
            minimizeButton,
            maximizeRestoreButton,
            closeButton);

        AssertRightAlignedTopRightOrder(primaryToolbar, minimizeButton, maximizeRestoreButton, closeButton, activePrinterButton, window);
    }

    private static void AssertWrappedBannersDoNotOverlapWindowButtons(
        MainWindow window,
        PrinterStatusBarView statusBar,
        Border primaryToolbar)
    {
        Button minimizeButton = RequireControl<Button>(statusBar, "MinimizeWindowButton");
        Button maximizeRestoreButton = RequireControl<Button>(statusBar, "MaximizeRestoreWindowButton");
        Button closeButton = RequireControl<Button>(statusBar, "CloseWindowButton");
        TextBlock errorBannerText = RequireControl<TextBlock>(statusBar, "ListenerErrorBannerText");
        StackPanel guidancePanel = RequireControl<StackPanel>(statusBar, "GhostscriptGuidancePanel");
        Button selectGsButton = RequireControl<Button>(statusBar, "SelectGhostscriptButton");

        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(errorBannerText, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(guidancePanel, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(selectGsButton, window);

        LayoutGeometryAssert.ControlsDoNotOverlap(
            window,
            primaryToolbar,
            errorBannerText,
            guidancePanel);

        LayoutGeometryAssert.ControlsDoNotOverlap(
            window,
            minimizeButton,
            maximizeRestoreButton,
            closeButton,
            errorBannerText,
            selectGsButton);
    }

    private static void AssertRightAlignedTopRightOrder(
        Border primaryToolbar,
        Button minimizeButton,
        Button maximizeRestoreButton,
        Button closeButton,
        Button unregisterPrinter,
        Window window)
    {
        Rect toolbarBounds = GetBoundsInWindow(primaryToolbar, window);
        Rect minBounds = GetBoundsInWindow(minimizeButton, window);
        Rect maxBounds = GetBoundsInWindow(maximizeRestoreButton, window);
        Rect closeBounds = GetBoundsInWindow(closeButton, window);
        Rect unregisterBounds = GetBoundsInWindow(unregisterPrinter, window);

        minBounds.Right.ShouldBeLessThanOrEqualTo(maxBounds.Left + 0.5);
        maxBounds.Right.ShouldBeLessThanOrEqualTo(closeBounds.Left + 0.5);
        minBounds.Left.ShouldBeGreaterThanOrEqualTo(unregisterBounds.Right - 0.5);

        (toolbarBounds.Right - closeBounds.Right).ShouldBeInRange(0, 16);
        (minBounds.Top - toolbarBounds.Top).ShouldBeLessThanOrEqualTo(12);
        (maxBounds.Top - toolbarBounds.Top).ShouldBeLessThanOrEqualTo(12);
        (closeBounds.Top - toolbarBounds.Top).ShouldBeLessThanOrEqualTo(12);
    }

    private static MainWindow CreateShownMainWindow(MainWindowViewModel vm, int width, int height)
    {
        var window = new MainWindow
        {
            DataContext = vm,
            Width = width,
            Height = height,
        };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static T RequireControl<T>(Control root, string name)
        where T : Control
    {
        T? control = root.FindControl<T>(name);
        Assert.NotNull(control);
        return control;
    }

    private static Rect GetBoundsInWindow(Control control, Window window)
    {
        Point? origin = control.TranslatePoint(default, window);
        Point resolved = origin.ShouldNotBeNull($"Expected control '{control.Name ?? control.GetType().Name}' to be attached to window.");
        return new Rect(resolved.X, resolved.Y, control.Bounds.Width, control.Bounds.Height);
    }

    private static MainWindowViewModel CreateViewModel(
        ListenerStartResult listenerResult,
        PrinterRegistrationState registrationState,
        string? ghostscriptPath)
    {
        return new MainWindowViewModel(
            new StubJobRepository(),
            new StubSettingsStore(),
            new StubPipeline(),
            new StubListener(listenerResult),
            new StubGhostscriptLocator(ghostscriptPath),
            new StubWindowsPrinterManager(registrationState),
            new StubFileDialogService(),
            NullLogger<MainWindowViewModel>.Instance);
    }

    private sealed class StubJobRepository : IJobRepository
    {
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<PrintJob> CreateQueuedJobAsync(Guid jobId, DateTimeOffset receivedAtUtc, DetectedProtocol protocol, byte[] rawPayload, RenderParameters renderParameters, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateJobRenderingAsync(Guid jobId, RenderParameters renderParameters, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateJobResultAsync(Guid jobId, PrintJobStatus status, IReadOnlyList<RenderedPage> pages, string? errorCode, string? errorMessage, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<PrintJob?> GetJobAsync(Guid jobId, CancellationToken cancellationToken = default) => Task.FromResult<PrintJob?>(null);
        public Task<IReadOnlyList<PrintJob>> ListJobsAsync(int limit = 100, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<PrintJob>>([]);
        public Task<byte[]> ReadRawPayloadAsync(Guid jobId, CancellationToken cancellationToken = default) => Task.FromResult(Array.Empty<byte>());
        public Task<int> EnforceFifoLimitAsync(int maxHistoryJobs, CancellationToken cancellationToken = default) => Task.FromResult(0);
    }

    private sealed class StubSettingsStore : ISettingsStore
    {
        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(new AppSettings());
        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubPipeline : IPrintJobPipeline
    {
        public event EventHandler<PrintJobChangedEventArgs>? JobChanged { add { _ = value; } remove { _ = value; } }
        public event EventHandler<FrameRejectedEventArgs>? FrameRejected { add { _ = value; } remove { _ = value; } }
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<PrintJob> EnqueueRawAsync(byte[] rawPayload, RenderParameters? overrideParameters = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PrintJob> ReRenderAsync(Guid jobId, RenderParameters newParameters, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PrintJob> ReplayAsync(Guid jobId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void NotifyFrameRejected(FrameRejectedEventArgs args) { _ = args; }
        public Task<bool> WaitForIdleAsync(TimeSpan timeout, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubListener(ListenerStartResult startResult) : IRawTcpPrintListener
    {
        public bool IsListening => startResult.Success;
        public int BoundPort => startResult.Success ? startResult.BoundPort : 0;
        public string? LastError => startResult.Success ? null : startResult.ErrorMessage;
        public long BufferedChunkCount => 0;
        public event EventHandler? StateChanged { add { _ = value; } remove { _ = value; } }
        public event EventHandler? ChunkBuffered { add { _ = value; } remove { _ = value; } }
        public event EventHandler<FrameRejectedEventArgs>? FrameRejected { add { _ = value; } remove { _ = value; } }
        public Task<ListenerStartResult> StartAsync(int port, int idleFrameTimeoutMs, long maxPayloadBytes, CancellationToken cancellationToken = default) => Task.FromResult(startResult);
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateFramingAsync(int idleFrameTimeoutMs, long maxPayloadBytes, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubGhostscriptLocator(string? path) : IGhostscriptPathLocator
    {
        public string? ResolvePath(string? configuredPath) => path;
    }

    private sealed class StubWindowsPrinterManager(PrinterRegistrationState state) : IWindowsPrinterManager
    {
        public Task<AdminTaskResult> GetStatusAsync(string printerName, int port, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminTaskResult(true, null, state.ToString(), state));

        public Task<AdminTaskResult> RegisterPrinterAsync(string printerName, int port, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminTaskResult(true, null, state.ToString(), state));

        public Task<AdminTaskResult> UnregisterPrinterAsync(string printerName, int port, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminTaskResult(true, null, state.ToString(), state));
    }

    private sealed class StubFileDialogService : IFileDialogService
    {
        public Task<string?> PickSaveFileAsync(string title, string suggestedFileName, string extensionFilterName, string extension, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickExecutableFileAsync(string title, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
