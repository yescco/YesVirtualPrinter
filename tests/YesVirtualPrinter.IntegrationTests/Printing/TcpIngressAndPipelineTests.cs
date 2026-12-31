using System.Net;
using System.Net.Sockets;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Rendering.Cpcl;
using YesVirtualPrinter.Core.Rendering.EscPos;
using YesVirtualPrinter.Core.Rendering.PlainText;
using YesVirtualPrinter.Infrastructure.Network;
using YesVirtualPrinter.Infrastructure.Pipeline;
using YesVirtualPrinter.Infrastructure.Storage;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;

namespace YesVirtualPrinter.IntegrationTests.Printing;

public sealed class TcpIngressAndPipelineTests
{
    [Fact]
    public async Task RawTcpListenerAndPipeline_ReceivesEscPosAndCpclOverLoopbackAndReleasesPortOnStop()
    {
        using var tempDir = new TempDirectoryScope("tcp-ingress-e2e");
        using var logGuard = new FakeLogGuard();
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        var repository = new SqliteJobRepository(tempDir.DirectoryPath, timeProvider, LoggerFactoryExtensions.CreateLogger<SqliteJobRepository>(logGuard));
        var settingsStore = new JsonSettingsStore(tempDir.DirectoryPath);
        await using var pipeline = CreatePipeline(repository, settingsStore, timeProvider, logGuard);
        await using var listener = new RawTcpPrintListener(pipeline, timeProvider, LoggerFactoryExtensions.CreateLogger<RawTcpPrintListener>(logGuard));
        CancellationToken ct = TestContext.Current.CancellationToken;

        try
        {
            await pipeline.InitializeAsync(ct);

            var succeededJobs = new List<PrintJob>();
            TaskCompletionSource<PrintJob> escPosDone = WaitForTerminalJob(pipeline, DetectedProtocol.EscPos, succeededJobs);
            TaskCompletionSource<PrintJob> cpclDone = WaitForTerminalJob(pipeline, DetectedProtocol.Cpcl, succeededJobs);

            ListenerStartResult startResult = await listener.StartAsync(0, 500, 10_485_760, ct);
            startResult.Success.ShouldBeTrue(startResult.ErrorMessage);
            listener.IsListening.ShouldBeTrue();
            int boundPort = startResult.BoundPort;
            boundPort.ShouldBeGreaterThan(0);

            await SendTcpPayloadAndCloseAsync(boundPort, PrintPayloadSamples.CreateEscPosStandard(), ct);
            PrintJob escPosJob = await escPosDone.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            escPosJob.Status.ShouldBe(PrintJobStatus.Succeeded);
            escPosJob.RawPayloadPath.ShouldExistAsNonEmptyFile();
            escPosJob.Pages.ShouldBeNonEmpty();
            escPosJob.Pages[0].ImagePath.ShouldExistAsNonEmptyFile();

            await SendTcpPayloadAndCloseAsync(boundPort, PrintPayloadSamples.CreateCpclBasicLabel(), ct);
            PrintJob cpclJob = await cpclDone.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            cpclJob.Status.ShouldBe(PrintJobStatus.Succeeded);
            cpclJob.Pages.ShouldBeNonEmpty();
            cpclJob.Pages[0].ImagePath.ShouldExistAsNonEmptyFile();

            await listener.StopAsync(ct);
            listener.IsListening.ShouldBeFalse();
            listener.BoundPort.ShouldBe(0);

            using var verifyReleased = new TcpListener(IPAddress.Loopback, boundPort);
            verifyReleased.Start();
            verifyReleased.Stop();
            logGuard.AssertClean();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
        }
    }

