using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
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

public sealed class WorkbenchVisualRenderTests
{
    private const string SampleZplPayload =
        "^XA\n"
        + "^PW812\n"
        + "^LL1218\n"
        + "^FO40,40^GB732,1138,4^FS\n"
        + "^FO70,80^A0N,48,48^FDYES VIRTUAL PRINTER^FS\n"
        + "^FO70,150^A0N,28,28^FDORDER #YVP-2026-104  |  EXPRESS^FS\n"
        + "^FO70,220^BY3^BCN,120,Y,N,N^FD0000000000000000000000^FS\n"
        + "^FO70,400^A0N,24,24^FDTO: EXAMPLE LOGISTICS HUB (BAY 01)^FS\n"
        + "^XZ\n";

    [AvaloniaFact]
    public async Task MainWindow_TypicalPopulatedWorkbench_RendersDistinctRegionsWithoutOverlapOrClipping()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var tempDir = new TempDirectoryScope("ui-workbench-visual-typical");
        IReadOnlyList<PrintJob> jobs = await CreatePopulatedJobsAsync(tempDir, ct).ConfigureAwait(true);
        await using MainWindowViewModel vm = CreateViewModel(
            new StubJobRepository(jobs),
            new StubListener(new ListenerStartResult(true, BoundPort: 9100)),
            @"C:\tools\gs\bin\gswin64c.exe");

        await vm.InitializeAsync(ct).ConfigureAwait(true);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            AssertCoreWorkbenchGeometry(window, expectAlertBanner: false);
            AssertKeyActionButtonsNotClipped(window);

            WriteableBitmap frame = window.CaptureRenderedFrame().ShouldNotBeNull();
            frame.PixelSize.Width.ShouldBeGreaterThanOrEqualTo(1280);
            frame.PixelSize.Height.ShouldBeGreaterThanOrEqualTo(800);
            AssertFrameHasRegionVariance(frame);

            string savedPath = await SaveFrameAsync(frame, tempDir, "workbench_typical_1280x800.png", ct).ConfigureAwait(true);
            savedPath.ShouldExistAsNonEmptyFile();
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MainWindow_ActiveAlertAndMissingGhostscript_RendersWithoutOverlapAtDesktopSizes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var tempDir = new TempDirectoryScope("ui-workbench-visual-alert");
        IReadOnlyList<PrintJob> jobs = await CreatePopulatedJobsAsync(tempDir, ct).ConfigureAwait(true);
        await using MainWindowViewModel vm = CreateViewModel(
            new StubJobRepository(jobs),
            new StubListener(new ListenerStartResult(false, "PORT_IN_USE", "Port 9100 is already bound by another application. Update port or stop conflicting process.")),
            ghostscriptPath: null);

        await vm.InitializeAsync(ct).ConfigureAwait(true);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            AssertAlertAndGhostscriptGeometry(window);

            WriteableBitmap frame = window.CaptureRenderedFrame().ShouldNotBeNull();
            frame.PixelSize.Width.ShouldBeGreaterThanOrEqualTo(1280);
            frame.PixelSize.Height.ShouldBeGreaterThanOrEqualTo(800);
            AssertFrameHasRegionVariance(frame);

            string savedPath = await SaveFrameAsync(frame, tempDir, "workbench_alert_gs_1280x800.png", ct).ConfigureAwait(true);
            savedPath.ShouldExistAsNonEmptyFile();

