using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using SkiaSharp;
using Xunit;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.UI.ComponentTests.Harness;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;
using YesVirtualPrinter.UI.Views;

namespace YesVirtualPrinter.UI.ComponentTests.Views.MainWindowTests;

public sealed class WorkbenchBoundaryProbeTests
{
    [AvaloniaFact]
    public async Task Probe_MinWindow1024x640_AllBannersAndZplValidationWith100Jobs_NoOverlapOrOverflow()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var tempDir = new TempDirectoryScope("probe-min-1024x640");
        IReadOnlyList<PrintJob> jobs = await CreateJobsAsync(tempDir, count: 100, ct).ConfigureAwait(true);

        const string veryLongListenerError =
            "Port 9100 failed to bind on 127.0.0.1 because another spooler service instance is holding exclusive socket ownership across adapter loopback interface; verify TCP port availability and retry binding immediately, or configure an alternate loopback TCP port in the command strip above. Diagnostic details: WSAEADDRINUSE (10048) on 127.0.0.1:9100; ensure no competing virtual printer daemon, port monitor, or legacy raw print relay is bound to loopback port 9100.";
        await using MainWindowViewModel vm = CreateViewModel(
            new StubJobRepository(jobs),
            new StubListener(new ListenerStartResult(false, "PORT_IN_USE", veryLongListenerError)),
            ghostscriptPath: null);

        await vm.InitializeAsync(ct).ConfigureAwait(true);
        vm.SelectedJob = vm.Jobs.First(j => j.Protocol == DetectedProtocol.Zpl);
        vm.ReRenderPanel.ZplWidthInchesText = "99.99";
        vm.ReRenderPanel.ZplHeightInchesText = "99.99";
        await vm.PrinterStatus.UnregisterPrinterCommand.ExecuteAsync(null).ConfigureAwait(true);