    [Fact]
    public async Task RawTcpListener_WhenPortOccupied_ReturnsPortInUseResultWithoutThrowing()
    {
        using var tempDir = new TempDirectoryScope("tcp-port-conflict");
        using var logGuard = new FakeLogGuard();
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        var repository = new SqliteJobRepository(tempDir.DirectoryPath, timeProvider, LoggerFactoryExtensions.CreateLogger<SqliteJobRepository>(logGuard));
        var settingsStore = new JsonSettingsStore(tempDir.DirectoryPath);
        await using var pipeline = CreatePipeline(repository, settingsStore, timeProvider, logGuard);
        await using var listener = new RawTcpPrintListener(pipeline, timeProvider, LoggerFactoryExtensions.CreateLogger<RawTcpPrintListener>(logGuard));
        CancellationToken ct = TestContext.Current.CancellationToken;

        using var blocker = new TcpListener(IPAddress.Loopback, 0);
        blocker.Start();
        int occupiedPort = ((IPEndPoint)blocker.LocalEndpoint).Port;

        try
        {
            ListenerStartResult result = await listener.StartAsync(occupiedPort, 500, 10_485_760, ct);

            result.Success.ShouldBeFalse();
            result.ErrorCode.ShouldBe("PORT_IN_USE");
            listener.IsListening.ShouldBeFalse();
            listener.LastError.ShouldNotBeBlank();
            logGuard.AssertClean();
        }
        finally
        {
            blocker.Stop();
            SqliteConnection.ClearAllPools();
        }
    }

