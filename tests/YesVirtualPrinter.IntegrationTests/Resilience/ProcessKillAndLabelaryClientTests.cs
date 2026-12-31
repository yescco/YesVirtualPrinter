using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using SkiaSharp;
using Xunit;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Protocol;
using YesVirtualPrinter.Infrastructure.Rendering;
using YesVirtualPrinter.Infrastructure.Windows;
using YesVirtualPrinter.IntegrationTests.Harness;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;

namespace YesVirtualPrinter.IntegrationTests.Resilience;

public sealed class ProcessKillAndLabelaryClientTests
{
    [Fact]
    public async Task ProcessRunner_WhenTimeoutElapses_KillsProcessTreeAndReportsTimedOut()
    {
        using var tempDir = new TempDirectoryScope("process-kill");
        using var logGuard = new FakeLogGuard();
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        var runner = new ProcessRunner(timeProvider, LoggerFactoryExtensions.CreateLogger<ProcessRunner>(logGuard));

        string startedFlag = tempDir.GetPath("child-started.flag");
        TaskCompletionSource startedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new FileSystemWatcher(tempDir.DirectoryPath, "child-started.flag");
        watcher.Created += (_, _) => startedTcs.TrySetResult();
        watcher.EnableRaisingEvents = true;

        string escapedFlag = startedFlag.Replace("'", "''", StringComparison.Ordinal);
        var request = new ProcessRunRequest(
            "pwsh",
            ["-NoProfile", "-NonInteractive", "-Command", $"[System.IO.File]::WriteAllText('{escapedFlag}', '1'); Start-Sleep -Seconds 60"],
            TimeSpan.FromSeconds(3));

        Task<ProcessRunResult> runTask = runner.RunAsync(request, TestContext.Current.CancellationToken);

        if (!File.Exists(startedFlag))
        {
            await startedTcs.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
        }

        timeProvider.Advance(TimeSpan.FromSeconds(4));

        ProcessRunResult result = await runTask;
        result.TimedOut.ShouldBeTrue();
        result.ProcessId.ShouldNotBeNull();
        HasProcessExited(result.ProcessId.Value).ShouldBeTrue();
        logGuard.AssertClean();
    }

    [Fact]
    public async Task PostScriptGhostscriptRenderer_MissingGs_ReturnsGsNotFoundError()
    {
        using var tempDir = new TempDirectoryScope("ps-missing-gs");
        using var logGuard = new FakeLogGuard();
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        var realRunner = new ProcessRunner(timeProvider, LoggerFactoryExtensions.CreateLogger<ProcessRunner>(logGuard));
        var launcher = new ControlledFakeProcessLauncher(realRunner);

        var renderer = new PostScriptGhostscriptRenderer(
            new StubGhostscriptLocator(null),
            launcher,
            new StubSettingsStore(new AppSettings()),
            LoggerFactoryExtensions.CreateLogger<PostScriptGhostscriptRenderer>(logGuard));

        renderer.CanRender(DetectedProtocol.PostScript).ShouldBeTrue();
        byte[] payload = PrintPayloadSamples.CreatePostScriptStandard();

        RenderOutput output = await renderer.RenderAsync(
            CreateJob(DetectedProtocol.PostScript, payload.Length),
            payload,
            tempDir.DirectoryPath,
            TestContext.Current.CancellationToken);

        output.Success.ShouldBeFalse();
        output.ErrorCode.ShouldBe("GS_NOT_FOUND");
        output.Pages.ShouldBeEmpty();
        launcher.RecordedInvocations.ShouldBeEmpty();
        launcher.Verify();
        logGuard.AssertClean();
    }