        MainWindow window = CreateShownWindow(vm, 1024, 640);
        try
        {
            AssertAllBannersAndCol4AtMinSize(window);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Probe_MainWindowWith316LeftPaneAt1024_100PagePreviewToolbarDoesNotClip()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var tempDir = new TempDirectoryScope("probe-mainwindow-340-preview");
        IReadOnlyList<PrintJob> jobs = await CreateJobsAsync(tempDir, count: 5, ct, pageCount: 100).ConfigureAwait(true);
        await using MainWindowViewModel vm = CreateViewModel(
            new StubJobRepository(jobs),
            new StubListener(new ListenerStartResult(true, BoundPort: 9100)),
            ghostscriptPath: @"C:\tools\gs\bin\gswin64c.exe");

        await vm.InitializeAsync(ct).ConfigureAwait(true);
        MainWindow window = CreateShownWindow(vm, 1024, 640);
        try
        {
            Border jobQueuePane = window.FindControl<Border>("JobQueuePane").ShouldNotBeNull();
            Grid workbenchGrid = (Grid)jobQueuePane.Parent!;
            workbenchGrid.ColumnDefinitions[0].Width = new GridLength(316, GridUnitType.Pixel);

            PreviewCanvasView preview = window.FindControl<PreviewCanvasView>("PreviewCanvasControl").ShouldNotBeNull();
            for (int i = 0; i < 99; i++)
            {
                vm.PreviewCanvas.NextPageCommand.Execute(null);
            }

            for (int i = 0; i < 12; i++)
            {
                vm.PreviewCanvas.ZoomInCommand.Execute(null);
            }

            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            preview.Bounds.Width.ShouldBeGreaterThanOrEqualTo(339.5);
            AssertPreviewToolbarNotClipped(preview, window);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Probe_MainWindowVerticalSplitterDraggedAt1280ThenResizedTo1024_NoOverlap()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var tempDir = new TempDirectoryScope("probe-vsplitter-resize");
        IReadOnlyList<PrintJob> jobs = await CreateJobsAsync(tempDir, count: 5, ct).ConfigureAwait(true);
        await using MainWindowViewModel vm = CreateViewModel(
            new StubJobRepository(jobs),
            new StubListener(new ListenerStartResult(true, BoundPort: 9100)),
            ghostscriptPath: @"C:\tools\gs\bin\gswin64c.exe");

        await vm.InitializeAsync(ct).ConfigureAwait(true);
        MainWindow window = CreateShownWindow(vm, 1280, 800);
        try
        {
            ReRenderPanelView reRenderPanel = window.FindControl<ReRenderPanelView>("ReRenderPanelControl").ShouldNotBeNull();
            Grid col4Grid = (Grid)reRenderPanel.Parent!;
            col4Grid.RowDefinitions[0].Height = new GridLength(460, GridUnitType.Pixel);
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            AssertAllCorePanesValid(window);

            window.Width = 1024;
            window.Height = 640;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            AssertAllCorePanesValid(window);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Probe_MainWindowSplitterWidenedAt1280ThenResizedTo1024_NoOverflow()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var tempDir = new TempDirectoryScope("probe-splitter-resize");
        IReadOnlyList<PrintJob> jobs = await CreateJobsAsync(tempDir, count: 5, ct).ConfigureAwait(true);
        await using MainWindowViewModel vm = CreateViewModel(
            new StubJobRepository(jobs),
            new StubListener(new ListenerStartResult(true, BoundPort: 9100)),
            ghostscriptPath: @"C:\tools\gs\bin\gswin64c.exe");

        await vm.InitializeAsync(ct).ConfigureAwait(true);
        MainWindow window = CreateShownWindow(vm, 1280, 800);
        try
        {
            Border jobQueuePane = window.FindControl<Border>("JobQueuePane").ShouldNotBeNull();
            Grid workbenchGrid = (Grid)jobQueuePane.Parent!;
            workbenchGrid.ColumnDefinitions[0].Width = new GridLength(340, GridUnitType.Pixel);
            workbenchGrid.ColumnDefinitions[4].Width = new GridLength(440, GridUnitType.Pixel);
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            AssertAllCorePanesValid(window);

            window.Width = 1024;
            window.Height = 640;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            AssertAllCorePanesValid(window);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Probe_LongGhostscriptPathAndLongUnbrokenAlert_DoesNotClipOrOverflowAt1024x640()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var tempDir = new TempDirectoryScope("probe-long-gs");
        IReadOnlyList<PrintJob> jobs = await CreateJobsAsync(tempDir, count: 5, ct).ConfigureAwait(true);

        const string longGsPath =
            @"C:\ProgramFiles\CustomOrganization\SubdirectoryLayerOne\SubdirectoryLayerTwo\SubdirectoryLayerThree\SubdirectoryLayerFour\ArtifexSoftware\Ghostscript\gs10.04.0\bin\gswin64c_custom_build_enterprise_edition_x64.exe";
        string longAlert = string.Concat(new string('A', 220), "_ALERT_TAIL");

        await using MainWindowViewModel vm = CreateViewModel(
            new StubJobRepository(jobs),
            new StubListener(new ListenerStartResult(false, "ERR", longAlert)),
            ghostscriptPath: longGsPath);

        await vm.InitializeAsync(ct).ConfigureAwait(true);
        MainWindow window = CreateShownWindow(vm, 1024, 640);
        try
        {
            PrinterStatusBarView statusBar = window.FindControl<PrinterStatusBarView>("PrinterStatusBarControl").ShouldNotBeNull();
            Border alertBanner = window.FindControl<Border>("AlertBanner").ShouldNotBeNull();
            TextBlock alertText = window.FindControl<TextBlock>("AlertBannerText").ShouldNotBeNull();
            Button dismissBtn = window.FindControl<Button>("DismissAlertButton").ShouldNotBeNull();
            Border footer = window.FindControl<Border>("WorkbenchStatusFooter").ShouldNotBeNull();

            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(statusBar, window);
            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(alertBanner, window);
            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(footer, window);
            LayoutGeometryAssert.ControlsAreNotClipped(alertBanner, alertText, dismissBtn);
            LayoutGeometryAssert.ControlsDoNotOverlap(window, alertText, dismissBtn);
            LayoutGeometryAssert.ControlsDoNotOverlap(window, statusBar, alertBanner, footer);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Probe_ResizeCycleProtocolSwitchAndRapidSelection_MaintainsValidGeometryAndState()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var tempDir = new TempDirectoryScope("probe-resize-switch");
        IReadOnlyList<PrintJob> jobs = await CreateJobsAsync(tempDir, count: 100, ct).ConfigureAwait(true);

        await using MainWindowViewModel vm = CreateViewModel(
            new StubJobRepository(jobs),
            new StubListener(new ListenerStartResult(true, BoundPort: 9100)),
            ghostscriptPath: @"C:\tools\gs\bin\gswin64c.exe");

        await vm.InitializeAsync(ct).ConfigureAwait(true);
        MainWindow window = CreateShownWindow(vm, 1280, 800);
        try
        {
            ExerciseResizeAndProtocolTransitions(window, vm);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Probe_PreviewCanvasAtMinWidth340With100PagesAnd400Zoom_ToolbarDoesNotClip()
    {
        using var tempDir = new TempDirectoryScope("probe-preview-340");
        CancellationToken ct = TestContext.Current.CancellationToken;
        List<string> pagePaths = await CreateRepeatedPagePathsAsync(tempDir, 100, ct).ConfigureAwait(true);

        using var vm = new PreviewCanvasViewModel();
        vm.LoadPages(pagePaths);
        for (int i = 0; i < 99; i++)
        {
            vm.NextPageCommand.Execute(null);
        }

        for (int i = 0; i < 12; i++)
        {
            vm.ZoomInCommand.Execute(null);
        }

        var view = new PreviewCanvasView { DataContext = vm };
        var window = new Window { Width = 340, Height = 400, Content = view };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            AssertPreviewToolbarAtMinWidth(view, window);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertAllBannersAndCol4AtMinSize(MainWindow window)
    {
        PrinterStatusBarView statusBar = window.FindControl<PrinterStatusBarView>("PrinterStatusBarControl").ShouldNotBeNull();
        Border alertBanner = window.FindControl<Border>("AlertBanner").ShouldNotBeNull();
        Border jobQueuePane = window.FindControl<Border>("JobQueuePane").ShouldNotBeNull();
        PreviewCanvasView previewCanvas = window.FindControl<PreviewCanvasView>("PreviewCanvasControl").ShouldNotBeNull();
        ReRenderPanelView reRenderPanel = window.FindControl<ReRenderPanelView>("ReRenderPanelControl").ShouldNotBeNull();
        RawPayloadInspectorView rawPayload = window.FindControl<RawPayloadInspectorView>("RawPayloadControl").ShouldNotBeNull();
        Border footer = window.FindControl<Border>("WorkbenchStatusFooter").ShouldNotBeNull();

        reRenderPanel.FindControl<StackPanel>("ZplOptionsPanel").ShouldNotBeNull().IsVisible.ShouldBeTrue();
        reRenderPanel.FindControl<TextBlock>("ValidationErrorText").ShouldNotBeNull().IsVisible.ShouldBeTrue();
        alertBanner.IsVisible.ShouldBeTrue();

        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(statusBar, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(alertBanner, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(jobQueuePane, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(previewCanvas, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(reRenderPanel, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(rawPayload, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(footer, window);

        LayoutGeometryAssert.ControlsDoNotOverlap(
            window,
            statusBar,
            alertBanner,
            jobQueuePane,
            previewCanvas,
            reRenderPanel,
            rawPayload,
            footer);

        Border inspectorFooter = rawPayload.FindControl<Border>("InspectorActionFooter").ShouldNotBeNull();
        TextBox payloadBox = rawPayload.FindControl<TextBox>("PayloadContentTextBox").ShouldNotBeNull();
        LayoutGeometryAssert.ControlsAreNotClipped(rawPayload, payloadBox, inspectorFooter);
        LayoutGeometryAssert.ControlsDoNotOverlap(window, payloadBox, inspectorFooter);
    }

    private static void ExerciseResizeAndProtocolTransitions(MainWindow window, MainWindowViewModel vm)
    {
        (int W, int H)[] sizes = [(1280, 800), (1024, 640), (1920, 1080), (1024, 640)];
        DetectedProtocol[] protocols =
        [
            DetectedProtocol.Zpl,
            DetectedProtocol.PostScript,
            DetectedProtocol.EscPos,
            DetectedProtocol.Cpcl,
            DetectedProtocol.PlainText,
        ];

        RawPayloadInspectorView inspector = window.FindControl<RawPayloadInspectorView>("RawPayloadControl").ShouldNotBeNull();
        RadioButton hexRadio = inspector.FindControl<RadioButton>("HexModeRadio").ShouldNotBeNull();
        RadioButton textRadio = inspector.FindControl<RadioButton>("TextModeRadio").ShouldNotBeNull();

        foreach ((int w, int h) in sizes)
        {
            window.Width = w;
            window.Height = h;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            foreach (DetectedProtocol protocol in protocols)
            {
                vm.SelectedJob = vm.Jobs.First(j => j.Protocol == protocol);
                ToggleModesAndAssert(window, hexRadio, textRadio);
            }

            for (int i = 0; i < 10; i++)
            {
                vm.SelectedJob = vm.Jobs[i * 5];
                vm.SelectedJob = null;
            }

            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            vm.SelectedJob.ShouldBeNull();
            vm.ReRenderPanel.HasJob.ShouldBeFalse();
            vm.RawPayload.HasPayload.ShouldBeFalse();
            AssertAllCorePanesValid(window);
        }
    }

    private static void ToggleModesAndAssert(MainWindow window, RadioButton hexRadio, RadioButton textRadio)
    {
        hexRadio.IsChecked = false;
        textRadio.IsChecked = true;
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        AssertAllCorePanesValid(window);

        textRadio.IsChecked = false;
        hexRadio.IsChecked = true;
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        AssertAllCorePanesValid(window);
    }

    private static void AssertPreviewToolbarNotClipped(PreviewCanvasView view, Window window)
    {
        Button zoomOut = view.FindControl<Button>("ZoomOutButton").ShouldNotBeNull();
        TextBlock zoomText = view.FindControl<TextBlock>("ZoomIndicatorText").ShouldNotBeNull();
        Button zoomIn = view.FindControl<Button>("ZoomInButton").ShouldNotBeNull();
        Button fitBtn = view.FindControl<Button>("FitWindowButton").ShouldNotBeNull();
        Button prevBtn = view.FindControl<Button>("PrevPageButton").ShouldNotBeNull();
        TextBlock pageText = view.FindControl<TextBlock>("PageIndicatorText").ShouldNotBeNull();
        Button nextBtn = view.FindControl<Button>("NextPageButton").ShouldNotBeNull();

        LayoutGeometryAssert.ControlsAreNotClipped(
            view,
            zoomOut,
            zoomText,
            zoomIn,
            fitBtn,
            prevBtn,
            pageText,
            nextBtn);

        LayoutGeometryAssert.ControlsDoNotOverlap(
            window,
            zoomOut,
            zoomText,
            zoomIn,
            fitBtn,
            prevBtn,
            pageText,
            nextBtn);
    }

    private static void AssertPreviewToolbarAtMinWidth(PreviewCanvasView view, Window window)
    {
        Button zoomOut = view.FindControl<Button>("ZoomOutButton").ShouldNotBeNull();
        TextBlock zoomText = view.FindControl<TextBlock>("ZoomIndicatorText").ShouldNotBeNull();
        Button zoomIn = view.FindControl<Button>("ZoomInButton").ShouldNotBeNull();
        Button fitBtn = view.FindControl<Button>("FitWindowButton").ShouldNotBeNull();
        Button prevBtn = view.FindControl<Button>("PrevPageButton").ShouldNotBeNull();
        TextBlock pageText = view.FindControl<TextBlock>("PageIndicatorText").ShouldNotBeNull();
        Button nextBtn = view.FindControl<Button>("NextPageButton").ShouldNotBeNull();

        zoomText.Text.ShouldBe("400%");
        pageText.Text.ShouldBe("100 / 100");

        LayoutGeometryAssert.ControlsAreNotClipped(
            view,
            zoomOut,
            zoomText,
            zoomIn,
            fitBtn,
            prevBtn,
            pageText,
            nextBtn);

        LayoutGeometryAssert.ControlsDoNotOverlap(
            window,
            zoomOut,
            zoomText,
            zoomIn,
            fitBtn,
            prevBtn,
            pageText,
            nextBtn);
    }

    private static MainWindow CreateShownWindow(MainWindowViewModel vm, int width, int height)
    {
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void AssertAllCorePanesValid(MainWindow window)
    {
        PrinterStatusBarView statusBar = window.FindControl<PrinterStatusBarView>("PrinterStatusBarControl").ShouldNotBeNull();
        Border jobQueuePane = window.FindControl<Border>("JobQueuePane").ShouldNotBeNull();
        PreviewCanvasView previewCanvas = window.FindControl<PreviewCanvasView>("PreviewCanvasControl").ShouldNotBeNull();
        ReRenderPanelView reRenderPanel = window.FindControl<ReRenderPanelView>("ReRenderPanelControl").ShouldNotBeNull();
        RawPayloadInspectorView rawPayload = window.FindControl<RawPayloadInspectorView>("RawPayloadControl").ShouldNotBeNull();
        Border footer = window.FindControl<Border>("WorkbenchStatusFooter").ShouldNotBeNull();

        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(statusBar, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(jobQueuePane, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(previewCanvas, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(reRenderPanel, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(rawPayload, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(footer, window);

        LayoutGeometryAssert.ControlsDoNotOverlap(
            window,
            statusBar,
            jobQueuePane,
            previewCanvas,
            reRenderPanel,
            rawPayload,
            footer);
    }

    private static async Task<List<string>> CreateRepeatedPagePathsAsync(TempDirectoryScope tempDir, int count, CancellationToken ct)
    {
        List<string> pagePaths = new(count);
        string first = tempDir.GetPath("p_0.png");
        await CreatePngFileAsync(first, 100, 100, ct).ConfigureAwait(false);
        pagePaths.Add(first);
        for (int i = 1; i < count; i++)
        {
            string copy = tempDir.GetPath($"p_{i}.png");
            File.Copy(first, copy);
            pagePaths.Add(copy);
        }

        return pagePaths;
    }

    private static async Task<IReadOnlyList<PrintJob>> CreateJobsAsync(
        TempDirectoryScope tempDir,
        int count,
        CancellationToken ct,
        int pageCount = 1)
    {
        string pngPath = tempDir.GetPath("sample.png");
        await CreatePngFileAsync(pngPath, 160, 200, ct).ConfigureAwait(false);
        string prnPath = tempDir.GetPath("sample.prn");
        await File.WriteAllBytesAsync(prnPath, "^XA^FO10,10^FDTEST^FS^XZ"u8.ToArray(), ct).ConfigureAwait(false);

        DetectedProtocol[] protocols =
        [
            DetectedProtocol.Zpl,
            DetectedProtocol.PostScript,
            DetectedProtocol.EscPos,
            DetectedProtocol.Cpcl,
            DetectedProtocol.PlainText,
        ];

        DateTimeOffset now = new(2026, 12, 29, 6, 30, 0, TimeSpan.Zero);
        List<PrintJob> jobs = new(count);
        for (int i = 0; i < count; i++)
        {
            Guid id = Guid.NewGuid();
            DetectedProtocol protocol = protocols[i % protocols.Length];
            List<RenderedPage> pages = new(pageCount);
            for (int p = 0; p < pageCount; p++)
            {
                pages.Add(new RenderedPage(id, p, pngPath, 160, 200));
            }

            jobs.Add(new PrintJob
            {
                Id = id,
                SequenceNumber = count - i,
                ReceivedAtUtc = now.AddSeconds(-i * 15),
                Protocol = protocol,
                Status = PrintJobStatus.Succeeded,
                PayloadByteLength = 1024 + i,
                RawPayloadPath = prnPath,
                PageCount = pageCount,
                RenderParameters = new RenderParameters
                {
                    Dpi = 203,
                    ZplWidthInches = 4.0,
                    ZplHeightInches = 6.0,
                    EscPosPaperWidthMm = 80,
                    CpclWidthDotsOverride = 576,
                    TextEncodingName = "UTF-8",
                },
                Pages = pages,
            });
        }

        return jobs;
    }

    private static async Task CreatePngFileAsync(string path, int width, int height, CancellationToken ct)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        await File.WriteAllBytesAsync(path, data.ToArray(), ct).ConfigureAwait(false);
    }

    private static MainWindowViewModel CreateViewModel(
        IJobRepository repository,
        IRawTcpPrintListener listener,
        string? ghostscriptPath)
    {
        return new MainWindowViewModel(
            repository,
            new StubSettingsStore(),
            new StubPipeline(),
            listener,
            new StubGhostscriptLocator(ghostscriptPath),
            new StubWindowsPrinterManager(),
            new StubFileDialogService(),
            NullLogger<MainWindowViewModel>.Instance);
    }

    private sealed class StubJobRepository(IReadOnlyList<PrintJob> jobs) : IJobRepository
    {
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<PrintJob> CreateQueuedJobAsync(Guid jobId, DateTimeOffset receivedAtUtc, DetectedProtocol protocol, byte[] rawPayload, RenderParameters renderParameters, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateJobRenderingAsync(Guid jobId, RenderParameters renderParameters, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateJobResultAsync(Guid jobId, PrintJobStatus status, IReadOnlyList<RenderedPage> pages, string? errorCode, string? errorMessage, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<PrintJob?> GetJobAsync(Guid jobId, CancellationToken cancellationToken = default) => Task.FromResult(jobs.FirstOrDefault(j => j.Id == jobId));
        public Task<IReadOnlyList<PrintJob>> ListJobsAsync(int limit = 100, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<PrintJob>>([.. jobs.Take(limit)]);
        public Task<byte[]> ReadRawPayloadAsync(Guid jobId, CancellationToken cancellationToken = default) => Task.FromResult("^XA^FO10,10^FDTEST^FS^XZ"u8.ToArray());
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

    private sealed class StubWindowsPrinterManager : IWindowsPrinterManager
    {
        public Task<AdminTaskResult> GetStatusAsync(string printerName, int port, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminTaskResult(true, null, "Registered", PrinterRegistrationState.Registered));
        public Task<AdminTaskResult> RegisterPrinterAsync(string printerName, int port, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminTaskResult(true, null, "Registered", PrinterRegistrationState.Registered));
        public Task<AdminTaskResult> UnregisterPrinterAsync(string printerName, int port, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminTaskResult(false, "ADMIN_FAILED", "Very long simulated Windows Spooler unregistration failure diagnostic message describing elevated process exit code 5 access denied across print subsystem. Additional troubleshooting detail: check Group Policy Protected Print Mode, verify spooler service is running, and ensure port 9100 is unbound before retrying registration.", PrinterRegistrationState.Error));
    }

    private sealed class StubFileDialogService : IFileDialogService
    {
        public Task<string?> PickSaveFileAsync(string title, string suggestedFileName, string extensionFilterName, string extension, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickExecutableFileAsync(string title, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
