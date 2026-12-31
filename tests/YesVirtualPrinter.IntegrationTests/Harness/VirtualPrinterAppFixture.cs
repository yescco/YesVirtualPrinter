using System.Net;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using Avalonia.Threading;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using YesVirtualPrinter.App;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Updating;
using YesVirtualPrinter.Infrastructure.Windows;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;
using YesVirtualPrinter.UI.ViewModels;
using YesVirtualPrinter.UI.Views;

namespace YesVirtualPrinter.IntegrationTests.Harness;

/// <summary>
/// Full-stack headless workbench test fixture wiring <see cref="AppComposition"/> with isolated
/// persistence, fake clock, loopback HTTP/process boundaries, and exception-safe cleanup.
/// </summary>
public sealed class VirtualPrinterAppFixture : IAsyncDisposable
{
    private readonly bool _overrideGhostscriptLocator;
    private readonly string? _ghostscriptPath;
    private ServiceProvider _serviceProvider;
    private bool _verified;
    private bool _disposed;

    private VirtualPrinterAppFixture(
        TempDirectoryScope tempDirectory,
        FakeLogGuard logGuard,
        FakeTimeProvider timeProvider,
        FakeFileDialogService fileDialogService,
        LoopbackLabelaryServer labelaryServer,
        ControlledFakeProcessLauncher processLauncher,
        bool overrideGhostscriptLocator,
        string? ghostscriptPath,
        ServiceProvider serviceProvider,
        MainWindowViewModel viewModel,
        MainWindow window)
    {
        TempDirectory = tempDirectory;
        LogGuard = logGuard;
        TimeProvider = timeProvider;
        FileDialogService = fileDialogService;
        LabelaryServer = labelaryServer;
        ProcessLauncher = processLauncher;
        _overrideGhostscriptLocator = overrideGhostscriptLocator;
        _ghostscriptPath = ghostscriptPath;
        _serviceProvider = serviceProvider;
        ViewModel = viewModel;
        Window = window;
    }

    /// <summary>Gets the isolated temporary persistence directory.</summary>
    public TempDirectoryScope TempDirectory { get; }

    /// <summary>Gets the runtime log guard capturing all application logs.</summary>
    public FakeLogGuard LogGuard { get; }

    /// <summary>Gets the deterministic fake time provider.</summary>
    public FakeTimeProvider TimeProvider { get; }

    /// <summary>Gets the scriptable fake file dialog service.</summary>
    public FakeFileDialogService FileDialogService { get; }

    /// <summary>Gets the loopback Labelary HTTP test server.</summary>
    public LoopbackLabelaryServer LabelaryServer { get; }

    /// <summary>Gets the hybrid fake process launcher.</summary>
    public ControlledFakeProcessLauncher ProcessLauncher { get; }

    /// <summary>Gets the main workbench view model.</summary>
    public MainWindowViewModel ViewModel { get; private set; }

    /// <summary>Gets the headless <see cref="MainWindow"/>.</summary>
    public MainWindow Window { get; private set; }

    /// <summary>Gets the loopback TCP listener.</summary>
    public IRawTcpPrintListener Listener => _serviceProvider.GetRequiredService<IRawTcpPrintListener>();

    /// <summary>Gets the print job pipeline.</summary>
    public IPrintJobPipeline Pipeline => _serviceProvider.GetRequiredService<IPrintJobPipeline>();

    /// <summary>Gets the job persistence repository.</summary>
    public IJobRepository Repository => _serviceProvider.GetRequiredService<IJobRepository>();

    /// <summary>Gets the settings store.</summary>
    public ISettingsStore SettingsStore => _serviceProvider.GetRequiredService<ISettingsStore>();

