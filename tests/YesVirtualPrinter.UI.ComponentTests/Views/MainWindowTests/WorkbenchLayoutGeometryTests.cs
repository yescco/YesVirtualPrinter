using System.Globalization;
using System.Windows.Input;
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

public sealed class WorkbenchLayoutGeometryTests
{
    [AvaloniaTheory]
    [InlineData(1280, 800)]
    [InlineData(1024, 680)]
    public async Task MainWindow_WorkbenchShell_HasRequiredPanesWithinBoundsAndNoOverlaps(int width, int height)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IReadOnlyList<PrintJob> sampleJobs = CreateSampleJobs();
        await using MainWindowViewModel vm = CreateViewModel(
            new StubJobRepository(sampleJobs),
            new StubListener(new ListenerStartResult(true, BoundPort: 9100)));

        await vm.InitializeAsync(ct);

        var window = new MainWindow
        {
            DataContext = vm,
            Width = width,
            Height = height,
        };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            PrinterStatusBarView statusBar = window.FindControl<PrinterStatusBarView>("PrinterStatusBarControl").ShouldNotBeNull();
            Border jobQueuePane = window.FindControl<Border>("JobQueuePane").ShouldNotBeNull();
            ListBox jobHistoryListBox = window.FindControl<ListBox>("JobHistoryListBox").ShouldNotBeNull();
            PreviewCanvasView previewCanvas = window.FindControl<PreviewCanvasView>("PreviewCanvasControl").ShouldNotBeNull();
            ReRenderPanelView reRenderPanel = window.FindControl<ReRenderPanelView>("ReRenderPanelControl").ShouldNotBeNull();
            RawPayloadInspectorView rawPayload = window.FindControl<RawPayloadInspectorView>("RawPayloadControl").ShouldNotBeNull();
            Border footer = window.FindControl<Border>("WorkbenchStatusFooter").ShouldNotBeNull();

            _ = window.FindControl<GridSplitter>("LeftPaneSplitter").ShouldNotBeNull();
            _ = window.FindControl<GridSplitter>("RightPaneSplitter").ShouldNotBeNull();
            _ = window.FindControl<GridSplitter>("InspectorVerticalSplitter").ShouldNotBeNull();
            _ = window.FindControl<Button>("DismissAlertButton").ShouldNotBeNull();

            jobHistoryListBox.ItemCount.ShouldBe(sampleJobs.Count);

            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(statusBar, window);
            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(jobQueuePane, window);
            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(jobHistoryListBox, window);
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
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MainWindow_ActiveAlertBanner_DoesNotOverlapPanesAndDismissesCleanly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using MainWindowViewModel vm = CreateViewModel(
            new StubJobRepository(CreateSampleJobs()),
            new StubListener(new ListenerStartResult(false, "PORT_IN_USE", "Port 9100 is already in use by another process.")));

        await vm.InitializeAsync(ct);

        var window = new MainWindow
        {
            DataContext = vm,
            Width = 1280,
            Height = 800,
        };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            PrinterStatusBarView statusBar = window.FindControl<PrinterStatusBarView>("PrinterStatusBarControl").ShouldNotBeNull();
            Border alertBanner = window.FindControl<Border>("AlertBanner").ShouldNotBeNull();
            TextBlock alertBannerText = window.FindControl<TextBlock>("AlertBannerText").ShouldNotBeNull();
            Button dismissAlertButton = window.FindControl<Button>("DismissAlertButton").ShouldNotBeNull();
            Border jobQueuePane = window.FindControl<Border>("JobQueuePane").ShouldNotBeNull();
            PreviewCanvasView previewCanvas = window.FindControl<PreviewCanvasView>("PreviewCanvasControl").ShouldNotBeNull();
            ReRenderPanelView reRenderPanel = window.FindControl<ReRenderPanelView>("ReRenderPanelControl").ShouldNotBeNull();
            RawPayloadInspectorView rawPayload = window.FindControl<RawPayloadInspectorView>("RawPayloadControl").ShouldNotBeNull();
            Border footer = window.FindControl<Border>("WorkbenchStatusFooter").ShouldNotBeNull();

            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(alertBanner, window);
            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(dismissAlertButton, window);
            alertBanner.Bounds.Height.ShouldBeGreaterThanOrEqualTo(alertBannerText.Bounds.Height);

            LayoutGeometryAssert.ControlsDoNotOverlap(
                window,
                statusBar,
                alertBanner,
                jobQueuePane,
                previewCanvas,
                reRenderPanel,
                rawPayload,
                footer);

            ICommand dismissCommand = dismissAlertButton.Command.ShouldNotBeNull();
            dismissCommand.CanExecute(dismissAlertButton.CommandParameter).ShouldBeTrue();
            dismissCommand.Execute(dismissAlertButton.CommandParameter);
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            vm.HasAlert.ShouldBeFalse();
            alertBanner.IsVisible.ShouldBeFalse();
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MainWindow_LargeRenderedPage_AutoFitsInsidePreviewWellWithoutClippingOrOverlap()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var tempDir = new TempDirectoryScope("ui-mainwindow-autofit");
        string pagePath = await CreatePngFileAsync(tempDir.GetPath("a4_large.png"), 2480, 3508, ct).ConfigureAwait(true);