    [Fact]
    public async Task RawTcpListener_IdleTimeoutSplitsSingleOpenConnectionIntoTwoJobs()
    {
        using var tempDir = new TempDirectoryScope("tcp-idle-split");
        using var logGuard = new FakeLogGuard();
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        var repository = new SqliteJobRepository(tempDir.DirectoryPath, timeProvider, LoggerFactoryExtensions.CreateLogger<SqliteJobRepository>(logGuard));
        var settingsStore = new JsonSettingsStore(tempDir.DirectoryPath);
        await using var pipeline = CreatePipeline(repository, settingsStore, timeProvider, logGuard);
        await using var listener = new RawTcpPrintListener(pipeline, timeProvider, LoggerFactoryExtensions.CreateLogger<RawTcpPrintListener>(logGuard));
        CancellationToken ct = TestContext.Current.CancellationToken;

        try
        {
            await pipeline.InitializeAsync(ct);

            (TaskCompletionSource<bool> chunk1Tcs, TaskCompletionSource<bool> chunk2Tcs) = SubscribeTwoChunkSignals(listener);

            var completed = new List<PrintJob>();
            TaskCompletionSource<PrintJob> job1Done = WaitForTerminalJob(pipeline, DetectedProtocol.EscPos, completed);
            TaskCompletionSource<PrintJob> job2Done = WaitForTerminalJob(pipeline, DetectedProtocol.Cpcl, completed);

            ListenerStartResult start = await listener.StartAsync(0, 500, 10_485_760, ct);
            start.Success.ShouldBeTrue(start.ErrorMessage);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, start.BoundPort, ct);
            await using NetworkStream stream = client.GetStream();

            await stream.WriteAsync(PrintPayloadSamples.CreateEscPosStandard(), ct);
            await stream.FlushAsync(ct);
            await chunk1Tcs.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

            timeProvider.Advance(TimeSpan.FromMilliseconds(550));
            PrintJob job1 = await job1Done.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

            await stream.WriteAsync(PrintPayloadSamples.CreateCpclBasicLabel(), ct);
            await stream.FlushAsync(ct);
            await chunk2Tcs.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

            client.Client.Shutdown(SocketShutdown.Send);
            PrintJob job2 = await job2Done.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

            job1.Id.ShouldNotBe(job2.Id);
            job1.Status.ShouldBe(PrintJobStatus.Succeeded);
            job2.Status.ShouldBe(PrintJobStatus.Succeeded);
            logGuard.AssertClean();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
        }
    }

    [Fact]
    public async Task PrintJobPipeline_EnforcesConcurrencyTwo_ReRenderPreservesPrnAndReplayDuplicatesJob()
    {
        using var tempDir = new TempDirectoryScope("pipeline-ops");
        using var logGuard = new FakeLogGuard();
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        var repository = new SqliteJobRepository(tempDir.DirectoryPath, timeProvider, LoggerFactoryExtensions.CreateLogger<SqliteJobRepository>(logGuard));
        var settingsStore = new JsonSettingsStore(tempDir.DirectoryPath);
        var concurrencyProbe = new ConcurrencyProbePlainTextRenderer();
        await using var pipeline = new PrintJobPipeline(
            repository,
            settingsStore,
            [new EscPosSkiaRenderer(), concurrencyProbe],
            timeProvider,
            LoggerFactoryExtensions.CreateLogger<PrintJobPipeline>(logGuard));
        CancellationToken ct = TestContext.Current.CancellationToken;

        try
        {
            await pipeline.InitializeAsync(ct);
            await VerifyBoundedConcurrencyAsync(pipeline, concurrencyProbe, ct);
            await VerifyReRenderAndReplayAsync(pipeline, repository, ct);
            logGuard.AssertClean();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
        }
    }

    private static PrintJobPipeline CreatePipeline(
        SqliteJobRepository repository,
        JsonSettingsStore settingsStore,
        TimeProvider timeProvider,
        FakeLogGuard logGuard) => new(
        repository,
        settingsStore,
        [new EscPosSkiaRenderer(), new CpclSkiaRenderer(), new PlainTextSkiaRenderer()],
        timeProvider,
        LoggerFactoryExtensions.CreateLogger<PrintJobPipeline>(logGuard));

    private static TaskCompletionSource<PrintJob> WaitForTerminalJob(
        IPrintJobPipeline pipeline,
        DetectedProtocol protocol,
        List<PrintJob> sink)
    {
        var tcs = new TaskCompletionSource<PrintJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        pipeline.JobChanged += (_, args) =>
        {
            if (args.Job.Protocol == protocol && args.Job.Status is PrintJobStatus.Succeeded or PrintJobStatus.Failed)
            {
                lock (sink)
                {
                    sink.Add(args.Job);
                }

                tcs.TrySetResult(args.Job);
            }
        };

        return tcs;
    }

    private static (TaskCompletionSource<bool> Chunk1, TaskCompletionSource<bool> Chunk2) SubscribeTwoChunkSignals(
        IRawTcpPrintListener listener)
    {
        var chunk1Tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var chunk2Tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int chunkSeq = 0;
        listener.ChunkBuffered += (_, _) =>
        {
            int count = Interlocked.Increment(ref chunkSeq);
            (count == 1 ? chunk1Tcs : chunk2Tcs).TrySetResult(true);
        };
        return (chunk1Tcs, chunk2Tcs);
    }

    private static async Task SendTcpPayloadAndCloseAsync(int port, byte[] payload, CancellationToken ct)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, ct).ConfigureAwait(false);
        NetworkStream stream = client.GetStream();
        await using (stream.ConfigureAwait(false))
        {
            await stream.WriteAsync(payload, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
            client.Client.Shutdown(SocketShutdown.Send);
        }
    }

    private static async Task VerifyBoundedConcurrencyAsync(
        PrintJobPipeline pipeline,
        ConcurrencyProbePlainTextRenderer probe,
        CancellationToken ct)
    {
        byte[] plainPayload = PrintPayloadSamples.CreatePlainTextSample();
        var allCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int terminalCount = 0;

        void Handler(object? _, PrintJobChangedEventArgs args)
        {
            if (args.Job.Protocol == DetectedProtocol.PlainText
                && args.Job.Status is PrintJobStatus.Succeeded or PrintJobStatus.Failed
                && Interlocked.Increment(ref terminalCount) == 4)
            {
                allCompleted.TrySetResult();
            }
        }

        pipeline.JobChanged += Handler;
        try
        {
            for (int i = 0; i < 4; i++)
            {
                await pipeline.EnqueueRawAsync(plainPayload, cancellationToken: ct).ConfigureAwait(false);
            }

            await probe.WaitForTwoActiveAsync(ct).ConfigureAwait(false);
            probe.MaxConcurrentObserved.ShouldBeLessThanOrEqualTo(2);
            probe.ReleaseAll();
            await allCompleted.Task.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
            probe.MaxConcurrentObserved.ShouldBe(2);
        }
        finally
        {
            pipeline.JobChanged -= Handler;
        }
    }

    private static async Task VerifyReRenderAndReplayAsync(
        PrintJobPipeline pipeline,
        SqliteJobRepository repository,
        CancellationToken ct)
    {
        byte[] escPosPayload = PrintPayloadSamples.CreateEscPosUtf8Chinese();
        var terminalJobs = new List<PrintJob>();
        TaskCompletionSource<PrintJob> firstDoneTcs = WaitForTerminalJob(pipeline, DetectedProtocol.EscPos, terminalJobs);

        PrintJob queued = await pipeline.EnqueueRawAsync(
            escPosPayload,
            new RenderParameters { EscPosPaperWidthMm = 80, TextEncodingName = "UTF-8" },
            ct).ConfigureAwait(false);

        PrintJob initialDone = await firstDoneTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
        initialDone.Status.ShouldBe(PrintJobStatus.Succeeded);
        initialDone.Pages[0].PixelWidth.ShouldBe(576);

        int countBefore = (await repository.ListJobsAsync(100, ct).ConfigureAwait(false)).Count;
        PrintJob reRendered = await pipeline.ReRenderAsync(
            queued.Id,
            new RenderParameters { EscPosPaperWidthMm = 58, TextEncodingName = "UTF-8" },
            ct).ConfigureAwait(false);

        reRendered.Id.ShouldBe(queued.Id);
        reRendered.Status.ShouldBe(PrintJobStatus.Succeeded);
        reRendered.Pages[0].PixelWidth.ShouldBe(384);
        (await repository.ListJobsAsync(100, ct).ConfigureAwait(false)).Count.ShouldBe(countBefore);
        (await repository.ReadRawPayloadAsync(queued.Id, ct).ConfigureAwait(false)).ShouldBe(escPosPayload);

        var replayTcs = new TaskCompletionSource<PrintJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        void ReplayHandler(object? _, PrintJobChangedEventArgs args)
        {
            if (args.Job.Id != queued.Id && args.Job.Protocol == DetectedProtocol.EscPos
                && args.Job.Status is PrintJobStatus.Succeeded or PrintJobStatus.Failed)
            {
                replayTcs.TrySetResult(args.Job);
            }
        }

        pipeline.JobChanged += ReplayHandler;
        try
        {
            PrintJob replayedQueued = await pipeline.ReplayAsync(queued.Id, ct).ConfigureAwait(false);
            replayedQueued.Id.ShouldNotBe(queued.Id);
            PrintJob replayedDone = await replayTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
            replayedDone.Status.ShouldBe(PrintJobStatus.Succeeded);
            (await repository.ReadRawPayloadAsync(replayedDone.Id, ct).ConfigureAwait(false)).ShouldBe(escPosPayload);
            (await repository.ListJobsAsync(100, ct).ConfigureAwait(false)).Count.ShouldBe(countBefore + 1);
        }
        finally
        {
            pipeline.JobChanged -= ReplayHandler;
        }
    }

    private sealed class ConcurrencyProbePlainTextRenderer : IPrintRenderer
    {
        private readonly TaskCompletionSource _twoActive = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _currentActive;
        private int _maxObserved;

        public int MaxConcurrentObserved => Volatile.Read(ref _maxObserved);

        public bool CanRender(DetectedProtocol protocol) => protocol == DetectedProtocol.PlainText;

        public Task WaitForTwoActiveAsync(CancellationToken ct)
            => _twoActive.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

        public void ReleaseAll() => _gate.TrySetResult();

        public async Task<RenderOutput> RenderAsync(
            PrintJob job,
            byte[] rawPayload,
            string pageOutputDir,
            CancellationToken cancellationToken = default)
        {
            int active = Interlocked.Increment(ref _currentActive);
            UpdateMax(active);
            if (active >= 2)
            {
                _twoActive.TrySetResult();
            }

            try
            {
                await _gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                Directory.CreateDirectory(pageOutputDir);
                string pagePath = Path.Combine(pageOutputDir, "page_0001.png");
                await File.WriteAllBytesAsync(pagePath, [0x89, 0x50, 0x4E, 0x47], cancellationToken).ConfigureAwait(false);
                return new RenderOutput(true, [new RenderedPage(job.Id, 0, pagePath, 100, 100)]);
            }
            finally
            {
                Interlocked.Decrement(ref _currentActive);
            }
        }

        private void UpdateMax(int active)
        {
            int snapshot;
            do
            {
                snapshot = Volatile.Read(ref _maxObserved);
                if (active <= snapshot)
                {
                    return;
                }
            }
            while (Interlocked.CompareExchange(ref _maxObserved, active, snapshot) != snapshot);
        }
    }
}