    [Fact]
    public async Task PostScriptGhostscriptRenderer_MultiPageAndTimeout_EnforceSaferArgsAndProcessTreeKill()
    {
        using var tempDir = new TempDirectoryScope("ps-multipage-timeout");
        using var logGuard = new FakeLogGuard();
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        var realRunner = new ProcessRunner(timeProvider, LoggerFactoryExtensions.CreateLogger<ProcessRunner>(logGuard));
        var launcher = new ControlledFakeProcessLauncher(realRunner);

        var settings = new AppSettings { PostScriptTimeout = TimeSpan.FromSeconds(5) };
        var renderer = new PostScriptGhostscriptRenderer(
            new StubGhostscriptLocator(@"C:\gs\bin\gswin64c.exe"),
            launcher,
            new StubSettingsStore(settings),
            LoggerFactoryExtensions.CreateLogger<PostScriptGhostscriptRenderer>(logGuard));

        byte[] payload = PrintPayloadSamples.CreatePostScriptStandard();
        launcher.ExpectGhostscriptPages(pageCount: 2);

        RenderOutput okOutput = await renderer.RenderAsync(
            CreateJob(DetectedProtocol.PostScript, payload.Length, new RenderParameters { Dpi = 150 }),
            payload,
            tempDir.GetPath("ok"),
            TestContext.Current.CancellationToken);

        okOutput.Success.ShouldBeTrue(okOutput.ErrorMessage);
        okOutput.Pages.Count.ShouldBe(2);
        okOutput.Pages.Select(p => p.PageIndex).ShouldBe([0, 1]);
        okOutput.Pages[0].ImagePath.ShouldExistAsNonEmptyFile();
        okOutput.Pages[1].ImagePath.ShouldExistAsNonEmptyFile();
        launcher.RecordedInvocations[0].Request.Arguments.ShouldContain(a => string.Equals(a, "-dSAFER", StringComparison.Ordinal));

        string timeoutDir = tempDir.GetPath("timeout");
        Directory.CreateDirectory(timeoutDir);
        string startedFlag = Path.Combine(timeoutDir, "gs-started.flag");
        TaskCompletionSource startedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new FileSystemWatcher(timeoutDir, "gs-started.flag");
        watcher.Created += (_, _) => startedTcs.TrySetResult();
        watcher.EnableRaisingEvents = true;

        launcher.ExpectGhostscriptHangUntilKilled(startedFlag);
        Task<RenderOutput> timeoutTask = renderer.RenderAsync(
            CreateJob(DetectedProtocol.PostScript, payload.Length),
            payload,
            timeoutDir,
            TestContext.Current.CancellationToken);

        if (!File.Exists(startedFlag))
        {
            await startedTcs.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
        }

        timeProvider.Advance(TimeSpan.FromSeconds(6));
        RenderOutput timedOutOutput = await timeoutTask;

        timedOutOutput.Success.ShouldBeFalse();
        timedOutOutput.ErrorCode.ShouldBe("GS_TIMEOUT");
        launcher.Verify();
        logGuard.AssertClean();
    }

    [Fact]
    public async Task ZplLabelaryRenderer_MultiPageSuccessAndDeadStubDetection()
    {
        using var tempDir = new TempDirectoryScope("zpl-labelary-ok");
        using var logGuard = new FakeLogGuard();
        byte[] payload = PrintPayloadSamples.CreateZplStandard();
        ZplDimensions dims = ZplDimensionEstimator.Estimate(payload, new RenderParameters { Dpi = 203 });
        string expectedPrefix = FormatLabelaryPrefix(dims);

        await using var okServer = new LoopbackLabelaryServer();
        byte[] pngBytes = CreateSamplePngBytes();
        okServer.ExpectPngPage($"{expectedPrefix}/0/", pngBytes, totalCount: 2);
        okServer.ExpectPngPage($"{expectedPrefix}/1/", pngBytes, totalCount: 2);

        using var httpClient = new HttpClient();
        var okRenderer = new ZplLabelaryRenderer(
            httpClient,
            new StubSettingsStore(new AppSettings { LabelaryBaseUrl = okServer.BaseUrl }),
            LoggerFactoryExtensions.CreateLogger<ZplLabelaryRenderer>(logGuard));

        okRenderer.CanRender(DetectedProtocol.Zpl).ShouldBeTrue();
        RenderOutput okOutput = await okRenderer.RenderAsync(
            CreateJob(DetectedProtocol.Zpl, payload.Length, new RenderParameters { Dpi = 203 }),
            payload,
            tempDir.GetPath("ok"),
            TestContext.Current.CancellationToken);

        okOutput.Success.ShouldBeTrue(okOutput.ErrorMessage);
        okOutput.Pages.Count.ShouldBe(2);
        await okServer.VerifyAndStopAsync();

        await using var deadStubServer = new LoopbackLabelaryServer();
        deadStubServer.ExpectPngPage($"{expectedPrefix}/0/", pngBytes, totalCount: 1, minHits: 1);
        InvalidOperationException deadStubEx = await Should.ThrowAsync<InvalidOperationException>(
            () => deadStubServer.VerifyAndStopAsync());
        deadStubEx.Message.ShouldContain("Dead Stub");
        logGuard.AssertClean();
    }