        Guid jobId = Guid.NewGuid();
        var job = new PrintJob
        {
            Id = jobId,
            SequenceNumber = 200,
            ReceivedAtUtc = new DateTimeOffset(2026, 12, 30, 8, 0, 0, TimeSpan.Zero),
            Protocol = DetectedProtocol.PostScript,
            Status = PrintJobStatus.Succeeded,
            PayloadByteLength = 12_345,
            PageCount = 1,
            Pages = [new RenderedPage(jobId, 0, pagePath, 2480, 3508)],
        };

        await using MainWindowViewModel vm = CreateViewModel(
            new StubJobRepository([job]),
            new StubListener(new ListenerStartResult(true, BoundPort: 9100)));

        await vm.InitializeAsync(ct).ConfigureAwait(true);

        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            PrinterStatusBarView statusBar = window.FindControl<PrinterStatusBarView>("PrinterStatusBarControl").ShouldNotBeNull();
            Border jobQueuePane = window.FindControl<Border>("JobQueuePane").ShouldNotBeNull();
            PreviewCanvasView previewCanvas = window.FindControl<PreviewCanvasView>("PreviewCanvasControl").ShouldNotBeNull();
            Border viewportWell = previewCanvas.FindControl<Border>("PreviewViewportWell").ShouldNotBeNull();
            Border paperCard = previewCanvas.FindControl<Border>("PreviewPaperCard").ShouldNotBeNull();
            TextBlock zoomText = previewCanvas.FindControl<TextBlock>("ZoomIndicatorText").ShouldNotBeNull();
            ReRenderPanelView reRenderPanel = window.FindControl<ReRenderPanelView>("ReRenderPanelControl").ShouldNotBeNull();
            RawPayloadInspectorView rawPayload = window.FindControl<RawPayloadInspectorView>("RawPayloadControl").ShouldNotBeNull();
            Border footer = window.FindControl<Border>("WorkbenchStatusFooter").ShouldNotBeNull();

            vm.PreviewCanvas.IsFitToWindow.ShouldBeTrue();
            vm.PreviewCanvas.ZoomPercent.ShouldBeLessThan(50);
            zoomText.Text.ShouldBe(string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Round(vm.PreviewCanvas.ZoomPercent)}%"));

            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(paperCard, window);
            LayoutGeometryAssert.ControlsAreNotClipped(viewportWell, paperCard);
            LayoutGeometryAssert.ControlsDoNotOverlap(
                window,
                statusBar,
                jobQueuePane,
                previewCanvas,
                reRenderPanel,
                rawPayload,
                footer);
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task<string> CreatePngFileAsync(string path, int width, int height, CancellationToken ct)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var paint = new SKPaint { Color = SKColors.Black };
        canvas.DrawRect(8, 8, width - 16, height - 16, paint);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        await File.WriteAllBytesAsync(path, data.ToArray(), ct).ConfigureAwait(false);
        return path;
    }

    private static IReadOnlyList<PrintJob> CreateSampleJobs()
    {
        DateTimeOffset now = new(2026, 12, 29, 6, 0, 0, TimeSpan.Zero);
        return
        [
            new PrintJob
            {
                Id = Guid.NewGuid(),
                SequenceNumber = 104,
                ReceivedAtUtc = now,
                Protocol = DetectedProtocol.PostScript,
                Status = PrintJobStatus.Succeeded,
                PayloadByteLength = 42_180,
                PageCount = 2,
            },
            new PrintJob
            {
                Id = Guid.NewGuid(),
                SequenceNumber = 103,
                ReceivedAtUtc = now.AddMinutes(-2),
                Protocol = DetectedProtocol.Zpl,
                Status = PrintJobStatus.Succeeded,
                PayloadByteLength = 1_536,
                PageCount = 1,
            },
            new PrintJob
            {
                Id = Guid.NewGuid(),
                SequenceNumber = 102,
                ReceivedAtUtc = now.AddMinutes(-5),
                Protocol = DetectedProtocol.EscPos,
                Status = PrintJobStatus.Succeeded,
                PayloadByteLength = 640,
                PageCount = 1,
            },
            new PrintJob
            {
                Id = Guid.NewGuid(),
                SequenceNumber = 101,
                ReceivedAtUtc = now.AddMinutes(-8),
                Protocol = DetectedProtocol.Cpcl,
                Status = PrintJobStatus.Failed,
                PayloadByteLength = 512,
                ErrorCode = "GS_MISSING",
                ErrorMessage = "Renderer unavailable",
            },
        ];
    }

    private static MainWindowViewModel CreateViewModel(IJobRepository repository, IRawTcpPrintListener listener)
    {
        return new MainWindowViewModel(
            repository,
            new StubSettingsStore(),
            new StubPipeline(),
            listener,
            new StubGhostscriptLocator(),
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

        public Task<byte[]> ReadRawPayloadAsync(Guid jobId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Array.Empty<byte>());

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

    private sealed class StubGhostscriptLocator : IGhostscriptPathLocator
    {
        public string? ResolvePath(string? configuredPath) => @"C:\tools\gs\bin\gswin64c.exe";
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