            window.Width = 1024;
            window.Height = 680;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            AssertAlertAndGhostscriptGeometry(window);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertAlertAndGhostscriptGeometry(MainWindow window)
    {
        AssertCoreWorkbenchGeometry(window, expectAlertBanner: true);

        PrinterStatusBarView statusBar = window.FindControl<PrinterStatusBarView>("PrinterStatusBarControl").ShouldNotBeNull();
        StackPanel guidancePanel = statusBar.FindControl<StackPanel>("GhostscriptGuidancePanel").ShouldNotBeNull();
        Button selectGsButton = statusBar.FindControl<Button>("SelectGhostscriptButton").ShouldNotBeNull();
        Border alertBanner = window.FindControl<Border>("AlertBanner").ShouldNotBeNull();
        TextBlock alertText = window.FindControl<TextBlock>("AlertBannerText").ShouldNotBeNull();
        Button dismissButton = window.FindControl<Button>("DismissAlertButton").ShouldNotBeNull();

        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(guidancePanel, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(selectGsButton, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(dismissButton, window);

        LayoutGeometryAssert.ControlsAreNotClipped(statusBar, guidancePanel, selectGsButton);
        LayoutGeometryAssert.ControlsAreNotClipped(alertBanner, alertText, dismissButton);
        LayoutGeometryAssert.ControlsDoNotOverlap(window, alertText, dismissButton);
    }

    private static void AssertCoreWorkbenchGeometry(MainWindow window, bool expectAlertBanner)
    {
        PrinterStatusBarView statusBar = window.FindControl<PrinterStatusBarView>("PrinterStatusBarControl").ShouldNotBeNull();
        Border alertBanner = window.FindControl<Border>("AlertBanner").ShouldNotBeNull();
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

        if (expectAlertBanner)
        {
            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(alertBanner, window);
            LayoutGeometryAssert.ControlsDoNotOverlap(
                window,
                statusBar,
                alertBanner,
                jobQueuePane,
                previewCanvas,
                reRenderPanel,
                rawPayload,
                footer);
        }
        else
        {
            alertBanner.IsVisible.ShouldBeFalse();
            LayoutGeometryAssert.ControlsDoNotOverlap(
                window,
                statusBar,
                jobQueuePane,
                previewCanvas,
                reRenderPanel,
                rawPayload,
                footer);
        }
    }

    private static void AssertKeyActionButtonsNotClipped(MainWindow window)
    {
        PrinterStatusBarView statusBar = window.FindControl<PrinterStatusBarView>("PrinterStatusBarControl").ShouldNotBeNull();
        PreviewCanvasView preview = window.FindControl<PreviewCanvasView>("PreviewCanvasControl").ShouldNotBeNull();
        ReRenderPanelView reRender = window.FindControl<ReRenderPanelView>("ReRenderPanelControl").ShouldNotBeNull();
        RawPayloadInspectorView inspector = window.FindControl<RawPayloadInspectorView>("RawPayloadControl").ShouldNotBeNull();

        statusBar.FindControl<Button>("ApplyPortButton").ShouldBeNull();
        Button registerButton = statusBar.FindControl<Button>("RegisterPrinterButton").ShouldNotBeNull();
        Button unregisterButton = statusBar.FindControl<Button>("UnregisterPrinterButton").ShouldNotBeNull();
        registerButton.IsVisible.ShouldNotBe(unregisterButton.IsVisible);
        Button activePrinterButton = registerButton.IsVisible ? registerButton : unregisterButton;

        LayoutGeometryAssert.ControlsAreNotClipped(
            statusBar,
            statusBar.FindControl<Button>("ToggleListenerButton").ShouldNotBeNull(),
            activePrinterButton);

        LayoutGeometryAssert.ControlsAreNotClipped(
            preview,
            preview.FindControl<Button>("ZoomOutButton").ShouldNotBeNull(),
            preview.FindControl<Button>("ZoomInButton").ShouldNotBeNull(),
            preview.FindControl<Button>("FitWindowButton").ShouldNotBeNull(),
            preview.FindControl<Button>("PrevPageButton").ShouldNotBeNull(),
            preview.FindControl<Button>("NextPageButton").ShouldNotBeNull());

        LayoutGeometryAssert.ControlsAreNotClipped(
            reRender,
            reRender.FindControl<Button>("ReRenderButton").ShouldNotBeNull());

        LayoutGeometryAssert.ControlsAreNotClipped(
            inspector,
            inspector.FindControl<Button>("ReplayButton").ShouldNotBeNull(),
            inspector.FindControl<Button>("ExportPngButton").ShouldNotBeNull(),
            inspector.FindControl<Button>("ExportPrnButton").ShouldNotBeNull());
    }

    private static void AssertFrameHasRegionVariance(WriteableBitmap frame)
    {
        using ILockedFramebuffer fb = frame.Lock();
        byte[] buffer = new byte[fb.RowBytes * fb.Size.Height];
        Marshal.Copy(fb.Address, buffer, 0, buffer.Length);

        AssertRegionHasDistinctColors(buffer, fb.RowBytes, 10, 4, 1270, 34, "top status bar");
        AssertRegionHasDistinctColors(buffer, fb.RowBytes, 10, 90, 240, 740, "left job queue");
        AssertRegionHasDistinctColors(buffer, fb.RowBytes, 280, 90, 900, 740, "center preview well");
        AssertRegionHasDistinctColors(buffer, fb.RowBytes, 940, 90, 1265, 740, "right inspector");
    }

    private static void AssertRegionHasDistinctColors(
        byte[] pixels,
        int rowBytes,
        int x1,
        int y1,
        int x2,
        int y2,
        string regionName)
    {
        var distinctColors = new HashSet<uint>();
        for (int y = y1; y < y2; y += 3)
        {
            int rowStart = y * rowBytes;
            for (int x = x1; x < x2; x += 3)
            {
                int idx = rowStart + (x * 4);
                uint color = BitConverter.ToUInt32(pixels, idx);
                distinctColors.Add(color);
                if (distinctColors.Count >= 4)
                {
                    return;
                }
            }
        }

        distinctColors.Count.ShouldBeGreaterThanOrEqualTo(3, $"Expected non-blank pixel variance in {regionName}.");
    }

    private static async Task<string> SaveFrameAsync(
        WriteableBitmap frame,
        TempDirectoryScope tempDir,
        string fileName,
        CancellationToken ct)
    {
        string? outputDir = Environment.GetEnvironmentVariable("YVP_SCREENSHOT_DIR");
        string targetPath;
        if (!string.IsNullOrWhiteSpace(outputDir))
        {
            Directory.CreateDirectory(outputDir);
            targetPath = Path.Combine(outputDir, fileName);
        }
        else
        {
            targetPath = tempDir.GetPath(fileName);
        }

        using var ms = new MemoryStream();
        frame.Save(ms, new PngBitmapEncoderOptions());
        await File.WriteAllBytesAsync(targetPath, ms.ToArray(), ct).ConfigureAwait(false);
        return targetPath;
    }

    private static async Task<IReadOnlyList<PrintJob>> CreatePopulatedJobsAsync(TempDirectoryScope tempDir, CancellationToken ct)
    {
        DateTimeOffset now = new(2026, 12, 29, 6, 30, 0, TimeSpan.Zero);
        Guid job104Id = Guid.NewGuid();
        string prnPath = tempDir.GetPath("job_104.prn");
        byte[] prnBytes = Encoding.UTF8.GetBytes(SampleZplPayload);
        await File.WriteAllBytesAsync(prnPath, prnBytes, ct).ConfigureAwait(false);

        string pngPath = tempDir.GetPath("job_104_page_1.png");
        await CreateShippingLabelPngAsync(pngPath, 420, 560, ct).ConfigureAwait(false);

        return
        [
            new PrintJob
            {
                Id = job104Id,
                SequenceNumber = 104,
                ReceivedAtUtc = now,
                Protocol = DetectedProtocol.Zpl,
                Status = PrintJobStatus.Succeeded,
                PayloadByteLength = prnBytes.Length,
                RawPayloadPath = prnPath,
                PageCount = 1,
                RenderParameters = new RenderParameters { Dpi = 203, ZplWidthInches = 4.0, ZplHeightInches = 6.0, TextEncodingName = "UTF-8" },
                Pages = [new RenderedPage(job104Id, 0, pngPath, 420, 560)],
            },
            CreateSummaryJob(103, now.AddMinutes(-1), DetectedProtocol.PostScript, PrintJobStatus.Succeeded, 48_320, 2),
            CreateSummaryJob(102, now.AddMinutes(-3), DetectedProtocol.EscPos, PrintJobStatus.Succeeded, 1_120, 1),
            CreateSummaryJob(101, now.AddMinutes(-6), DetectedProtocol.Cpcl, PrintJobStatus.Failed, 512, 0, "GS_ERR", "Ghostscript exited with code 1"),
            CreateSummaryJob(100, now.AddMinutes(-11), DetectedProtocol.PlainText, PrintJobStatus.Succeeded, 384, 1),
        ];
    }

    private static PrintJob CreateSummaryJob(
        long seq,
        DateTimeOffset receivedAt,
        DetectedProtocol protocol,
        PrintJobStatus status,
        long bytes,
        int pages,
        string? errorCode = null,
        string? errorMessage = null)
    {
        return new PrintJob
        {
            Id = Guid.NewGuid(),
            SequenceNumber = seq,
            ReceivedAtUtc = receivedAt,
            Protocol = protocol,
            Status = status,
            PayloadByteLength = bytes,
            PageCount = pages,
            ErrorCode = errorCode,
            ErrorMessage = errorMessage,
        };
    }

    private static async Task CreateShippingLabelPngAsync(string path, int width, int height, CancellationToken ct)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);

        using var borderPaint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 3 };
        canvas.DrawRect(16, 16, width - 32, height - 32, borderPaint);

