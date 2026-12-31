using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Shouldly;
using SkiaSharp;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.IntegrationTests.Harness;
using YesVirtualPrinter.TestSupport.TestData;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.IntegrationTests.Resilience;

public sealed class ConcurrencyTests
{
    [AvaloniaFact]
    public async Task SYS_011_FourConcurrentTcpClients_AllSucceedWithBoundedConcurrencyTwo()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var app = await VirtualPrinterAppFixture.CreateAsync(
            overrideGhostscriptLocator: true,
            ghostscriptPath: @"C:\gs\bin\gswin64c.exe",
            cancellationToken: ct);

        byte[] pngBytes = CreatePngBytes();
        app.LabelaryServer.ExpectPngPage("/v1/printers/8dpmm/labels/4.00x6.00/0/", pngBytes, totalCount: 1);
        app.ProcessLauncher.ExpectGhostscriptPages(pageCount: 1);

        int activeRenders = 0;
        int maxConcurrentRenders = 0;
        void TrackConcurrency(object? _, PrintJobChangedEventArgs args)
        {
            if (args.Job.Status == PrintJobStatus.Rendering)
            {
                int current = Interlocked.Increment(ref activeRenders);
                UpdateMax(ref maxConcurrentRenders, current);
            }
            else if (args.Job.Status is PrintJobStatus.Succeeded or PrintJobStatus.Failed)
            {
                Interlocked.Decrement(ref activeRenders);
            }
        }

        app.Pipeline.JobChanged += TrackConcurrency;
        try
        {
            byte[] escPos = PrintPayloadSamples.CreateEscPosStandard();
            byte[] cpcl = PrintPayloadSamples.CreateCpclBasicLabel();
            byte[] zpl = PrintPayloadSamples.CreateZplStandard();
            byte[] ps = PrintPayloadSamples.CreatePostScriptStandard();

            await Task.WhenAll(
                app.SendTcpPayloadAsync(escPos, closeAfterSend: true, ct),
                app.SendTcpPayloadAsync(cpcl, closeAfterSend: true, ct),
                app.SendTcpPayloadAsync(zpl, closeAfterSend: true, ct),
                app.SendTcpPayloadAsync(ps, closeAfterSend: true, ct));

            PrintJobItemViewModel escPosJob = await app.WaitForJobAsync(j => j.Protocol == DetectedProtocol.EscPos && j.Status == PrintJobStatus.Succeeded, ct);
            PrintJobItemViewModel cpclJob = await app.WaitForJobAsync(j => j.Protocol == DetectedProtocol.Cpcl && j.Status == PrintJobStatus.Succeeded, ct);
            PrintJobItemViewModel zplJob = await app.WaitForJobAsync(j => j.Protocol == DetectedProtocol.Zpl && j.Status == PrintJobStatus.Succeeded, ct);
            PrintJobItemViewModel psJob = await app.WaitForJobAsync(j => j.Protocol == DetectedProtocol.PostScript && j.Status == PrintJobStatus.Succeeded, ct);

            app.ViewModel.Jobs.Count.ShouldBe(4);
            maxConcurrentRenders.ShouldBeInRange(1, 2);
            (await app.Repository.ReadRawPayloadAsync(escPosJob.Id, ct)).ShouldBe(escPos);
            (await app.Repository.ReadRawPayloadAsync(cpclJob.Id, ct)).ShouldBe(cpcl);
            (await app.Repository.ReadRawPayloadAsync(zplJob.Id, ct)).ShouldBe(zpl);
            (await app.Repository.ReadRawPayloadAsync(psJob.Id, ct)).ShouldBe(ps);
        }
        finally
        {
            app.Pipeline.JobChanged -= TrackConcurrency;
        }