    [Fact]
    public async Task ZplLabelaryRenderer_Http429AndTimeout_ReturnDiagnosticFailures()
    {
        using var tempDir = new TempDirectoryScope("zpl-labelary-err");
        using var logGuard = new FakeLogGuard();
        byte[] payload = PrintPayloadSamples.CreateZplStandard();
        ZplDimensions dims = ZplDimensionEstimator.Estimate(payload, new RenderParameters { Dpi = 203 });
        string expectedPrefix = FormatLabelaryPrefix(dims);
        byte[] pngBytes = CreateSamplePngBytes();

        using var httpClient = new HttpClient();
        await using var rateLimitServer = new LoopbackLabelaryServer();
        rateLimitServer.ExpectStatus($"{expectedPrefix}/0/", 429, "Rate limit exceeded");
        var rateLimitRenderer = new ZplLabelaryRenderer(
            httpClient,
            new StubSettingsStore(new AppSettings { LabelaryBaseUrl = rateLimitServer.BaseUrl }),
            LoggerFactoryExtensions.CreateLogger<ZplLabelaryRenderer>(logGuard));

        RenderOutput rateLimitOutput = await rateLimitRenderer.RenderAsync(
            CreateJob(DetectedProtocol.Zpl, payload.Length, new RenderParameters { Dpi = 203 }),
            payload,
            tempDir.GetPath("rate-limit"),
            TestContext.Current.CancellationToken);

        rateLimitOutput.Success.ShouldBeFalse();
        rateLimitOutput.ErrorCode.ShouldNotBeBlank();
        await rateLimitServer.VerifyAndStopAsync();

        await using var slowServer = new LoopbackLabelaryServer();
        slowServer.ExpectRequest(
            $"{expectedPrefix}/0/",
            (_, _) => Task.FromResult(new LabelaryStubResponse(200, pngBytes, Delay: TimeSpan.FromSeconds(5))));

        var timeoutRenderer = new ZplLabelaryRenderer(
            httpClient,
            new StubSettingsStore(new AppSettings
            {
                LabelaryBaseUrl = slowServer.BaseUrl,
                LabelaryPageTimeout = TimeSpan.FromMilliseconds(150),
            }),
            LoggerFactoryExtensions.CreateLogger<ZplLabelaryRenderer>(logGuard));

        RenderOutput timeoutOutput = await timeoutRenderer.RenderAsync(
            CreateJob(DetectedProtocol.Zpl, payload.Length, new RenderParameters { Dpi = 203 }),
            payload,
            tempDir.GetPath("timeout"),
            TestContext.Current.CancellationToken);

        timeoutOutput.Success.ShouldBeFalse();
        timeoutOutput.ErrorCode.ShouldNotBeBlank();
        await slowServer.VerifyAndStopAsync();
        logGuard.AssertClean();
    }