        using var fillPaint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var titleFont = new SKFont(SKTypeface.Default, 20);
        using var bodyFont = new SKFont(SKTypeface.Default, 13);

        canvas.DrawRect(28, 28, width - 56, 38, fillPaint);
        using var whitePaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawText("YES LOGISTICS // EXPRESS", 40, 54, SKTextAlign.Left, titleFont, whitePaint);

        canvas.DrawText("ORDER: #YVP-2026-104", 32, 96, SKTextAlign.Left, bodyFont, fillPaint);
        canvas.DrawText("DEST:  EXAMPLE HUB BAY-01", 32, 118, SKTextAlign.Left, bodyFont, fillPaint);
        canvas.DrawRect(28, 136, width - 56, 2, fillPaint);

        for (int i = 0; i < 42; i++)
        {
            int barWidth = (i % 3 == 0) ? 5 : 2;
            canvas.DrawRect(36 + (i * 8), 166, barWidth, 96, fillPaint);
        }

        canvas.DrawText("0000 0000 0000 0000 0000 00", 96, 284, SKTextAlign.Left, bodyFont, fillPaint);
        canvas.DrawRect(28, 304, width - 56, 2, fillPaint);
        canvas.DrawText("WEIGHT: 2.40 KG   PCS: 1/1", 32, 336, SKTextAlign.Left, bodyFont, fillPaint);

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

