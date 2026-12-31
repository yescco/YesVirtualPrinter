using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Updating;
using YesVirtualPrinter.UI.ComponentTests.Harness;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;
using YesVirtualPrinter.UI.Views;

namespace YesVirtualPrinter.UI.ComponentTests.Views.MainWindowTests;

public sealed class AppUpdateWorkbenchTests
{
    [AvaloniaTheory]
    [InlineData(1280, 800)]
    [InlineData(1024, 640)]
    public async Task MainWindow_FooterVersionAndCheckButton_DoNotClipOrOverlapAtDesktopSizes(int width, int height)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var updateService = new ScriptedAppUpdateService();
        updateService.EnqueueCheckResult(new UpdateCheckResult(UpdateCheckStatus.UpToDate, SemanticVersion.Parse("1.2.3")));

        await using MainWindowViewModel vm = CreateViewModel(
            new StubListener(new ListenerStartResult(true, BoundPort: 9100)),
            new StubSettingsStore(new AppSettings { AutoCheckForUpdates = false }),
            updateService,
            new RecordingBrowserLauncher(),
            new RecordingShutdownService(),
            new StubVersionProvider("1.2.3"),
            ghostscriptPath: @"C:\ProgramFiles\VeryLongOrganizationName\SubdirOne\SubdirTwo\Ghostscript\bin\gswin64c.exe");

        await vm.InitializeAsync(ct).ConfigureAwait(true);

        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Border footer = window.FindControl<Border>("WorkbenchStatusFooter").ShouldNotBeNull();
            StackPanel updateFooter = window.FindControl<StackPanel>("UpdateFooterPanel").ShouldNotBeNull();
            TextBlock versionText = window.FindControl<TextBlock>("AppVersionText").ShouldNotBeNull();
            Button checkButton = window.FindControl<Button>("CheckForUpdatesButton").ShouldNotBeNull();

