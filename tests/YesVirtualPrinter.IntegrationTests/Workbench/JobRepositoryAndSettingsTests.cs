using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Infrastructure.Storage;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;

namespace YesVirtualPrinter.IntegrationTests.Workbench;

public sealed class JobRepositoryAndSettingsTests
{
    [Fact]
    public async Task SqliteJobRepository_PersistsQueuedSucceededAndFailedStatesWithImmutablePrn()
    {
        using var tempDir = new TempDirectoryScope("repo-lifecycle");
        using var logGuard = new FakeLogGuard();
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        SqliteJobRepository repository = CreateRepository(tempDir.DirectoryPath, timeProvider, logGuard);
        CancellationToken ct = TestContext.Current.CancellationToken;

        try
        {
            await repository.InitializeAsync(ct);

            byte[] payload1 = PrintPayloadSamples.CreatePostScriptStandard();
            PrintJob queued1 = await repository.CreateQueuedJobAsync(
                Guid.NewGuid(),
                timeProvider.GetUtcNow(),
                DetectedProtocol.PostScript,
                payload1,
                new RenderParameters { Dpi = 150 },
                ct);

            queued1.Status.ShouldBe(PrintJobStatus.Queued);
            queued1.PayloadByteLength.ShouldBe(payload1.Length);
            queued1.RawPayloadPath.ShouldExistAsNonEmptyFile();
            (await File.ReadAllBytesAsync(queued1.RawPayloadPath, ct)).ShouldBe(payload1);

            await VerifySucceededJobAsync(repository, queued1, payload1, ct);

            timeProvider.Advance(TimeSpan.FromSeconds(1));
            byte[] payload2 = PrintPayloadSamples.CreateEscPosStandard();
            PrintJob queued2 = await repository.CreateQueuedJobAsync(
                Guid.NewGuid(),
                timeProvider.GetUtcNow(),
                DetectedProtocol.EscPos,
                payload2,
                new RenderParameters(),
                ct);

            await VerifyFailedJobAsync(repository, queued2, payload2, ct);
            logGuard.AssertClean();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
        }
    }

    [Fact]
    public async Task SqliteJobRepository_EnforceFifoLimit_EvictsOldestDbRowsAndDiskFolders()
    {
        using var tempDir = new TempDirectoryScope("repo-fifo");
        using var logGuard = new FakeLogGuard();
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        SqliteJobRepository repository = CreateRepository(tempDir.DirectoryPath, timeProvider, logGuard);
        CancellationToken ct = TestContext.Current.CancellationToken;

        try
        {
            await repository.InitializeAsync(ct);
            List<PrintJob> jobs = await CreateSampleJobsAsync(repository, timeProvider, ct);

            IReadOnlyList<PrintJob> ordered = await repository.ListJobsAsync(100, ct);
            ordered.Select(j => j.SequenceNumber).ShouldBe(jobs.Select(j => j.SequenceNumber).Reverse());

            int evictedCount = await repository.EnforceFifoLimitAsync(3, ct);
            evictedCount.ShouldBe(2);

            IReadOnlyList<PrintJob> remaining = await repository.ListJobsAsync(100, ct);
            remaining.Select(j => j.Id).ShouldBe([jobs[4].Id, jobs[3].Id, jobs[2].Id]);

            (await repository.GetJobAsync(jobs[0].Id, ct)).ShouldBeNull();
            (await repository.GetJobAsync(jobs[1].Id, ct)).ShouldBeNull();
            Directory.Exists(Path.GetDirectoryName(jobs[0].RawPayloadPath)!).ShouldBeFalse();
            Directory.Exists(Path.GetDirectoryName(jobs[1].RawPayloadPath)!).ShouldBeFalse();
            jobs[2].RawPayloadPath.ShouldExistAsNonEmptyFile();
            jobs[3].RawPayloadPath.ShouldExistAsNonEmptyFile();
            jobs[4].RawPayloadPath.ShouldExistAsNonEmptyFile();

            logGuard.AssertClean();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
        }
    }