        await app.VerifyAndDisposeAsync();
    }

    [AvaloniaFact]
    public async Task SYS_011_ConcurrentBurstExceedingMaxHistoryJobsDuringRender_CompletesCleanlyWithoutForeignKeyOrFileErrors()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const int maxHistory = 3;
        const int totalBurstJobs = 12;

        await using var app = await VirtualPrinterAppFixture.CreateAsync(
            settingsOverride: s => s with { MaxHistoryJobs = maxHistory },
            cancellationToken: ct);

        byte[] pngBytes = CreatePngBytes();
        var zplHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["X-Total-Count"] = "1" };
        app.LabelaryServer.ExpectRequest(
            "/v1/printers/8dpmm/labels/4.00x6.00/0/",
            (_, _) => Task.FromResult(new LabelaryStubResponse(200, pngBytes, "image/png", zplHeaders, Delay: TimeSpan.FromMilliseconds(80))),
            minHits: 1);

        byte[] zpl = PrintPayloadSamples.CreateZplStandard();
        byte[] escPos = PrintPayloadSamples.CreateEscPosStandard();
        byte[] cpcl = PrintPayloadSamples.CreateCpclBasicLabel();

        await Task.WhenAll(Enumerable.Range(0, totalBurstJobs).Select(i => (i % 3) switch
        {
            0 => app.SendTcpPayloadAsync(zpl, closeAfterSend: true, ct),
            1 => app.SendTcpPayloadAsync(escPos, closeAfterSend: true, ct),
            _ => app.SendTcpPayloadAsync(cpcl, closeAfterSend: true, ct),
        }));

        await WaitForBurstSettledAsync(app, maxHistory, ct);

        IReadOnlyList<PrintJob> finalPersisted = await app.Repository.ListJobsAsync(100, ct);
        finalPersisted.Count.ShouldBe(maxHistory);
        finalPersisted.ShouldAllBe(j => j.Status == PrintJobStatus.Succeeded);
        app.ViewModel.Jobs.Count.ShouldBe(maxHistory);
        app.ViewModel.Jobs.ShouldAllBe(j => j.Status == PrintJobStatus.Succeeded);
        app.ViewModel.HasAlert.ShouldBeFalse();

        await app.VerifyAndDisposeAsync();
    }

    [AvaloniaFact]
    public async Task SYS_011_InFlightZplRenderEvictedByFifoBeforeWrite_CompletesGracefullyWithoutErrorLog()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var app = await VirtualPrinterAppFixture.CreateAsync(
            settingsOverride: s => s with { MaxHistoryJobs = 3 },
            cancellationToken: ct);

        byte[] pngBytes = CreatePngBytes();
        var zplArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseZpl = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var zplHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["X-Total-Count"] = "1" };

        app.LabelaryServer.ExpectRequest(
            "/v1/printers/8dpmm/labels/4.00x6.00/0/",
            async (_, token) =>
            {
                zplArrived.TrySetResult();
                await releaseZpl.Task.WaitAsync(token).ConfigureAwait(false);
                return new LabelaryStubResponse(200, pngBytes, "image/png", zplHeaders);
            },
            minHits: 1);

        await app.SendTcpPayloadAsync(PrintPayloadSamples.CreateZplStandard(), closeAfterSend: true, ct);
        await zplArrived.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        PrintJobItemViewModel zplItem = await app.WaitForJobAsync(j => j.Protocol == DetectedProtocol.Zpl, ct);

        var zplFinished = WaitForJobTerminalSignal(app, zplItem.Id);
        await SendEscPosAndAwaitEvictionAsync(app, zplItem.Id, ct);

        releaseZpl.TrySetResult();
        await zplFinished.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Dispatcher.UIThread.RunJobs();

        app.ViewModel.HasAlert.ShouldBeFalse();
        app.ViewModel.Jobs.Count.ShouldBe(3);
        (await app.Repository.GetJobAsync(zplItem.Id, ct)).ShouldBeNull();

        await app.VerifyAndDisposeAsync();
    }

    private static TaskCompletionSource WaitForJobTerminalSignal(VirtualPrinterAppFixture app, Guid jobId)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Pipeline.JobChanged += (_, args) =>
        {
            if (args.Job.Id == jobId && args.Job.Status is PrintJobStatus.Succeeded or PrintJobStatus.Failed)
            {
                tcs.TrySetResult();
            }
        };
        return tcs;
    }

    private static async Task SendEscPosAndAwaitEvictionAsync(VirtualPrinterAppFixture app, Guid evictedJobId, CancellationToken ct)
    {
        byte[] escPos = PrintPayloadSamples.CreateEscPosStandard();
        for (int i = 0; i < 4; i++)
        {
            await app.SendTcpPayloadAsync(escPos, closeAfterSend: true, ct).ConfigureAwait(true);
        }

        await WaitForBurstSettledAsync(app, 3, ct).ConfigureAwait(true);
        (await app.Repository.GetJobAsync(evictedJobId, ct).ConfigureAwait(true)).ShouldBeNull();
    }

    private static async Task WaitForBurstSettledAsync(VirtualPrinterAppFixture app, int expectedCount, CancellationToken ct)
    {
        using var signal = new SemaphoreSlim(0);
        void ReleaseOnUpdate(object? _, object __) => signal.Release();
        app.Pipeline.JobChanged += ReleaseOnUpdate;
        app.ViewModel.Jobs.CollectionChanged += ReleaseOnUpdate;
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
            while (true)
            {
                Dispatcher.UIThread.RunJobs();
                IReadOnlyList<PrintJob> persisted = await app.Repository.ListJobsAsync(100, ct).ConfigureAwait(true);
                if (persisted.Count == expectedCount
                    && persisted.All(static j => j.Status == PrintJobStatus.Succeeded)
                    && app.ViewModel.Jobs.Count == expectedCount
                    && app.ViewModel.Jobs.All(static j => j.Status == PrintJobStatus.Succeeded))
                {
                    return;
                }

                await signal.WaitAsync(TimeSpan.FromMilliseconds(50), timeoutCts.Token).ConfigureAwait(true);
            }
        }
        finally
        {
            app.Pipeline.JobChanged -= ReleaseOnUpdate;
            app.ViewModel.Jobs.CollectionChanged -= ReleaseOnUpdate;
        }
    }

    private static void UpdateMax(ref int target, int candidate)
    {
        int snapshot;
        do
        {
            snapshot = Volatile.Read(ref target);
            if (candidate <= snapshot)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref target, candidate, snapshot) != snapshot);
    }

    private static byte[] CreatePngBytes()
    {
        using var bitmap = new SKBitmap(8, 8);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