            versionText.Text.ShouldBe("v1.2.3");
            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(footer, window);
            LayoutGeometryAssert.ControlsAreNotClipped(footer, updateFooter, versionText, checkButton);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MainWindow_UpdateBannerAndAlertBannerWithExpandedNotes_DoNotOverlapAt1024x640()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        AppUpdateInfo sampleUpdate = CreateSampleUpdate("1.4.0");
        using var updateService = new ScriptedAppUpdateService();
        updateService.EnqueueCheckResult(new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, SemanticVersion.Parse("1.0.0"), sampleUpdate));

        await using MainWindowViewModel vm = CreateViewModel(
            new StubListener(new ListenerStartResult(false, "PORT_IN_USE", "Port 9100 is already in use by another process.")),
            new StubSettingsStore(new AppSettings { AutoCheckForUpdates = false }),
            updateService,
            new RecordingBrowserLauncher(),
            new RecordingShutdownService(),
            new StubVersionProvider("1.0.0"));

        await vm.InitializeAsync(ct).ConfigureAwait(true);
        await vm.AppUpdate.CheckForUpdatesCommand.ExecuteAsync(null).ConfigureAwait(true);
        vm.AppUpdate.ToggleReleaseNotesCommand.Execute(null);

        var window = new MainWindow { DataContext = vm, Width = 1024, Height = 640 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            AssertDualBannerGeometryWithoutOverlap(window);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertDualBannerGeometryWithoutOverlap(MainWindow window)
    {
        PrinterStatusBarView statusBar = window.FindControl<PrinterStatusBarView>("PrinterStatusBarControl").ShouldNotBeNull();
        UpdateBannerView updateBanner = window.FindControl<UpdateBannerView>("UpdateBannerControl").ShouldNotBeNull();
        Border alertBanner = window.FindControl<Border>("AlertBanner").ShouldNotBeNull();
        Border jobQueuePane = window.FindControl<Border>("JobQueuePane").ShouldNotBeNull();
        PreviewCanvasView previewCanvas = window.FindControl<PreviewCanvasView>("PreviewCanvasControl").ShouldNotBeNull();
        ReRenderPanelView reRenderPanel = window.FindControl<ReRenderPanelView>("ReRenderPanelControl").ShouldNotBeNull();
        RawPayloadInspectorView rawPayload = window.FindControl<RawPayloadInspectorView>("RawPayloadControl").ShouldNotBeNull();
        Border footer = window.FindControl<Border>("WorkbenchStatusFooter").ShouldNotBeNull();

        updateBanner.IsVisible.ShouldBeTrue();
        alertBanner.IsVisible.ShouldBeTrue();
        updateBanner.FindControl<Border>("ReleaseNotesContainer").ShouldNotBeNull().IsVisible.ShouldBeTrue();

        LayoutGeometryAssert.ControlsAreNotClipped(
            updateBanner,
            updateBanner.FindControl<Button>("ToggleReleaseNotesButton").ShouldNotBeNull(),
            updateBanner.FindControl<Button>("DownloadUpdateButton").ShouldNotBeNull(),
            updateBanner.FindControl<Button>("SkipVersionButton").ShouldNotBeNull(),
            updateBanner.FindControl<Button>("OpenReleasePageButton").ShouldNotBeNull(),
            updateBanner.FindControl<Button>("DismissUpdateBannerButton").ShouldNotBeNull());

        LayoutGeometryAssert.ControlsDoNotOverlap(
            window,
            statusBar,
            updateBanner,
            alertBanner,
            jobQueuePane,
            previewCanvas,
            reRenderPanel,
            rawPayload,
            footer);
    }

    [AvaloniaFact]
    public async Task StartupUpdateCheck_WhenFailed_StaysSilentAndCleansStaleFiles()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var updateService = new ScriptedAppUpdateService();
        updateService.EnqueueCheckResult(new UpdateCheckResult(
            UpdateCheckStatus.Failed,
            SemanticVersion.Parse("1.0.0"),
            ErrorCode: "UPDATE_NETWORK_ERROR",
            ErrorMessage: "Network unreachable"));

        await using MainWindowViewModel vm = CreateViewModel(
            new StubListener(new ListenerStartResult(true, BoundPort: 9100)),
            new StubSettingsStore(new AppSettings { AutoCheckForUpdates = true }),
            updateService,
            new RecordingBrowserLauncher(),
            new RecordingShutdownService(),
            new StubVersionProvider("1.0.0"));

        await vm.InitializeAsync(ct).ConfigureAwait(true);
        await updateService.WaitForCheckCountAsync(1, ct).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();

        updateService.CleanupCount.ShouldBe(1);
        vm.AppUpdate.State.ShouldBe(AppUpdateBannerState.Hidden);
        vm.AppUpdate.IsBannerVisible.ShouldBeFalse();
        vm.HasAlert.ShouldBeFalse();
    }

    [AvaloniaFact]
    public async Task ManualCheck_IgnoresSkippedVersionAndReportsUpToDateAndError()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        AppUpdateInfo sampleUpdate = CreateSampleUpdate("1.5.0");
        using var updateService = new ScriptedAppUpdateService();
        updateService.EnqueueCheckResult(new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, SemanticVersion.Parse("1.0.0"), sampleUpdate));
        updateService.EnqueueCheckResult(new UpdateCheckResult(UpdateCheckStatus.UpToDate, SemanticVersion.Parse("1.0.0")));
        updateService.EnqueueCheckResult(new UpdateCheckResult(UpdateCheckStatus.Failed, SemanticVersion.Parse("1.0.0"), ErrorCode: "UPDATE_RATE_LIMITED", ErrorMessage: "Rate limit exceeded"));

        var browserLauncher = new RecordingBrowserLauncher();
        await using MainWindowViewModel vm = CreateViewModel(
            new StubListener(new ListenerStartResult(true, BoundPort: 9100)),
            new StubSettingsStore(new AppSettings { AutoCheckForUpdates = false, SkippedUpdateVersion = "1.5.0" }),
            updateService,
            browserLauncher,
            new RecordingShutdownService(),
            new StubVersionProvider("1.0.0"));

        await vm.InitializeAsync(ct).ConfigureAwait(true);

        await vm.AppUpdate.CheckForUpdatesCommand.ExecuteAsync(null).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();
        updateService.LastIgnoreSkipped.ShouldBeTrue();
        vm.AppUpdate.State.ShouldBe(AppUpdateBannerState.Available);
        vm.AppUpdate.AvailableUpdate.ShouldBe(sampleUpdate);

        await vm.AppUpdate.CheckForUpdatesCommand.ExecuteAsync(null).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();
        vm.AppUpdate.FooterStatusText.ShouldBe("已是最新");

        await vm.AppUpdate.CheckForUpdatesCommand.ExecuteAsync(null).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();
        vm.AppUpdate.State.ShouldBe(AppUpdateBannerState.Error);
        vm.AppUpdate.BannerHeadlineText.ShouldBe("Rate limit exceeded");

        vm.AppUpdate.OpenReleasePageCommand.Execute(null);
        browserLauncher.OpenedUris.Count.ShouldBe(1);
        browserLauncher.OpenedUris[0].ShouldBe(UpdateUrlPolicy.ReleasesPageUri);
    }

    [AvaloniaFact]
    public async Task DownloadCancelAndRestartInstallFlow_StopsListenerWaitsPipelineAndRestartsOnHandoffFailure()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        AppUpdateInfo sampleUpdate = CreateSampleUpdate("1.4.0");
        using var updateService = new ScriptedAppUpdateService();
        updateService.EnqueueCheckResult(new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, SemanticVersion.Parse("1.0.0"), sampleUpdate));

        var listener = new StubListener(new ListenerStartResult(true, BoundPort: 9100));
        var pipeline = new RecordingPipeline();
        var shutdown = new RecordingShutdownService();

        await using MainWindowViewModel vm = CreateViewModel(
            listener,
            new StubSettingsStore(new AppSettings { AutoCheckForUpdates = false }),
            updateService,
            new RecordingBrowserLauncher(),
            shutdown,
            new StubVersionProvider("1.0.0"),
            pipeline);

        await vm.InitializeAsync(ct).ConfigureAwait(true);
        await vm.AppUpdate.CheckForUpdatesCommand.ExecuteAsync(null).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();

        await VerifyCancelledDownloadRestoresAvailableAsync(vm, updateService, ct).ConfigureAwait(true);
        await VerifyHandoffFailureRestoresListenerThenSuccessShutsDownAsync(vm, updateService, listener, pipeline, shutdown).ConfigureAwait(true);
    }

    private static async Task VerifyCancelledDownloadRestoresAvailableAsync(
        MainWindowViewModel vm,
        ScriptedAppUpdateService updateService,
        CancellationToken ct)
    {
        var cancelDownloadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        updateService.DownloadHandler = async (_, progress, token) =>
        {
            progress?.Report(new UpdateDownloadProgress(512, 1024, UpdateDownloadStage.DownloadingInstaller));
            cancelDownloadStarted.TrySetResult();
            await Task.Delay(TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
            return new UpdateDownloadResult(false, IsCancelled: true);
        };

        Task cancelledDownloadTask = vm.AppUpdate.DownloadUpdateCommand.ExecuteAsync(null);
        await cancelDownloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();
        vm.AppUpdate.State.ShouldBe(AppUpdateBannerState.Downloading);
        vm.AppUpdate.DownloadProgressPercent.ShouldBe(50.0);

        vm.AppUpdate.CancelDownloadCommand.Execute(null);
        await cancelledDownloadTask.ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();
        vm.AppUpdate.State.ShouldBe(AppUpdateBannerState.Available);
    }

    private static async Task VerifyHandoffFailureRestoresListenerThenSuccessShutsDownAsync(
        MainWindowViewModel vm,
        ScriptedAppUpdateService updateService,
        StubListener listener,
        RecordingPipeline pipeline,
        RecordingShutdownService shutdown)
    {
        updateService.DownloadHandler = (_, _, _) =>
            Task.FromResult(new UpdateDownloadResult(true, @"C:\data\updates\YesVirtualPrinter-1.4.0-win-x64.msi", "abc"));
        await vm.AppUpdate.DownloadUpdateCommand.ExecuteAsync(null).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();
        vm.AppUpdate.State.ShouldBe(AppUpdateBannerState.ReadyToInstall);
        vm.AppUpdate.CanRestartAndInstall.ShouldBeTrue();

        updateService.NextLaunchResult = new UpdateLaunchResult(false, "UPDATE_HANDOFF_FAILED", "Launch failed");
        await vm.AppUpdate.RestartAndInstallCommand.ExecuteAsync(null).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();
        listener.StopCallCount.ShouldBe(1);
        pipeline.WaitForIdleCallCount.ShouldBe(1);
        listener.StartCallCount.ShouldBe(2);
        shutdown.RequestCount.ShouldBe(0);
        vm.AppUpdate.State.ShouldBe(AppUpdateBannerState.Error);

        await vm.AppUpdate.DownloadUpdateCommand.ExecuteAsync(null).ConfigureAwait(true);
        updateService.NextLaunchResult = new UpdateLaunchResult(true);
        await vm.AppUpdate.RestartAndInstallCommand.ExecuteAsync(null).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();
        pipeline.WaitForIdleCallCount.ShouldBe(2);
        shutdown.RequestCount.ShouldBe(1);
    }

    [AvaloniaFact]
    public async Task SkipVersionCommand_PersistsSkippedUpdateVersionAndHidesBanner()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        AppUpdateInfo sampleUpdate = CreateSampleUpdate("2.0.0");
        var settingsStore = new StubSettingsStore(new AppSettings { AutoCheckForUpdates = false });
        using var updateService = new ScriptedAppUpdateService();
        updateService.EnqueueCheckResult(new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, SemanticVersion.Parse("1.0.0"), sampleUpdate));

        await using MainWindowViewModel vm = CreateViewModel(
            new StubListener(new ListenerStartResult(true, BoundPort: 9100)),
            settingsStore,
            updateService,
            new RecordingBrowserLauncher(),
            new RecordingShutdownService(),
            new StubVersionProvider("1.0.0"));

        await vm.InitializeAsync(ct).ConfigureAwait(true);
        await vm.AppUpdate.CheckForUpdatesCommand.ExecuteAsync(null).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();

        await vm.AppUpdate.SkipVersionCommand.ExecuteAsync(null).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();

        vm.AppUpdate.State.ShouldBe(AppUpdateBannerState.Hidden);
        settingsStore.LastSavedSettings.ShouldNotBeNull();
        settingsStore.LastSavedSettings.SkippedUpdateVersion.ShouldBe("2.0.0");
    }

    private static AppUpdateInfo CreateSampleUpdate(string version)
    {
        var semver = SemanticVersion.Parse(version);
        return new AppUpdateInfo(
            Version: semver,
            TagName: semver.DisplayTag,
            Title: $"Yes Virtual Printer {semver.DisplayTag}",
            ReleaseNotes: "Highlights\n• Improved printer reliability\n• Added SHA-256 verification",
            ReleasePageUri: new Uri($"https://github.com/yescco/YesVirtualPrinter/releases/tag/{semver.DisplayTag}"),
            InstallerFileName: $"YesVirtualPrinter-{semver.NormalizedVersion}-win-x64.msi",
            InstallerDownloadUri: new Uri($"https://github.com/yescco/YesVirtualPrinter/releases/download/{semver.DisplayTag}/YesVirtualPrinter-{semver.NormalizedVersion}-win-x64.msi"),
            InstallerSizeBytes: 52_428_800,
            ChecksumDownloadUri: new Uri($"https://github.com/yescco/YesVirtualPrinter/releases/download/{semver.DisplayTag}/SHA256SUMS.txt"),
            PublishedAtUtc: new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero),
            IsPrerelease: semver.IsPrerelease);
    }

    private static MainWindowViewModel CreateViewModel(
        IRawTcpPrintListener listener,
        ISettingsStore settingsStore,
        IAppUpdateService updateService,
        IExternalBrowserLauncher browserLauncher,
        IApplicationShutdownService shutdownService,
        IAppVersionProvider versionProvider,
        IPrintJobPipeline? pipeline = null,
        string? ghostscriptPath = @"C:\tools\gs\bin\gswin64c.exe")
    {
        return new MainWindowViewModel(
            new StubJobRepository(),
            settingsStore,
            pipeline ?? new RecordingPipeline(),
            listener,
            new StubGhostscriptLocator(ghostscriptPath),
            new StubWindowsPrinterManager(),
            new StubFileDialogService(),
            NullLogger<MainWindowViewModel>.Instance,
            versionProvider,
            updateService,
            browserLauncher,
            shutdownService);
    }

    private sealed class ScriptedAppUpdateService : IAppUpdateService, IDisposable
    {
        private readonly Queue<UpdateCheckResult> _checkResults = new();
        private readonly SemaphoreSlim _checkSignal = new(0);

        public int CheckCount { get; private set; }
        public int CleanupCount { get; private set; }
        public bool LastIgnoreSkipped { get; private set; }
        public UpdateLaunchResult NextLaunchResult { get; set; } = new(true);
        public Func<AppUpdateInfo, IProgress<UpdateDownloadProgress>?, CancellationToken, Task<UpdateDownloadResult>>? DownloadHandler { get; set; }

        public void EnqueueCheckResult(UpdateCheckResult result) => _checkResults.Enqueue(result);

        public async Task WaitForCheckCountAsync(int expectedCount, CancellationToken ct)
        {
            while (CheckCount < expectedCount)
            {
                await _checkSignal.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(true);
            }
        }

        public Task<UpdateCheckResult> CheckForUpdatesAsync(
            bool includePrereleases,
            string? skippedVersion,
            bool ignoreSkippedVersion,
            CancellationToken cancellationToken = default)
        {
            LastIgnoreSkipped = ignoreSkippedVersion;
            CheckCount++;
            UpdateCheckResult result = _checkResults.Count > 0
                ? _checkResults.Dequeue()
                : new UpdateCheckResult(UpdateCheckStatus.UpToDate, SemanticVersion.Parse("1.0.0"));
            _checkSignal.Release();
            return Task.FromResult(result);
        }

        public Task<UpdateDownloadResult> DownloadAndVerifyAsync(
            AppUpdateInfo update,
            IProgress<UpdateDownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (DownloadHandler is not null)
            {
                return DownloadHandler(update, progress, cancellationToken);
            }

            return Task.FromResult(new UpdateDownloadResult(false, ErrorCode: "UNEXPECTED"));
        }

        public Task<UpdateLaunchResult> LaunchInstallerAndHandoffAsync(
            string verifiedInstallerPath,
            CancellationToken cancellationToken = default)
            => Task.FromResult(NextLaunchResult);

        public void CleanupStaleUpdateFiles() => CleanupCount++;

        public void Dispose() => _checkSignal.Dispose();
    }

    private sealed class RecordingBrowserLauncher : IExternalBrowserLauncher
    {
        public List<Uri> OpenedUris { get; } = [];

        public bool TryOpenReleasePage(Uri uri)
        {
            OpenedUris.Add(uri);
            return true;
        }
    }

    private sealed class RecordingShutdownService : IApplicationShutdownService
    {
        public int RequestCount { get; private set; }

        public void RequestShutdown() => RequestCount++;
    }

    private sealed class StubVersionProvider(string version) : IAppVersionProvider
    {
        public SemanticVersion CurrentVersion { get; } = SemanticVersion.Parse(version);
        public string DisplayVersion => CurrentVersion.DisplayTag;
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

    private sealed class StubSettingsStore(AppSettings current) : ISettingsStore
    {
        private AppSettings _settings = current;
        public AppSettings? LastSavedSettings { get; private set; }

        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(_settings);

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            _settings = settings;
            LastSavedSettings = settings;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingPipeline : IPrintJobPipeline
    {
        public int WaitForIdleCallCount { get; private set; }
        public event EventHandler<PrintJobChangedEventArgs>? JobChanged { add { _ = value; } remove { _ = value; } }
        public event EventHandler<FrameRejectedEventArgs>? FrameRejected { add { _ = value; } remove { _ = value; } }
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<PrintJob> EnqueueRawAsync(byte[] rawPayload, RenderParameters? overrideParameters = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PrintJob> ReRenderAsync(Guid jobId, RenderParameters newParameters, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PrintJob> ReplayAsync(Guid jobId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void NotifyFrameRejected(FrameRejectedEventArgs args) { _ = args; }

        public Task<bool> WaitForIdleAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            WaitForIdleCallCount++;
            return Task.FromResult(true);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubListener(ListenerStartResult startResult) : IRawTcpPrintListener
    {
        private bool _isListening;
        public int StartCallCount { get; private set; }
        public int StopCallCount { get; private set; }
        public bool IsListening => _isListening;
        public int BoundPort => _isListening ? startResult.BoundPort : 0;
        public string? LastError => _isListening ? null : startResult.ErrorMessage;
        public long BufferedChunkCount => 0;
        public event EventHandler? StateChanged { add { _ = value; } remove { _ = value; } }
        public event EventHandler? ChunkBuffered { add { _ = value; } remove { _ = value; } }
        public event EventHandler<FrameRejectedEventArgs>? FrameRejected { add { _ = value; } remove { _ = value; } }

        public Task<ListenerStartResult> StartAsync(int port, int idleFrameTimeoutMs, long maxPayloadBytes, CancellationToken cancellationToken = default)
        {
            StartCallCount++;
            _isListening = startResult.Success;
            return Task.FromResult(startResult);
        }

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            StopCallCount++;
            _isListening = false;
            return Task.CompletedTask;
        }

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
            Task.FromResult(new AdminTaskResult(true, null, "Not Registered", PrinterRegistrationState.NotRegistered));
    }

    private sealed class StubFileDialogService : IFileDialogService
    {
        public Task<string?> PickSaveFileAsync(string title, string suggestedFileName, string extensionFilterName, string extension, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickExecutableFileAsync(string title, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