    [Fact]
    public async Task UacPrinterManager_HandlesResultFileLifecycleWppAndElevationCancelled()
    {
        using var logGuard = new FakeLogGuard();
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        var realRunner = new ProcessRunner(timeProvider, LoggerFactoryExtensions.CreateLogger<ProcessRunner>(logGuard));
        var launcher = new ControlledFakeProcessLauncher(realRunner);

        var manager = new UacPrinterManager(
            launcher,
            new StubSpoolerAdminService(),
            () => @"C:\Program Files\YesVirtualPrinter\YesVirtualPrinter.App.exe",
            LoggerFactoryExtensions.CreateLogger<UacPrinterManager>(logGuard));

        launcher.ExpectUacElevation(new AdminTaskResult(true, null, "Registered", PrinterRegistrationState.Registered));
        AdminTaskResult registered = await manager.RegisterPrinterAsync("Yes Virtual Printer", 9100, TestContext.Current.CancellationToken);
        registered.Success.ShouldBeTrue();
        registered.RegistrationState.ShouldBe(PrinterRegistrationState.Registered);

        string? resultFileArg = ExtractResultFilePath(launcher.RecordedInvocations[0].Request.Arguments);
        resultFileArg.ShouldNotBeBlank();
        File.Exists(resultFileArg).ShouldBeFalse();

        launcher.ExpectUacElevation(new AdminTaskResult(false, "WPP_ENABLED", "WPP active", PrinterRegistrationState.ProtectedPrintModeBlocked));
        AdminTaskResult wpp = await manager.RegisterPrinterAsync("Yes Virtual Printer", 9100, TestContext.Current.CancellationToken);
        wpp.Success.ShouldBeFalse();
        wpp.ErrorCode.ShouldBe("WPP_ENABLED");
        wpp.RegistrationState.ShouldBe(PrinterRegistrationState.ProtectedPrintModeBlocked);

        launcher.ExpectUacElevation(new AdminTaskResult(false, null, string.Empty, PrinterRegistrationState.Unknown), isElevationCancelled: true);
        AdminTaskResult cancelled = await manager.UnregisterPrinterAsync("Yes Virtual Printer", 9100, TestContext.Current.CancellationToken);
        cancelled.Success.ShouldBeFalse();
        cancelled.RegistrationState.ShouldBe(PrinterRegistrationState.ElevationCancelled);

        launcher.Verify();
        logGuard.AssertClean();
    }

    private static bool HasProcessExited(int pid)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static string? ExtractResultFilePath(IReadOnlyList<string> args)
    {
        for (int i = 0; i < args.Count - 1; i++)
        {
            if (string.Equals(args[i], "--result-file", StringComparison.Ordinal))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static PrintJob CreateJob(DetectedProtocol protocol, int payloadLength, RenderParameters? parameters = null) => new()
    {
        Id = Guid.NewGuid(),
        SequenceNumber = 1,
        ReceivedAtUtc = TestTimeBaseline.DefaultUtcNow,
        Protocol = protocol,
        Status = PrintJobStatus.Rendering,
        PayloadByteLength = payloadLength,
        RenderParameters = parameters ?? new RenderParameters(),
    };

    private static byte[] CreateSamplePngBytes()
    {
        using var bitmap = new SKBitmap(8, 8);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var paint = new SKPaint { Color = SKColors.Black };
        canvas.DrawRect(2, 2, 4, 4, paint);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static string FormatLabelaryPrefix(ZplDimensions dims) => string.Create(
        CultureInfo.InvariantCulture,
        $"/v1/printers/{dims.Dpmm}dpmm/labels/{dims.WidthInches:0.00}x{dims.HeightInches:0.00}");

    private sealed class StubGhostscriptLocator(string? resolvedPath) : IGhostscriptPathLocator
    {
        public string? ResolvePath(string? configuredPath) => resolvedPath;
    }

    private sealed class StubSettingsStore(AppSettings initialSettings) : ISettingsStore
    {
        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(initialSettings);

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class StubSpoolerAdminService : IWindowsSpoolerAdminService
    {
        public Task<AdminTaskResult> GetStatusAsync(string printerName, int port, CancellationToken cancellationToken = default)
            => Task.FromResult(new AdminTaskResult(true, null, "NotRegistered", PrinterRegistrationState.NotRegistered));

        public Task<AdminTaskResult> RegisterAsync(string printerName, int port, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<AdminTaskResult> UnregisterAsync(string printerName, int port, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