    [Fact]
    public async Task JsonSettingsStore_LoadsDefaultsWhenMissingAndRoundTripsSavedSettingsAtomically()
    {
        using var tempDir = new TempDirectoryScope("settings-store");
        var store = new JsonSettingsStore(tempDir.DirectoryPath);
        CancellationToken ct = TestContext.Current.CancellationToken;

        AppSettings initial = await store.LoadAsync(ct);
        initial.ListenPort.ShouldBe(9100);
        initial.MaxHistoryJobs.ShouldBe(100);
        initial.DefaultTextEncodingName.ShouldBe("GB18030");
        initial.AutoCheckForUpdates.ShouldBeTrue();
        initial.IncludePrereleases.ShouldBeFalse();
        initial.SkippedUpdateVersion.ShouldBeNull();

        var updated = new AppSettings
        {
            ListenPort = 19100,
            IdleFrameTimeoutMs = 750,
            MaxPayloadBytes = 50_000_000,
            MaxHistoryJobs = 40,
            PrinterName = "Yes Custom Printer",
            GhostscriptPath = @"C:\tools\gs\bin\gswin64c.exe",
            LabelaryBaseUrl = "http://127.0.0.1:18080",
            DefaultPostScriptDpi = 300,
            DefaultZplDpmm = 12,
            DefaultEscPosPaperWidthMm = 58,
            DefaultTextEncodingName = "UTF-8",
            PostScriptTimeout = TimeSpan.FromSeconds(45),
            LabelaryPageTimeout = TimeSpan.FromSeconds(20),
            AutoCheckForUpdates = false,
            IncludePrereleases = true,
            SkippedUpdateVersion = "1.2.3-rc.1",
        };

        await store.SaveAsync(updated, ct);

        var reloadedStore = new JsonSettingsStore(tempDir.DirectoryPath);
        AppSettings reloaded = await reloadedStore.LoadAsync(ct);

        reloaded.ShouldBe(updated);
        Directory.EnumerateFiles(tempDir.DirectoryPath, "*.tmp", SearchOption.AllDirectories).ShouldBeEmpty();
    }

    [Fact]
    public async Task JsonSettingsStore_SanitizesOutOfRangeAndInvalidSettingsOnLoad()
    {
        using var tempDir = new TempDirectoryScope("settings-sanitize");
        var store = new JsonSettingsStore(tempDir.DirectoryPath);
        CancellationToken ct = TestContext.Current.CancellationToken;

        string settingsPath = Path.Combine(tempDir.DirectoryPath, "settings.json");
        await File.WriteAllTextAsync(
            settingsPath,
            """
            {
              "listenPort": 70000,
              "idleFrameTimeoutMs": 5,
              "maxPayloadBytes": 9999999999,
              "maxHistoryJobs": 0,
              "defaultPostScriptDpi": 1200,
              "defaultZplDpmm": 10,
              "defaultEscPosPaperWidthMm": 72,
              "postScriptTimeout": "00:00:00",
              "labelaryPageTimeout": "00:10:00",
              "skippedUpdateVersion": "v1.4.2-rc.1"
            }
            """,
            ct);

        AppSettings sanitized = await store.LoadAsync(ct);

        sanitized.ListenPort.ShouldBe(9100);
        sanitized.IdleFrameTimeoutMs.ShouldBe(50);
        sanitized.MaxPayloadBytes.ShouldBe(268_435_456);
        sanitized.MaxHistoryJobs.ShouldBe(100);
        sanitized.DefaultPostScriptDpi.ShouldBe(600);
        sanitized.DefaultZplDpmm.ShouldBe(8);
        sanitized.DefaultEscPosPaperWidthMm.ShouldBe(80);
        sanitized.PostScriptTimeout.ShouldBe(TimeSpan.FromSeconds(30));
        sanitized.LabelaryPageTimeout.ShouldBe(TimeSpan.FromMinutes(2));
        sanitized.SkippedUpdateVersion.ShouldBe("1.4.2-rc.1");

        await File.WriteAllTextAsync(
            settingsPath,
            """
            {
              "listenPort": 0,
              "idleFrameTimeoutMs": -10,
              "maxPayloadBytes": -5,
              "maxHistoryJobs": 5000,
              "defaultPostScriptDpi": -1,
              "postScriptTimeout": "00:00:00.010",
              "labelaryPageTimeout": "-00:00:01",
              "skippedUpdateVersion": "not-a-semver"
            }
            """,
            ct);

        AppSettings sanitizedFallbacks = await store.LoadAsync(ct);

        AssertSanitizedFallbacks(sanitizedFallbacks);
    }

    private static void AssertSanitizedFallbacks(AppSettings sanitizedFallbacks)
    {
        sanitizedFallbacks.ListenPort.ShouldBe(9100);
        sanitizedFallbacks.IdleFrameTimeoutMs.ShouldBe(500);
        sanitizedFallbacks.MaxPayloadBytes.ShouldBe(104_857_600);
        sanitizedFallbacks.MaxHistoryJobs.ShouldBe(1000);
        sanitizedFallbacks.DefaultPostScriptDpi.ShouldBe(150);
        sanitizedFallbacks.PostScriptTimeout.ShouldBe(TimeSpan.FromMilliseconds(50));
        sanitizedFallbacks.LabelaryPageTimeout.ShouldBe(TimeSpan.FromSeconds(15));
        sanitizedFallbacks.SkippedUpdateVersion.ShouldBeNull();
    }