    /// <summary>
    /// Creates, initializes, and shows a headless <see cref="VirtualPrinterAppFixture"/> instance.
    /// </summary>
    /// <param name="settingsOverride">Optional initial settings customizer.</param>
    /// <param name="overrideGhostscriptLocator">Whether to override <see cref="IGhostscriptPathLocator"/>.</param>
    /// <param name="ghostscriptPath">Ghostscript path returned when <paramref name="overrideGhostscriptLocator"/> is true.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An initialized fixture ready for black-box UI and TCP assertions.</returns>
    public static async Task<VirtualPrinterAppFixture> CreateAsync(
        Func<AppSettings, AppSettings>? settingsOverride = null,
        bool overrideGhostscriptLocator = false,
        string? ghostscriptPath = null,
        CancellationToken cancellationToken = default)
    {
        var tempDirectory = new TempDirectoryScope("yvp-app-fixture");
        var logGuard = new FakeLogGuard();
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        var fileDialogService = new FakeFileDialogService();
        var labelaryServer = new LoopbackLabelaryServer();
        var realRunner = new ProcessRunner(timeProvider, LoggerFactoryExtensions.CreateLogger<ProcessRunner>(logGuard));
        var processLauncher = new ControlledFakeProcessLauncher(realRunner);

        ServiceProvider serviceProvider = BuildTestServiceProvider(
            tempDirectory.DirectoryPath,
            logGuard,
            timeProvider,
            fileDialogService,
            processLauncher,
            overrideGhostscriptLocator,
            ghostscriptPath);

        try
        {
            var settingsStore = serviceProvider.GetRequiredService<ISettingsStore>();
            AppSettings baseSettings = (await settingsStore.LoadAsync(cancellationToken).ConfigureAwait(true)) with
            {
                ListenPort = 0,
                LabelaryBaseUrl = labelaryServer.BaseUrl,
            };
            AppSettings finalSettings = settingsOverride is null ? baseSettings : settingsOverride(baseSettings);
            await settingsStore.SaveAsync(finalSettings, cancellationToken).ConfigureAwait(true);

            var viewModel = serviceProvider.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow(viewModel);
            var fixture = new VirtualPrinterAppFixture(
                tempDirectory,
                logGuard,
                timeProvider,
                fileDialogService,
                labelaryServer,
                processLauncher,
                overrideGhostscriptLocator,
                ghostscriptPath,
                serviceProvider,
                viewModel,
                window);

            window.Show();
            Dispatcher.UIThread.RunJobs();
            await viewModel.InitializeAsync(cancellationToken).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();
            return fixture;
        }
        catch
        {
            await serviceProvider.DisposeAsync().ConfigureAwait(true);
            await labelaryServer.DisposeAsync().ConfigureAwait(true);
            SqliteConnection.ClearAllPools();
            tempDirectory.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Sends raw payload bytes over a real loopback TCP connection to the active listener port.
    /// </summary>
    /// <param name="payload">Raw bytes to transmit.</param>
    /// <param name="closeAfterSend">Whether to half-close the send side (EOF) immediately.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task SendTcpPayloadAsync(
        byte[] payload,
        bool closeAfterSend = true,
        CancellationToken cancellationToken = default)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, Listener.BoundPort, cancellationToken).ConfigureAwait(false);
        NetworkStream stream = client.GetStream();
        await using (stream.ConfigureAwait(false))
        {
            await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            if (closeAfterSend)
            {
                client.Client.Shutdown(SocketShutdown.Send);
            }
        }
    }

    /// <summary>
    /// Waits deterministically until <see cref="IRawTcpPrintListener.BufferedChunkCount"/> reaches <paramref name="targetCount"/>.
    /// </summary>
    /// <param name="targetCount">Minimum chunk count expected.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task WaitForChunkBufferedAsync(long targetCount, CancellationToken cancellationToken = default)
    {
        if (Listener.BufferedChunkCount >= targetCount)
        {
            return;
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(object? _, EventArgs __)
        {
            if (Listener.BufferedChunkCount >= targetCount)
            {
                tcs.TrySetResult();
            }
        }

        Listener.ChunkBuffered += Handler;
        try
        {
            if (Listener.BufferedChunkCount < targetCount)
            {
                await tcs.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(true);
            }
        }
        finally
        {
            Listener.ChunkBuffered -= Handler;
        }
    }

    /// <summary>
    /// Waits deterministically until a job matching <paramref name="predicate"/> reaches a terminal state and updates UI state.
    /// </summary>
    /// <param name="predicate">Predicate matching the target job.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matching <see cref="PrintJobItemViewModel"/>.</returns>
    public async Task<PrintJobItemViewModel> WaitForJobAsync(
        Func<PrintJobItemViewModel, bool> predicate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        using var signal = new SemaphoreSlim(0);
        using var tracker = new JobSignalTracker(ViewModel, Pipeline, signal);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));

        while (true)
        {
            Dispatcher.UIThread.RunJobs();
            tracker.TrackExisting();

            PrintJobItemViewModel? match = ViewModel.Jobs.FirstOrDefault(predicate);
            if (match is not null)
            {
                return match;
            }

            await signal.WaitAsync(timeoutCts.Token).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Simulates an application restart against the same persistence directory, reloading settings and job history.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task RestartAsync(CancellationToken cancellationToken = default)
    {
        await DisposeCoreAsync().ConfigureAwait(true);
        SqliteConnection.ClearAllPools();

        ServiceProvider nextProvider = BuildTestServiceProvider(
            TempDirectory.DirectoryPath,
            LogGuard,
            TimeProvider,
            FileDialogService,
            ProcessLauncher,
            _overrideGhostscriptLocator,
            _ghostscriptPath);

        _serviceProvider = nextProvider;
        ViewModel = nextProvider.GetRequiredService<MainWindowViewModel>();
        Window = new MainWindow(ViewModel);
        Window.Show();
        Dispatcher.UIThread.RunJobs();
        await ViewModel.InitializeAsync(cancellationToken).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    /// Verifies external stubs and logs, then executes exception-safe cleanup.
    /// </summary>
    public async Task VerifyAndDisposeAsync()
    {
        Exception? verificationError = null;
        try
        {
            await DisposeCoreAsync().ConfigureAwait(true);
            ProcessLauncher.Verify();
            await LabelaryServer.VerifyAndStopAsync().ConfigureAwait(true);
            LogGuard.AssertClean();
            _verified = true;
        }
        catch (Exception ex)
        {
            verificationError = ex;
        }
        finally
        {
            CleanupStorage();
        }

        if (verificationError is not null)
        {
            ExceptionDispatchInfo.Throw(verificationError);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_verified)
        {
            DumpDiagnostics();
        }

        try
        {
            await DisposeCoreAsync().ConfigureAwait(true);
            await LabelaryServer.DisposeAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (!_verified)
        {
            TestContext.Current.TestOutputHelper?.WriteLine($"Cleanup exception suppressed during unwind: {ex}");
        }
        finally
        {
            CleanupStorage();
        }
    }

    private static ServiceProvider BuildTestServiceProvider(
        string dataDirectory,
        FakeLogGuard logGuard,
        FakeTimeProvider timeProvider,
        FakeFileDialogService fileDialogService,
        ControlledFakeProcessLauncher processLauncher,
        bool overrideGhostscriptLocator,
        string? ghostscriptPath)
    {
        return AppComposition.BuildServiceProvider(
            services =>
            {
                services.Replace(ServiceDescriptor.Singleton<TimeProvider>(timeProvider));
                services.Replace(ServiceDescriptor.Singleton<IProcessRunner>(processLauncher));
                services.Replace(ServiceDescriptor.Singleton<IFileDialogService>(fileDialogService));
                services.Replace(ServiceDescriptor.Singleton<IAppUpdateService>(new NoOpAppUpdateService()));
                services.Replace(ServiceDescriptor.Singleton<IExternalBrowserLauncher>(new NoOpExternalBrowserLauncher()));
                services.Replace(ServiceDescriptor.Singleton<IApplicationShutdownService>(new NoOpApplicationShutdownService()));
                if (overrideGhostscriptLocator)
                {
                    services.Replace(ServiceDescriptor.Singleton<IGhostscriptPathLocator>(
                        new FixedGhostscriptPathLocator(ghostscriptPath)));
                }

                services.AddLogging(builder =>
                {
                    builder.ClearProviders();
                    builder.AddProvider(logGuard);
                    builder.SetMinimumLevel(LogLevel.Trace);
                });
            },
            dataDirectory);
    }

    private async Task DisposeCoreAsync()
    {
        try
        {
            Window.Close();
            Dispatcher.UIThread.RunJobs();
        }
        catch (InvalidOperationException)
        {
            // Window may already be closed.
        }

        await ViewModel.DisposeAsync().ConfigureAwait(true);
        await _serviceProvider.DisposeAsync().ConfigureAwait(true);
    }

    private void CleanupStorage()
    {
        SqliteConnection.ClearAllPools();
        TempDirectory.Dispose();
    }

    private void DumpDiagnostics()
    {
        ITestOutputHelper? output = TestContext.Current.TestOutputHelper;
        if (output is null)
        {
            return;
        }

        output.WriteLine($"[Diagnostics] Jobs in ViewModel: {ViewModel.Jobs.Count}, Alert: {ViewModel.AlertMessage}");
        output.WriteLine($"[Diagnostics] Process invocations: {ProcessLauncher.RecordedInvocations.Count}, HTTP requests: {LabelaryServer.RecordedRequests.Count}");
        foreach (Microsoft.Extensions.Logging.Testing.FakeLogRecord record in LogGuard.Collector.GetSnapshot())
        {
            output.WriteLine($"[Log:{record.Level}] ({record.Category}) {record.Message} {record.Exception}");
        }
    }

    private sealed class FixedGhostscriptPathLocator(string? path) : IGhostscriptPathLocator
    {
        public string? ResolvePath(string? configuredPath) => path;
    }

    private sealed class NoOpAppUpdateService : IAppUpdateService
    {
        public Task<UpdateCheckResult> CheckForUpdatesAsync(
            bool includePrereleases,
            string? skippedVersion,
            bool ignoreSkippedVersion,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new UpdateCheckResult(
                UpdateCheckStatus.UpToDate,
                new SemanticVersion(1, 0, 0),
                ReleasesPageUri: UpdateUrlPolicy.ReleasesPageUri));

        public Task<UpdateDownloadResult> DownloadAndVerifyAsync(
            AppUpdateInfo update,
            IProgress<UpdateDownloadProgress>? progress = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new UpdateDownloadResult(false, ErrorCode: "NOOP", ErrorMessage: "Disabled in fixture."));

        public Task<UpdateLaunchResult> LaunchInstallerAndHandoffAsync(
            string verifiedInstallerPath,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new UpdateLaunchResult(false, "NOOP", "Disabled in fixture."));

        public void CleanupStaleUpdateFiles()
        {
            // No-op in fixture.
        }
    }

    private sealed class NoOpExternalBrowserLauncher : IExternalBrowserLauncher
    {
        public bool TryOpenReleasePage(Uri uri) => false;
    }

    private sealed class NoOpApplicationShutdownService : IApplicationShutdownService
    {
        public void RequestShutdown()
        {
            // No-op in fixture.
        }
    }

    private sealed class JobSignalTracker : IDisposable
    {
        private readonly MainWindowViewModel _viewModel;
        private readonly IPrintJobPipeline _pipeline;
        private readonly SemaphoreSlim _signal;
        private readonly List<PrintJobItemViewModel> _tracked = [];

        public JobSignalTracker(MainWindowViewModel viewModel, IPrintJobPipeline pipeline, SemaphoreSlim signal)
        {
            _viewModel = viewModel;
            _pipeline = pipeline;
            _signal = signal;
            TrackExisting();
            _viewModel.Jobs.CollectionChanged += OnJobsChanged;
            _pipeline.JobChanged += OnPipelineJobChanged;
        }

        public void TrackExisting()
        {
            foreach (PrintJobItemViewModel item in _viewModel.Jobs)
            {
                if (!_tracked.Contains(item))
                {
                    item.PropertyChanged += OnItemPropertyChanged;
                    _tracked.Add(item);
                }
            }
        }

        public void Dispose()
        {
            _viewModel.Jobs.CollectionChanged -= OnJobsChanged;
            _pipeline.JobChanged -= OnPipelineJobChanged;
            foreach (PrintJobItemViewModel item in _tracked)
            {
                item.PropertyChanged -= OnItemPropertyChanged;
            }

            Dispatcher.UIThread.RunJobs();
        }

        private void OnJobsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            TrackExisting();
            Release();
        }

        private void OnPipelineJobChanged(object? sender, PrintJobChangedEventArgs e) => Release();

        private void OnItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Release();

        private void Release()
        {
            try
            {
                _signal.Release();
            }
            catch (ObjectDisposedException)
            {
                // Ignored after WaitForJobAsync completes.
            }
        }
    }
}