        public Task<PrintJob> CreateQueuedJobAsync(
            Guid jobId,
            DateTimeOffset receivedAtUtc,
            DetectedProtocol protocol,
            byte[] rawPayload,
            RenderParameters renderParameters,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task UpdateJobRenderingAsync(
            Guid jobId,
            RenderParameters renderParameters,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task UpdateJobResultAsync(
            Guid jobId,
            PrintJobStatus status,
            IReadOnlyList<RenderedPage> pages,
            string? errorCode,
            string? errorMessage,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<PrintJob?> GetJobAsync(Guid jobId, CancellationToken cancellationToken = default) =>
            Task.FromResult(jobs.FirstOrDefault(j => j.Id == jobId));

        public Task<IReadOnlyList<PrintJob>> ListJobsAsync(int limit = 100, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PrintJob>>([.. jobs.Take(limit)]);

        public Task<byte[]> ReadRawPayloadAsync(Guid jobId, CancellationToken cancellationToken = default)
        {
            PrintJob? job = jobs.FirstOrDefault(j => j.Id == jobId);
            if (job is not null && !string.IsNullOrWhiteSpace(job.RawPayloadPath) && File.Exists(job.RawPayloadPath))
            {
                return File.ReadAllBytesAsync(job.RawPayloadPath, cancellationToken);
            }

            return Task.FromResult(Array.Empty<byte>());
        }

        public Task<int> EnforceFifoLimitAsync(int maxHistoryJobs, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);
    }

    private sealed class StubSettingsStore : ISettingsStore
    {
        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new AppSettings());

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class StubPipeline : IPrintJobPipeline
    {
        public event EventHandler<PrintJobChangedEventArgs>? JobChanged
        {
            add { _ = value; }
            remove { _ = value; }
        }

        public event EventHandler<FrameRejectedEventArgs>? FrameRejected
        {
            add { _ = value; }
            remove { _ = value; }
        }

        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<PrintJob> EnqueueRawAsync(
            byte[] rawPayload,
            RenderParameters? overrideParameters = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PrintJob> ReRenderAsync(
            Guid jobId,
            RenderParameters newParameters,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PrintJob> ReplayAsync(Guid jobId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public void NotifyFrameRejected(FrameRejectedEventArgs args)
        {
            _ = args;
        }

        public Task<bool> WaitForIdleAsync(TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubListener(ListenerStartResult startResult) : IRawTcpPrintListener
    {
        public bool IsListening => startResult.Success;

        public int BoundPort => startResult.Success ? startResult.BoundPort : 0;

        public string? LastError => startResult.Success ? null : startResult.ErrorMessage;

        public long BufferedChunkCount => 0;

        public event EventHandler? StateChanged
        {
            add { _ = value; }
            remove { _ = value; }
        }

        public event EventHandler? ChunkBuffered
        {
            add { _ = value; }
            remove { _ = value; }
        }

        public event EventHandler<FrameRejectedEventArgs>? FrameRejected
        {
            add { _ = value; }
            remove { _ = value; }
        }

        public Task<ListenerStartResult> StartAsync(
            int port,
            int idleFrameTimeoutMs,
            long maxPayloadBytes,
            CancellationToken cancellationToken = default) => Task.FromResult(startResult);

        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task UpdateFramingAsync(
            int idleFrameTimeoutMs,
            long maxPayloadBytes,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubGhostscriptLocator(string? path) : IGhostscriptPathLocator
    {
        public string? ResolvePath(string? configuredPath) => path;
    }

    private sealed class StubWindowsPrinterManager : IWindowsPrinterManager
    {
        public Task<AdminTaskResult> GetStatusAsync(
            string printerName,
            int port,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminTaskResult(true, null, "Registered", PrinterRegistrationState.Registered));

        public Task<AdminTaskResult> RegisterPrinterAsync(
            string printerName,
            int port,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminTaskResult(true, null, "Registered", PrinterRegistrationState.Registered));

        public Task<AdminTaskResult> UnregisterPrinterAsync(
            string printerName,
            int port,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminTaskResult(true, null, "Not Registered", PrinterRegistrationState.NotRegistered));
    }

    private sealed class StubFileDialogService : IFileDialogService
    {
        public Task<string?> PickSaveFileAsync(
            string title,
            string suggestedFileName,
            string extensionFilterName,
            string extension,
            CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public Task<string?> PickExecutableFileAsync(
            string title,
            CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