    private static SqliteJobRepository CreateRepository(string dataDir, TimeProvider timeProvider, FakeLogGuard logGuard)
        => new(dataDir, timeProvider, LoggerFactoryExtensions.CreateLogger<SqliteJobRepository>(logGuard));

    private static async Task<List<PrintJob>> CreateSampleJobsAsync(
        SqliteJobRepository repository,
        FakeTimeProvider timeProvider,
        CancellationToken ct)
    {
        (DetectedProtocol Protocol, byte[] Payload)[] items =
        [
            (DetectedProtocol.PostScript, PrintPayloadSamples.CreatePostScriptStandard()),
            (DetectedProtocol.EscPos, PrintPayloadSamples.CreateEscPosStandard()),
            (DetectedProtocol.Cpcl, PrintPayloadSamples.CreateCpclStandard()),
            (DetectedProtocol.Zpl, PrintPayloadSamples.CreateZplStandard()),
            (DetectedProtocol.PlainText, PrintPayloadSamples.CreatePlainTextSample()),
        ];

        List<PrintJob> jobs = [];
        foreach ((DetectedProtocol protocol, byte[] payload) in items)
        {
            timeProvider.Advance(TimeSpan.FromSeconds(1));
            PrintJob job = await repository.CreateQueuedJobAsync(
                Guid.NewGuid(),
                timeProvider.GetUtcNow(),
                protocol,
                payload,
                new RenderParameters(),
                ct).ConfigureAwait(false);
            jobs.Add(job);
        }

        return jobs;
    }

    private static async Task VerifySucceededJobAsync(
        SqliteJobRepository repository,
        PrintJob queued,
        byte[] rawPayload,
        CancellationToken ct)
    {
        await repository.UpdateJobRenderingAsync(queued.Id, new RenderParameters { Dpi = 203 }, ct).ConfigureAwait(false);

        string jobDir = Path.GetDirectoryName(queued.RawPayloadPath)!;
        string page1Path = Path.Combine(jobDir, "page_0001.png");
        string page2Path = Path.Combine(jobDir, "page_0002.png");
        await File.WriteAllBytesAsync(page1Path, [0x89, 0x50, 0x4E, 0x47], ct).ConfigureAwait(false);
        await File.WriteAllBytesAsync(page2Path, [0x89, 0x50, 0x4E, 0x47], ct).ConfigureAwait(false);

        await repository.UpdateJobResultAsync(
            queued.Id,
            PrintJobStatus.Succeeded,
            [
                new RenderedPage(queued.Id, 0, page1Path, 800, 1200),
                new RenderedPage(queued.Id, 1, page2Path, 800, 1200),
            ],
            errorCode: null,
            errorMessage: null,
            ct).ConfigureAwait(false);

        PrintJob? loaded = await repository.GetJobAsync(queued.Id, ct).ConfigureAwait(false);
        loaded.ShouldNotBeNull();
        loaded.Status.ShouldBe(PrintJobStatus.Succeeded);
        loaded.PageCount.ShouldBe(2);
        loaded.Pages.Select(p => p.PageIndex).ShouldBe([0, 1]);
        loaded.ErrorCode.ShouldBeNull();
        loaded.ErrorMessage.ShouldBeNull();
        (await repository.ReadRawPayloadAsync(queued.Id, ct).ConfigureAwait(false)).ShouldBe(rawPayload);
    }

    private static async Task VerifyFailedJobAsync(
        SqliteJobRepository repository,
        PrintJob queued,
        byte[] rawPayload,
        CancellationToken ct)
    {
        await repository.UpdateJobRenderingAsync(queued.Id, new RenderParameters(), ct).ConfigureAwait(false);
        await repository.UpdateJobResultAsync(
            queued.Id,
            PrintJobStatus.Failed,
            [],
            errorCode: "GS_NOT_FOUND",
            errorMessage: "Ghostscript executable missing",
            ct).ConfigureAwait(false);

        PrintJob? loaded = await repository.GetJobAsync(queued.Id, ct).ConfigureAwait(false);
        loaded.ShouldNotBeNull();
        loaded.Status.ShouldBe(PrintJobStatus.Failed);
        loaded.PageCount.ShouldBe(0);
        loaded.Pages.ShouldBeEmpty();
        loaded.ErrorCode.ShouldBe("GS_NOT_FOUND");
        loaded.ErrorMessage.ShouldBe("Ghostscript executable missing");
        (await repository.ReadRawPayloadAsync(queued.Id, ct).ConfigureAwait(false)).ShouldBe(rawPayload);
    }
}
