using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;
using YesVirtualPrinter.UI.Views;
using Path = Avalonia.Controls.Shapes.Path;

namespace YesVirtualPrinter.UI.ComponentTests.Views.MainWindowTests;

public sealed class WindowChromeAndTitleBarTests
{
    [AvaloniaFact]
    public async Task MainWindow_FramelessConfigurationAndChromeRoles_AreConfiguredCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateMainWindowHarnessAsync(ct).ConfigureAwait(true);
        MainWindow window = harness.Window;

        try
        {
            window.Icon.ShouldNotBeNull();
            window.WindowDecorations.ShouldBe(WindowDecorations.BorderOnly);
            window.ExtendClientAreaToDecorationsHint.ShouldBeTrue();
            window.CanResize.ShouldBeTrue();
            window.MinWidth.ShouldBe(1024);
            window.MinHeight.ShouldBe(640);
            window.Width.ShouldBe(1280);
            window.Height.ShouldBe(800);

            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            Border primaryToolbar = RequireControl<Border>(statusBar, "PrimaryStatusToolbar");
            TextBox portInput = RequireControl<TextBox>(statusBar, "PortInputTextBox");
            statusBar.FindControl<Button>("ApplyPortButton").ShouldBeNull();
            Button toggleListener = RequireControl<Button>(statusBar, "ToggleListenerButton");
            Button registerPrinter = RequireControl<Button>(statusBar, "RegisterPrinterButton");
            Button unregisterPrinter = RequireControl<Button>(statusBar, "UnregisterPrinterButton");
            Button minimizeButton = RequireControl<Button>(statusBar, "MinimizeWindowButton");
            Button maximizeRestoreButton = RequireControl<Button>(statusBar, "MaximizeRestoreWindowButton");
            Button closeButton = RequireControl<Button>(statusBar, "CloseWindowButton");

            WindowDecorationProperties.GetElementRole(primaryToolbar).ShouldBe(WindowDecorationsElementRole.TitleBar);
            WindowDecorationProperties.GetElementRole(portInput).ShouldBe(WindowDecorationsElementRole.User);
            WindowDecorationProperties.GetElementRole(toggleListener).ShouldBe(WindowDecorationsElementRole.User);
            WindowDecorationProperties.GetElementRole(registerPrinter).ShouldBe(WindowDecorationsElementRole.User);
            WindowDecorationProperties.GetElementRole(unregisterPrinter).ShouldBe(WindowDecorationsElementRole.User);
            WindowDecorationProperties.GetElementRole(minimizeButton).ShouldBe(WindowDecorationsElementRole.MinimizeButton);
            WindowDecorationProperties.GetElementRole(maximizeRestoreButton).ShouldBe(WindowDecorationsElementRole.MaximizeButton);
            WindowDecorationProperties.GetElementRole(closeButton).ShouldBe(WindowDecorationsElementRole.CloseButton);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task PrinterStatusBar_DoesNotRenderExtraAppTitleOrAppIcon()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateMainWindowHarnessAsync(ct).ConfigureAwait(true);
        MainWindow window = harness.Window;

        try
        {
            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            StackPanel captionPanel = RequireControl<StackPanel>(statusBar, "WindowCaptionButtonsPanel");

            bool hasAppTitleText = statusBar.GetVisualDescendants()
                .OfType<TextBlock>()
                .Any(tb => tb.Text is not null && (
                    tb.Text.Contains("Yes Virtual Printer", StringComparison.OrdinalIgnoreCase) ||
                    tb.Text.Contains("Yes 虚拟打印机", StringComparison.OrdinalIgnoreCase)));
            hasAppTitleText.ShouldBeFalse("Status bar must not render an extra application title.");

            bool hasAppIconImage = statusBar.GetVisualDescendants()
                .OfType<Image>()
                .Any();
            hasAppIconImage.ShouldBeFalse("Status bar must not render an extra application icon image.");

            bool hasNonCaptionPath = statusBar.GetVisualDescendants()
                .OfType<Path>()
                .Any(p => !captionPanel.IsVisualAncestorOf(p));
            hasNonCaptionPath.ShouldBeFalse("Status bar must not render any extra vector app icon outside window caption buttons.");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task WindowCaptionButtons_MinimizeMaximizeRestoreAndClose_PerformWindowActionsAndSyncState()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateMainWindowHarnessAsync(ct).ConfigureAwait(true);
        MainWindow window = harness.Window;

        try
        {
            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            Button minimizeButton = RequireControl<Button>(statusBar, "MinimizeWindowButton");
            Button maximizeRestoreButton = RequireControl<Button>(statusBar, "MaximizeRestoreWindowButton");
            Button closeButton = RequireControl<Button>(statusBar, "CloseWindowButton");
            Path maximizeGlyph = RequireControl<Path>(statusBar, "MaximizeGlyphPath");
            Path restoreGlyph = RequireControl<Path>(statusBar, "RestoreGlyphPath");

            AutomationProperties.GetName(minimizeButton).ShouldBe("最小化");
            ToolTip.GetTip(minimizeButton).ShouldBe("最小化");
            AutomationProperties.GetName(closeButton).ShouldBe("关闭");
            ToolTip.GetTip(closeButton).ShouldBe("关闭");

            AssertMaximizeRestoreTransitions(window, maximizeRestoreButton, maximizeGlyph, restoreGlyph);

            ClickControl(window, minimizeButton);
            window.WindowState.ShouldBe(WindowState.Minimized);

            window.WindowState = WindowState.Normal;
            Dispatcher.UIThread.RunJobs();

            bool closingRaised = false;
            bool closedRaised = false;
            window.Closing += (_, _) => closingRaised = true;
            window.Closed += (_, _) => closedRaised = true;

            ClickControl(window, closeButton);

            closingRaised.ShouldBeTrue();
            closedRaised.ShouldBeTrue();
            window.IsVisible.ShouldBeFalse();
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void PrinterStatusBar_WhenAttachedToPreMaximizedAndRestrictedWindow_SyncsInitialAndLiveStateAndDetachesSafely()
    {
        var vm = new PrinterStatusViewModel();
        var view = new PrinterStatusBarView { DataContext = vm };
        var window = new Window
        {
            Width = 1280,
            Height = 200,
            WindowState = WindowState.Maximized,
            CanMinimize = false,
            CanMaximize = false,
            Content = view,
        };

        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Button minimizeButton = RequireControl<Button>(view, "MinimizeWindowButton");
            Button maximizeRestoreButton = RequireControl<Button>(view, "MaximizeRestoreWindowButton");
            Path maximizeGlyph = RequireControl<Path>(view, "MaximizeGlyphPath");
            Path restoreGlyph = RequireControl<Path>(view, "RestoreGlyphPath");

            AssertMaximizeRestoreSync(maximizeRestoreButton, maximizeGlyph, restoreGlyph, isMaximized: true);
            minimizeButton.IsEnabled.ShouldBeFalse();
            maximizeRestoreButton.IsEnabled.ShouldBeFalse();

            window.CanMinimize = true;
            window.CanMaximize = true;
            Dispatcher.UIThread.RunJobs();

            minimizeButton.IsEnabled.ShouldBeTrue();
            maximizeRestoreButton.IsEnabled.ShouldBeTrue();

            window.CanResize = false;
            Dispatcher.UIThread.RunJobs();

            window.CanMaximize.ShouldBeFalse();
            maximizeRestoreButton.IsEnabled.ShouldBeFalse();
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }

        Should.NotThrow(() =>
        {
            window.WindowState = WindowState.Normal;
            window.CanMinimize = false;
            window.CanResize = true;
            Dispatcher.UIThread.RunJobs();
        });
    }

    [AvaloniaFact]
    public async Task PrimaryStatusToolbar_EmptySpaceSingleLeftClick_MarksPointerPressedHandledWithoutHittingInteractiveControl()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateMainWindowHarnessAsync(ct).ConfigureAwait(true);
        MainWindow window = harness.Window;

        try
        {
            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            Border primaryToolbar = RequireControl<Border>(statusBar, "PrimaryStatusToolbar");

            Point emptyPoint = GetEmptyToolbarPointInWindow(statusBar, primaryToolbar, window);

            object? observedSource = null;
            bool? observedHandled = null;
            window.AddHandler(
                InputElement.PointerPressedEvent,
                (_, args) =>
                {
                    observedSource = args.Source;
                    observedHandled = args.Handled;
                },
                RoutingStrategies.Bubble,
                handledEventsToo: true);

            window.MouseDown(emptyPoint, MouseButton.Left);
            window.MouseUp(emptyPoint, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();

            observedHandled.ShouldBe(true);
            Visual sourceVisual = Assert.IsAssignableFrom<Visual>(observedSource);
            (ReferenceEquals(sourceVisual, primaryToolbar) || primaryToolbar.IsVisualAncestorOf(sourceVisual)).ShouldBeTrue();
            IsInteractiveControlOrDescendant(sourceVisual).ShouldBeFalse();
            window.WindowState.ShouldBe(WindowState.Normal);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task PrimaryStatusToolbar_EmptySpaceDoubleLeftClick_TogglesMaximizeAndRestore()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateMainWindowHarnessAsync(ct).ConfigureAwait(true);
        MainWindow window = harness.Window;

        try
        {
            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            Border primaryToolbar = RequireControl<Border>(statusBar, "PrimaryStatusToolbar");
            Button maximizeRestoreButton = RequireControl<Button>(statusBar, "MaximizeRestoreWindowButton");
            Path maximizeGlyph = RequireControl<Path>(statusBar, "MaximizeGlyphPath");
            Path restoreGlyph = RequireControl<Path>(statusBar, "RestoreGlyphPath");

            Point emptyPoint = GetEmptyToolbarPointInWindow(statusBar, primaryToolbar, window);

            DoubleClickPoint(window, emptyPoint);
            window.WindowState.ShouldBe(WindowState.Maximized);
            AssertMaximizeRestoreSync(maximizeRestoreButton, maximizeGlyph, restoreGlyph, isMaximized: true);

            emptyPoint = GetEmptyToolbarPointInWindow(statusBar, primaryToolbar, window);
            DoubleClickPoint(window, emptyPoint);
            window.WindowState.ShouldBe(WindowState.Normal);
            AssertMaximizeRestoreSync(maximizeRestoreButton, maximizeGlyph, restoreGlyph, isMaximized: false);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task PrimaryStatusToolbar_InteractiveControls_PreserveFocusInputAndCommandsWithoutEmptySpaceMaximize()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateMainWindowHarnessAsync(ct).ConfigureAwait(true);
        MainWindow window = harness.Window;

        try
        {
            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            TextBox portInput = RequireControl<TextBox>(statusBar, "PortInputTextBox");
            statusBar.FindControl<Button>("ApplyPortButton").ShouldBeNull();
            Button toggleListener = RequireControl<Button>(statusBar, "ToggleListenerButton");
            Button registerPrinter = RequireControl<Button>(statusBar, "RegisterPrinterButton");
            Button unregisterPrinter = RequireControl<Button>(statusBar, "UnregisterPrinterButton");

            registerPrinter.IsVisible.ShouldBeFalse();
            unregisterPrinter.IsVisible.ShouldBeTrue();

            DoubleClickPoint(window, GetCenterInWindow(portInput, window));
            window.WindowState.ShouldBe(WindowState.Normal);

            AssertPortChangeOnRestart(harness, window, portInput, toggleListener);

            DoubleClickPoint(window, GetCenterInWindow(toggleListener, window));
            window.WindowState.ShouldBe(WindowState.Normal);

            AssertPrinterToggleButtons(harness, window, registerPrinter, unregisterPrinter);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertPortChangeOnRestart(
        TestHarness harness,
        MainWindow window,
        TextBox portInput,
        Button toggleListener)
    {
        portInput.Text = string.Empty;
        ClickControl(window, portInput);
        portInput.IsFocused.ShouldBeTrue();
        window.KeyTextInput("9105");
        Dispatcher.UIThread.RunJobs();
        harness.ViewModel.PrinterStatus.PortInputText.ShouldBe("9105");
        harness.ViewModel.PrinterStatus.ListenerAddressFooterText.ShouldBe("监听地址：127.0.0.1:9100");

        ClickControl(window, toggleListener);
        harness.Listener.StopCallCount.ShouldBe(1);
        harness.Listener.IsListening.ShouldBeFalse();
        harness.ViewModel.PrinterStatus.PortInputText.ShouldBe("9105");

        ClickControl(window, toggleListener);
        harness.Listener.StartCallCount.ShouldBe(2);
        harness.Listener.LastStartedPort.ShouldBe(9105);
        harness.Listener.IsListening.ShouldBeTrue();
        harness.ViewModel.PrinterStatus.ListenerAddressFooterText.ShouldBe("监听地址：127.0.0.1:9105");
    }

    private static void AssertPrinterToggleButtons(
        TestHarness harness,
        MainWindow window,
        Button registerPrinter,
        Button unregisterPrinter)
    {
        DoubleClickPoint(window, GetCenterInWindow(unregisterPrinter, window));
        window.WindowState.ShouldBe(WindowState.Normal);
        harness.PrinterManager.UnregisterCallCount.ShouldBe(1);
        unregisterPrinter.IsVisible.ShouldBeFalse();
        registerPrinter.IsVisible.ShouldBeTrue();

        ClickControl(window, registerPrinter);
        window.WindowState.ShouldBe(WindowState.Normal);
        harness.PrinterManager.RegisterCallCount.ShouldBe(1);
        registerPrinter.IsVisible.ShouldBeFalse();
        unregisterPrinter.IsVisible.ShouldBeTrue();
    }

    [AvaloniaFact]
    public async Task PrimaryStatusToolbar_DisabledInteractiveControls_AreExcludedFromDragAndDoubleClick()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateMainWindowHarnessAsync(ct).ConfigureAwait(true);
        MainWindow window = harness.Window;

        try
        {
            PrinterStatusBarView statusBar = RequireControl<PrinterStatusBarView>(window, "PrinterStatusBarControl");
            Border primaryToolbar = RequireControl<Border>(statusBar, "PrimaryStatusToolbar");
            Button registerPrinter = RequireControl<Button>(statusBar, "RegisterPrinterButton");
            Button unregisterPrinter = RequireControl<Button>(statusBar, "UnregisterPrinterButton");

            Point emptyPoint = GetEmptyToolbarPointInWindow(statusBar, primaryToolbar, window);
            bool? observedHandled = null;
            window.AddHandler(
                InputElement.PointerPressedEvent,
                (_, args) => observedHandled = args.Handled,
                RoutingStrategies.Bubble,
                handledEventsToo: true);

            window.MouseDown(emptyPoint, MouseButton.Left);
            window.MouseUp(emptyPoint, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            observedHandled.ShouldBe(true);

            harness.ViewModel.PrinterStatus.IsBusy = true;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            unregisterPrinter.IsVisible.ShouldBeTrue();
            registerPrinter.IsVisible.ShouldBeFalse();
            AssertDisabledButtonIgnored(window, unregisterPrinter);

            harness.ViewModel.PrinterStatus.RegistrationState = PrinterRegistrationState.NotRegistered;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            registerPrinter.IsVisible.ShouldBeTrue();
            unregisterPrinter.IsVisible.ShouldBeFalse();
            AssertDisabledButtonIgnored(window, registerPrinter);
        }
        finally
        {
            harness.ViewModel.PrinterStatus.IsBusy = false;
            window.Close();
        }
    }

    private static void AssertDisabledButtonIgnored(MainWindow window, Button disabledButton)
    {
        disabledButton.IsEffectivelyEnabled.ShouldBeFalse();
        bool? observedHandled = null;
        void Handler(object? _, PointerPressedEventArgs args) => observedHandled = args.Handled;
        window.AddHandler(InputElement.PointerPressedEvent, Handler, RoutingStrategies.Bubble, handledEventsToo: true);
        try
        {
            Point buttonCenter = GetCenterInWindow(disabledButton, window);
            observedHandled = null;
            window.MouseDown(buttonCenter, MouseButton.Left);
            window.MouseUp(buttonCenter, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            observedHandled.ShouldBe(false);

            observedHandled = null;
            DoubleClickPoint(window, buttonCenter);
            observedHandled.ShouldBe(false);
            window.WindowState.ShouldBe(WindowState.Normal);
        }
        finally
        {
            window.RemoveHandler(InputElement.PointerPressedEvent, Handler);
        }
    }

    private static void AssertMaximizeRestoreTransitions(
        MainWindow window,
        Button maximizeRestoreButton,
        Path maximizeGlyph,
        Path restoreGlyph)
    {
        AssertMaximizeRestoreSync(maximizeRestoreButton, maximizeGlyph, restoreGlyph, isMaximized: false);

        ClickControl(window, maximizeRestoreButton);
        window.WindowState.ShouldBe(WindowState.Maximized);
        AssertMaximizeRestoreSync(maximizeRestoreButton, maximizeGlyph, restoreGlyph, isMaximized: true);

        ClickControl(window, maximizeRestoreButton);
        window.WindowState.ShouldBe(WindowState.Normal);
        AssertMaximizeRestoreSync(maximizeRestoreButton, maximizeGlyph, restoreGlyph, isMaximized: false);

        window.WindowState = WindowState.Maximized;
        Dispatcher.UIThread.RunJobs();
        AssertMaximizeRestoreSync(maximizeRestoreButton, maximizeGlyph, restoreGlyph, isMaximized: true);

        window.WindowState = WindowState.Normal;
        Dispatcher.UIThread.RunJobs();
        AssertMaximizeRestoreSync(maximizeRestoreButton, maximizeGlyph, restoreGlyph, isMaximized: false);
    }

    private static void AssertMaximizeRestoreSync(
        Button maximizeRestoreButton,
        Path maximizeGlyph,
        Path restoreGlyph,
        bool isMaximized)
    {
        string expectedLabel = isMaximized ? "还原" : "最大化";
        AutomationProperties.GetName(maximizeRestoreButton).ShouldBe(expectedLabel);
        ToolTip.GetTip(maximizeRestoreButton).ShouldBe(expectedLabel);
        maximizeGlyph.IsVisible.ShouldBe(!isMaximized);
        restoreGlyph.IsVisible.ShouldBe(isMaximized);
    }

    private static T RequireControl<T>(Control root, string name)
        where T : Control
    {
        T? control = root.FindControl<T>(name);
        Assert.NotNull(control);
        return control;
    }

    private static void ClickControl(Window window, Control control)
    {
        Point center = GetCenterInWindow(control, window);
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static void DoubleClickPoint(Window window, Point point)
    {
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static Point GetCenterInWindow(Control control, Window window)
    {
        Point? center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        return center.ShouldNotBeNull($"Expected control '{control.Name ?? control.GetType().Name}' to be attached to window.");
    }

    private static Point GetEmptyToolbarPointInWindow(PrinterStatusBarView statusBar, Border primaryToolbar, Window window)
    {
        Button registerPrinter = RequireControl<Button>(statusBar, "RegisterPrinterButton");
        Button unregisterPrinter = RequireControl<Button>(statusBar, "UnregisterPrinterButton");
        registerPrinter.IsVisible.ShouldNotBe(unregisterPrinter.IsVisible);
        Button activePrinterButton = registerPrinter.IsVisible ? registerPrinter : unregisterPrinter;
        Point? activeRight = activePrinterButton.TranslatePoint(new Point(activePrinterButton.Bounds.Width, activePrinterButton.Bounds.Height / 2), window);
        Point? toolbarTopLeft = primaryToolbar.TranslatePoint(new Point(0, 0), window);
        activeRight.ShouldNotBeNull();
        toolbarTopLeft.ShouldNotBeNull();

        Button? minimizeButton = statusBar.FindControl<Button>("MinimizeWindowButton");
        double rightLimit = minimizeButton is not null
            ? (minimizeButton.TranslatePoint(default, window)?.X ?? (toolbarTopLeft.Value.X + primaryToolbar.Bounds.Width))
            : toolbarTopLeft.Value.X + primaryToolbar.Bounds.Width;

        double emptyX = (activeRight.Value.X + rightLimit) / 2;
        double emptyY = toolbarTopLeft.Value.Y + (primaryToolbar.Bounds.Height / 2);

        emptyX.ShouldBeGreaterThan(activeRight.Value.X + 4);
        emptyX.ShouldBeLessThan(rightLimit - 4);
        return new Point(emptyX, emptyY);
    }

    private static bool IsInteractiveControlOrDescendant(Visual visual)
    {
        for (Visual? current = visual; current is not null; current = current.GetVisualParent())
        {
            if (current is Button or TextBox or ComboBox or ToggleButton or SelectingItemsControl or RangeBase)
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<TestHarness> CreateMainWindowHarnessAsync(CancellationToken ct)
    {
        var listener = new StubListener();
        var printerManager = new StubWindowsPrinterManager();
        var vm = new MainWindowViewModel(
            new StubJobRepository(),
            new StubSettingsStore(),
            new StubPipeline(),
            listener,
            new StubGhostscriptLocator(),
            printerManager,
            new StubFileDialogService(),
            NullLogger<MainWindowViewModel>.Instance);

        await vm.InitializeAsync(ct).ConfigureAwait(true);

        var window = new MainWindow
        {
            DataContext = vm,
            Width = 1280,
            Height = 800,
        };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        return new TestHarness(vm, window, listener, printerManager);
    }

    private sealed class TestHarness(
        MainWindowViewModel viewModel,
        MainWindow window,
        StubListener listener,
        StubWindowsPrinterManager printerManager) : IAsyncDisposable
    {
        public MainWindowViewModel ViewModel { get; } = viewModel;
        public MainWindow Window { get; } = window;
        public StubListener Listener { get; } = listener;
        public StubWindowsPrinterManager PrinterManager { get; } = printerManager;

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

    private sealed class StubListener : IRawTcpPrintListener
    {
        private bool _isListening;
        private int _boundPort;

        public int StartCallCount { get; private set; }
        public int StopCallCount { get; private set; }
        public int LastStartedPort { get; private set; }

        public bool IsListening => _isListening;
        public int BoundPort => _boundPort;
        public string? LastError => null;
        public long BufferedChunkCount => 0;

        public event EventHandler? StateChanged;
        public event EventHandler? ChunkBuffered { add { _ = value; } remove { _ = value; } }
        public event EventHandler<FrameRejectedEventArgs>? FrameRejected { add { _ = value; } remove { _ = value; } }

        public Task<ListenerStartResult> StartAsync(int port, int idleFrameTimeoutMs, long maxPayloadBytes, CancellationToken cancellationToken = default)
        {
            StartCallCount++;
            LastStartedPort = port;
            _isListening = true;
            _boundPort = port;
            StateChanged?.Invoke(this, EventArgs.Empty);
            return Task.FromResult(new ListenerStartResult(true, BoundPort: port));
        }

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            StopCallCount++;
            _isListening = false;
            _boundPort = 0;
            StateChanged?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        public Task UpdateFramingAsync(int idleFrameTimeoutMs, long maxPayloadBytes, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubGhostscriptLocator : IGhostscriptPathLocator
    {
        public string? ResolvePath(string? configuredPath) => @"C:\tools\gs\bin\gswin64c.exe";
    }

    private sealed class StubWindowsPrinterManager : IWindowsPrinterManager
    {
        public int RegisterCallCount { get; private set; }
        public int UnregisterCallCount { get; private set; }

        public Task<AdminTaskResult> GetStatusAsync(string printerName, int port, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminTaskResult(true, null, "Registered", PrinterRegistrationState.Registered));

        public Task<AdminTaskResult> RegisterPrinterAsync(string printerName, int port, CancellationToken cancellationToken = default)
        {
            RegisterCallCount++;
            return Task.FromResult(new AdminTaskResult(true, null, "Registered", PrinterRegistrationState.Registered));
        }

        public Task<AdminTaskResult> UnregisterPrinterAsync(string printerName, int port, CancellationToken cancellationToken = default)
        {
            UnregisterCallCount++;
            return Task.FromResult(new AdminTaskResult(true, null, "Not Registered", PrinterRegistrationState.NotRegistered));
        }
    }

    private sealed class StubFileDialogService : IFileDialogService
    {
        public Task<string?> PickSaveFileAsync(string title, string suggestedFileName, string extensionFilterName, string extension, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickExecutableFileAsync(string title, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
