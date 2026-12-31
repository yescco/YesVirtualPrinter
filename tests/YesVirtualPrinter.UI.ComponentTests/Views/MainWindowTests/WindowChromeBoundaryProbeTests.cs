using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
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
using Path = Avalonia.Controls.Shapes.Path;

namespace YesVirtualPrinter.UI.ComponentTests.Views.MainWindowTests;

public sealed class WindowChromeBoundaryProbeTests
{
    [AvaloniaFact]
    public async Task RightAndMiddleClicksOnEmptyToolbar_DoNotMaximizeDragOrSwallowEvents()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateMainWindowHarnessAsync(ct).ConfigureAwait(true);
        MainWindow window = harness.Window;

        try
        {
            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            Border primaryToolbar = RequireControl<Border>(statusBar, "PrimaryStatusToolbar");
            Point emptyPoint = GetEmptyToolbarPointInWindow(statusBar, primaryToolbar, window);

            var observedHandled = new List<bool>();
            window.AddHandler(
                InputElement.PointerPressedEvent,
                (_, args) => observedHandled.Add(args.Handled),
                RoutingStrategies.Bubble,
                handledEventsToo: true);

            DoubleClickPoint(window, emptyPoint, MouseButton.Right);
            DoubleClickPoint(window, emptyPoint, MouseButton.Middle);

            window.WindowState.ShouldBe(WindowState.Normal);
            observedHandled.Count.ShouldBe(4);
            observedHandled.ShouldAllBe(h => !h);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task NonPrimaryPointerAndChordedRightPress_DoNotMaximizeDragOrSwallowEvents()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateMainWindowHarnessAsync(ct).ConfigureAwait(true);
        MainWindow window = harness.Window;

        try
        {
            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            Border primaryToolbar = RequireControl<Border>(statusBar, "PrimaryStatusToolbar");
            Point emptyPoint = GetEmptyToolbarPointInWindow(statusBar, primaryToolbar, window);

            var secondaryPointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, isPrimary: false);
            var nonPrimaryArgs = new PointerPressedEventArgs(
                primaryToolbar,
                secondaryPointer,
                primaryToolbar,
                emptyPoint,
                timestamp: 1000,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                KeyModifiers.None);
            Should.NotThrow(() => primaryToolbar.RaiseEvent(nonPrimaryArgs));
            nonPrimaryArgs.Handled.ShouldBeFalse();
            window.WindowState.ShouldBe(WindowState.Normal);

            var observedEvents = new List<(PointerUpdateKind UpdateKind, bool Handled)>();
            window.AddHandler(
                InputElement.PointerPressedEvent,
                (_, args) => observedEvents.Add((args.GetCurrentPoint(window).Properties.PointerUpdateKind, args.Handled)),
                RoutingStrategies.Bubble,
                handledEventsToo: true);

            window.MouseDown(new Point(10, 500), MouseButton.Left);
            window.MouseDown(emptyPoint, MouseButton.Right);
            window.MouseUp(emptyPoint, MouseButton.Right);
            window.MouseUp(new Point(10, 500), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();

            var rightPress = observedEvents.Single(e => e.UpdateKind == PointerUpdateKind.RightButtonPressed);
            rightPress.Handled.ShouldBeFalse("Right-button press while left button is held must not swallow event or trigger drag.");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task DistanceSeparatedClicks_DoNotFalseMaximize()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateMainWindowHarnessAsync(ct).ConfigureAwait(true);
        MainWindow window = harness.Window;

        try
        {
            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            Border primaryToolbar = RequireControl<Border>(statusBar, "PrimaryStatusToolbar");

            Point emptyPoint = GetEmptyToolbarPointInWindow(statusBar, primaryToolbar, window);
            Size doubleTapSize = Application.Current?.PlatformSettings?.GetDoubleTapSize(PointerType.Mouse) ?? new Size(4, 4);
            Point farEmptyPoint = new(emptyPoint.X + Math.Max(20, doubleTapSize.Width * 3), emptyPoint.Y);

            ClickPoint(window, emptyPoint);
            ClickPoint(window, farEmptyPoint);
            window.WindowState.ShouldBe(WindowState.Normal);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ButtonClickThenAdjacentEmptySpaceClick_DoesNotFalseMaximize()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateMainWindowHarnessAsync(ct).ConfigureAwait(true);
        MainWindow window = harness.Window;

        try
        {
            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            Button activePrinterButton = GetActivePrinterButton(statusBar);

            Point activeRightInside = activePrinterButton.TranslatePoint(
                new Point(activePrinterButton.Bounds.Width - 1, activePrinterButton.Bounds.Height / 2),
                window).ShouldNotBeNull();
            Point adjacentEmpty = new(activeRightInside.X + 2, activeRightInside.Y);

            ClickPoint(window, activeRightInside);
            ClickPoint(window, adjacentEmpty);
            window.WindowState.ShouldBe(WindowState.Normal);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task EmptyThenEnabledButtonThenEmpty_DoesNotFalseMaximize()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateMainWindowHarnessAsync(ct).ConfigureAwait(true);
        MainWindow window = harness.Window;

        try
        {
            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            Border primaryToolbar = RequireControl<Border>(statusBar, "PrimaryStatusToolbar");
            Button activePrinterButton = GetActivePrinterButton(statusBar);

            Point emptyPoint = GetEmptyToolbarPointInWindow(statusBar, primaryToolbar, window);
            Point activeCenter = GetCenterInWindow(activePrinterButton, window);

            ClickPoint(window, emptyPoint);
            ClickPoint(window, activeCenter);
            ClickPoint(window, emptyPoint);
            window.WindowState.ShouldBe(WindowState.Normal);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task EmptyThenRightClickThenEmpty_DoesNotFalseMaximize()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateMainWindowHarnessAsync(ct).ConfigureAwait(true);
        MainWindow window = harness.Window;

        try
        {
            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            Border primaryToolbar = RequireControl<Border>(statusBar, "PrimaryStatusToolbar");
            Point emptyPoint = GetEmptyToolbarPointInWindow(statusBar, primaryToolbar, window);

            ClickPoint(window, emptyPoint);
            ClickPoint(window, emptyPoint, MouseButton.Right);
            ClickPoint(window, emptyPoint);
            window.WindowState.ShouldBe(WindowState.Normal);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task EmptyThenDisabledButtonThenEmpty_DoesNotFalseMaximize()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateMainWindowHarnessAsync(ct).ConfigureAwait(true);
        MainWindow window = harness.Window;

        try
        {
            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            Border primaryToolbar = RequireControl<Border>(statusBar, "PrimaryStatusToolbar");
            Button activePrinterButton = GetActivePrinterButton(statusBar);

            Point emptyPoint = GetEmptyToolbarPointInWindow(statusBar, primaryToolbar, window);
            Point activeCenter = GetCenterInWindow(activePrinterButton, window);

            harness.ViewModel.PrinterStatus.IsBusy = true;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            ClickPoint(window, emptyPoint);
            ClickPoint(window, activeCenter);
            ClickPoint(window, emptyPoint);
            window.WindowState.ShouldBe(WindowState.Normal);
        }
        finally
        {
            harness.ViewModel.PrinterStatus.IsBusy = false;
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task RapidRepeatedDoubleClicks_ToggleNormalMaximizedNormalMaximized()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateMainWindowHarnessAsync(ct).ConfigureAwait(true);
        MainWindow window = harness.Window;

        try
        {
            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            Border primaryToolbar = RequireControl<Border>(statusBar, "PrimaryStatusToolbar");
            Point emptyPoint = GetEmptyToolbarPointInWindow(statusBar, primaryToolbar, window);

            DoubleClickPoint(window, emptyPoint);
            window.WindowState.ShouldBe(WindowState.Maximized);

            DoubleClickPoint(window, emptyPoint);
            window.WindowState.ShouldBe(WindowState.Normal);

            DoubleClickPoint(window, emptyPoint);
            window.WindowState.ShouldBe(WindowState.Maximized);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task EmptyToolbarDragGesture_LeavesWindowNormalAndInteractive()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateMainWindowHarnessAsync(ct).ConfigureAwait(true);
        MainWindow window = harness.Window;

        try
        {
            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            Border primaryToolbar = RequireControl<Border>(statusBar, "PrimaryStatusToolbar");
            Point emptyPoint = GetEmptyToolbarPointInWindow(statusBar, primaryToolbar, window);
            Point dragTarget = new(emptyPoint.X + 40, emptyPoint.Y + 4);

            window.MouseDown(emptyPoint, MouseButton.Left);
            window.MouseMove(dragTarget);
            window.MouseUp(dragTarget, MouseButton.Left);
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            window.WindowState.ShouldBe(WindowState.Normal);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DetachedPrinterStatusBar_HandlesButtonClicksAndPointerEventsSafely()
    {
        var vm = new PrinterStatusViewModel();
        var view = new PrinterStatusBarView { DataContext = vm };

        Button minimizeButton = RequireControl<Button>(view, "MinimizeWindowButton");
        Button maximizeRestoreButton = RequireControl<Button>(view, "MaximizeRestoreWindowButton");
        Button closeButton = RequireControl<Button>(view, "CloseWindowButton");
        Border primaryToolbar = RequireControl<Border>(view, "PrimaryStatusToolbar");

        Should.NotThrow(() =>
        {
            minimizeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            maximizeRestoreButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            closeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            RaisePrimaryToolbarLeftPress(primaryToolbar, new Point(10, 10), 100);
        });
    }

    [AvaloniaFact]
    public void ReattachAcrossWindows_UnsubscribesOldWindowAndSyncsNewWindow()
    {
        var vm = new PrinterStatusViewModel();
        var view = new PrinterStatusBarView { DataContext = vm };
        var window1 = new Window { Width = 1280, Height = 200, WindowState = WindowState.Normal, Content = view };
        window1.Show();
        window1.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Button minimizeButton = RequireControl<Button>(view, "MinimizeWindowButton");
            Button maximizeRestoreButton = RequireControl<Button>(view, "MaximizeRestoreWindowButton");
            Path maximizeGlyph = RequireControl<Path>(view, "MaximizeGlyphPath");
            Path restoreGlyph = RequireControl<Path>(view, "RestoreGlyphPath");

            window1.Content = null;
            window1.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            window1.WindowState = WindowState.Maximized;
            window1.CanMinimize = false;
            window1.CanMaximize = false;
            Dispatcher.UIThread.RunJobs();

            maximizeGlyph.IsVisible.ShouldBeTrue();
            restoreGlyph.IsVisible.ShouldBeFalse();
            minimizeButton.IsEnabled.ShouldBeTrue();
            maximizeRestoreButton.IsEnabled.ShouldBeTrue();

            var window2 = new Window
            {
                Width = 1280,
                Height = 200,
                WindowState = WindowState.Maximized,
                CanMinimize = false,
                CanMaximize = true,
                CanResize = true,
                Content = view,
            };
            window2.Show();
            window2.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            try
            {
                AssertReattachedWindowSync(window1, window2, minimizeButton, maximizeRestoreButton, maximizeGlyph, restoreGlyph);
            }
            finally
            {
                window2.Close();
            }
        }
        finally
        {
            window1.Close();
        }
    }

    [AvaloniaFact]
    public async Task VisualRenderAndLayoutStress_1024_1280_Maximized_WithWppAndMissingGs()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using MainWindowViewModel vm = CreateViewModel(
            new StubListenerWithError(new ListenerStartResult(false, "PORT_IN_USE", "Port 9100 is already in use by another process on 127.0.0.1.")),
            PrinterRegistrationState.ProtectedPrintModeBlocked,
            ghostscriptPath: null);

        await vm.InitializeAsync(ct).ConfigureAwait(true);

        var window = new MainWindow { DataContext = vm, Width = 1024, Height = 640 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            AssertStatusBarAndCaptionRender(window);

            window.Width = 1280;
            window.Height = 800;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            AssertStatusBarAndCaptionRender(window);

            window.WindowState = WindowState.Maximized;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            AssertStatusBarAndCaptionRender(window);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task BeginMoveDrag_WhenMinimizedOrClosed_DoesNotThrow()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateMainWindowHarnessAsync(ct).ConfigureAwait(true);
        MainWindow window = harness.Window;

        PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
        Border primaryToolbar = RequireControl<Border>(statusBar, "PrimaryStatusToolbar");
        Point emptyPoint = GetEmptyToolbarPointInWindow(statusBar, primaryToolbar, window);

        window.WindowState = WindowState.Minimized;
        Dispatcher.UIThread.RunJobs();

        Should.NotThrow(() => RaisePrimaryToolbarLeftPress(primaryToolbar, new Point(10, 10), 200));

        window.Close();
        Dispatcher.UIThread.RunJobs();

        Should.NotThrow(() => RaisePrimaryToolbarLeftPress(primaryToolbar, emptyPoint, 300));
    }

    private static void AssertReattachedWindowSync(
        Window window1,
        Window window2,
        Button minimizeButton,
        Button maximizeRestoreButton,
        Path maximizeGlyph,
        Path restoreGlyph)
    {
        AutomationProperties.GetName(maximizeRestoreButton).ShouldBe("还原");
        ToolTip.GetTip(maximizeRestoreButton).ShouldBe("还原");
        maximizeGlyph.IsVisible.ShouldBeFalse();
        restoreGlyph.IsVisible.ShouldBeTrue();
        minimizeButton.IsEnabled.ShouldBeFalse();
        maximizeRestoreButton.IsEnabled.ShouldBeTrue();

        window1.WindowState = WindowState.Normal;
        Dispatcher.UIThread.RunJobs();
        window2.WindowState.ShouldBe(WindowState.Maximized);
        restoreGlyph.IsVisible.ShouldBeTrue();

        ClickControl(window2, maximizeRestoreButton);
        window2.WindowState.ShouldBe(WindowState.Normal);
        maximizeGlyph.IsVisible.ShouldBeTrue();
        window1.WindowState.ShouldBe(WindowState.Normal);
    }

    private static void RaisePrimaryToolbarLeftPress(Border primaryToolbar, Point point, ulong timestamp)
    {
        var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
        var press = new PointerPressedEventArgs(
            primaryToolbar,
            pointer,
            primaryToolbar,
            point,
            timestamp,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
            KeyModifiers.None);
        primaryToolbar.RaiseEvent(press);
    }

    private static void AssertStatusBarAndCaptionRender(MainWindow window)
    {
        PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
        Border primaryToolbar = RequireControl<Border>(statusBar, "PrimaryStatusToolbar");
        Button minimizeButton = RequireControl<Button>(statusBar, "MinimizeWindowButton");
        Button maximizeRestoreButton = RequireControl<Button>(statusBar, "MaximizeRestoreWindowButton");
        Button closeButton = RequireControl<Button>(statusBar, "CloseWindowButton");
        Button activePrinterButton = GetActivePrinterButton(statusBar);
        Border alertBanner = RequireControl<Border>(window, "AlertBanner");
        Border jobQueuePane = RequireControl<Border>(window, "JobQueuePane");
        PreviewCanvasView previewCanvas = RequireControl<PreviewCanvasView>(window, "PreviewCanvasControl");
        ReRenderPanelView reRenderPanel = RequireControl<ReRenderPanelView>(window, "ReRenderPanelControl");
        RawPayloadInspectorView rawPayload = RequireControl<RawPayloadInspectorView>(window, "RawPayloadControl");
        Border footer = RequireControl<Border>(window, "WorkbenchStatusFooter");

        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(primaryToolbar, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(minimizeButton, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(maximizeRestoreButton, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(closeButton, window);
        LayoutGeometryAssert.ControlsAreNotClipped(primaryToolbar, minimizeButton, maximizeRestoreButton, closeButton, activePrinterButton);
        LayoutGeometryAssert.ControlsDoNotOverlap(window, activePrinterButton, minimizeButton, maximizeRestoreButton, closeButton);
        LayoutGeometryAssert.ControlsDoNotOverlap(window, statusBar, alertBanner, jobQueuePane, previewCanvas, reRenderPanel, rawPayload, footer);

        WriteableBitmap frame = window.CaptureRenderedFrame().ShouldNotBeNull();
        using ILockedFramebuffer fb = frame.Lock();
        byte[] pixels = new byte[fb.RowBytes * fb.Size.Height];
        Marshal.Copy(fb.Address, pixels, 0, pixels.Length);

        Point? minOrigin = minimizeButton.TranslatePoint(default, window);
        Point? closeOrigin = closeButton.TranslatePoint(default, window);
        minOrigin.ShouldNotBeNull();
        closeOrigin.ShouldNotBeNull();

        int x1 = Math.Max(0, (int)Math.Floor(minOrigin.Value.X));
        int y1 = Math.Max(0, (int)Math.Floor(minOrigin.Value.Y));
        int x2 = Math.Min(fb.Size.Width - 1, (int)Math.Ceiling(closeOrigin.Value.X + closeButton.Bounds.Width));
        int y2 = Math.Min(fb.Size.Height - 1, (int)Math.Ceiling(closeOrigin.Value.Y + closeButton.Bounds.Height));

        var colors = new HashSet<uint>();
        for (int y = y1; y <= y2; y++)
        {
            int rowStart = y * fb.RowBytes;
            for (int x = x1; x <= x2; x++)
            {
                colors.Add(BitConverter.ToUInt32(pixels, rowStart + (x * 4)));
            }
        }

        colors.Count.ShouldBeGreaterThanOrEqualTo(2, "Window caption buttons must render distinct glyph pixels.");
    }

    private static T RequireControl<T>(Control root, string name)
        where T : Control
    {
        T? control = root.FindControl<T>(name);
        Assert.NotNull(control);
        return control;
    }

    private static void ClickControl(Window window, Control control) => ClickPoint(window, GetCenterInWindow(control, window));

    private static void ClickPoint(Window window, Point point, MouseButton button = MouseButton.Left)
    {
        window.MouseDown(point, button);
        window.MouseUp(point, button);
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static void DoubleClickPoint(Window window, Point point, MouseButton button = MouseButton.Left)
    {
        window.MouseDown(point, button);
        window.MouseUp(point, button);
        window.MouseDown(point, button);
        window.MouseUp(point, button);
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static Point GetCenterInWindow(Control control, Window window)
    {
        Point? center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        return center.ShouldNotBeNull();
    }

    private static Button GetActivePrinterButton(PrinterStatusBarView statusBar)
    {
        Button registerPrinter = RequireControl<Button>(statusBar, "RegisterPrinterButton");
        Button unregisterPrinter = RequireControl<Button>(statusBar, "UnregisterPrinterButton");
        registerPrinter.IsVisible.ShouldNotBe(unregisterPrinter.IsVisible);
        return registerPrinter.IsVisible ? registerPrinter : unregisterPrinter;
    }

    private static Point GetEmptyToolbarPointInWindow(PrinterStatusBarView statusBar, Border primaryToolbar, Window window)
    {
        Button activePrinterButton = GetActivePrinterButton(statusBar);
        Point? activeRight = activePrinterButton.TranslatePoint(new Point(activePrinterButton.Bounds.Width, activePrinterButton.Bounds.Height / 2), window);
        Point? toolbarTopLeft = primaryToolbar.TranslatePoint(new Point(0, 0), window);
        activeRight.ShouldNotBeNull();
        toolbarTopLeft.ShouldNotBeNull();

        Button minimizeButton = RequireControl<Button>(statusBar, "MinimizeWindowButton");
        double rightLimit = minimizeButton.TranslatePoint(default, window)?.X ?? (toolbarTopLeft.Value.X + primaryToolbar.Bounds.Width);
        double emptyX = (activeRight.Value.X + rightLimit) / 2;
        double emptyY = toolbarTopLeft.Value.Y + (primaryToolbar.Bounds.Height / 2);
        return new Point(emptyX, emptyY);
    }

    private static async Task<TestHarness> CreateMainWindowHarnessAsync(CancellationToken ct)
    {
        var listener = new StubListenerWithError(new ListenerStartResult(true, BoundPort: 9100));
        MainWindowViewModel vm = CreateViewModel(listener, PrinterRegistrationState.Registered, @"C:\tools\gs\bin\gswin64c.exe");
        await vm.InitializeAsync(ct).ConfigureAwait(true);

        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        return new TestHarness(vm, window);
    }

    private static MainWindowViewModel CreateViewModel(
        IRawTcpPrintListener listener,
        PrinterRegistrationState registrationState,
        string? ghostscriptPath)
    {
        return new MainWindowViewModel(
            new StubJobRepository(),
            new StubSettingsStore(),
            new StubPipeline(),
            listener,
            new StubGhostscriptLocator(ghostscriptPath),
            new StubWindowsPrinterManager(registrationState),
            new StubFileDialogService(),
            NullLogger<MainWindowViewModel>.Instance);
    }

    private sealed class TestHarness(MainWindowViewModel vm, MainWindow window) : IAsyncDisposable
    {
        public MainWindowViewModel ViewModel { get; } = vm;
        public MainWindow Window { get; } = window;
        public ValueTask DisposeAsync() => ViewModel.DisposeAsync();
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

    private sealed class StubListenerWithError(ListenerStartResult startResult) : IRawTcpPrintListener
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
