using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading.Channels;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Updating;

namespace YesVirtualPrinter.UI.ViewModels;

/// <summary>
/// Top-level coordinator view model for the Yes Virtual Printer desktop workbench.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject, IAsyncDisposable
{
    private const long MaxCachedPayloadBytes = 2_097_152;
    private static readonly TimeSpan RestartDrainTimeout = TimeSpan.FromSeconds(8);

    private readonly IJobRepository _repository;
    private readonly ISettingsStore _settingsStore;
    private readonly IPrintJobPipeline _pipeline;
    private readonly IRawTcpPrintListener _listener;
    private readonly IGhostscriptPathLocator _ghostscriptPathLocator;
    private readonly IWindowsPrinterManager _printerManager;
    private readonly IFileDialogService _fileDialogService;
    private readonly ILogger<MainWindowViewModel> _logger;
    private readonly IAppUpdateService? _updateService;
    private readonly IExternalBrowserLauncher? _browserLauncher;
    private readonly IApplicationShutdownService? _shutdownService;
    private readonly ConcurrentDictionary<Guid, byte[]> _payloadCache = new();
    private readonly Channel<PrintJob> _jobUpdateChannel = Channel.CreateUnbounded<PrintJob>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = false,
    });
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly SemaphoreSlim _updateCheckLock = new(1, 1);
    private readonly Lock _downloadSync = new();

    private AppSettings _currentSettings = new();
    private Task? _jobUpdatePumpTask;
    private Task? _startupUpdateCheckTask;
    private CancellationTokenSource? _downloadCts;
    private PrintJobItemViewModel? _selectedJob;
    private string? _alertMessage;
    private bool _hasAlert;
    private bool _initialized;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="MainWindowViewModel"/> class.
    /// </summary>
    /// <param name="repository">Job persistence repository.</param>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="pipeline">Print job pipeline.</param>
    /// <param name="listener">Loopback Raw TCP print listener.</param>
    /// <param name="ghostscriptPathLocator">Ghostscript path locator.</param>
    /// <param name="printerManager">Windows printer registration manager.</param>
    /// <param name="fileDialogService">Desktop file dialog service.</param>
    /// <param name="logger">Logger instance.</param>
    /// <param name="versionProvider">Optional running application version provider.</param>
    /// <param name="updateService">Optional application update service.</param>
    /// <param name="browserLauncher">Optional external browser launcher for Releases links.</param>
    /// <param name="shutdownService">Optional graceful application shutdown coordinator.</param>
    public MainWindowViewModel(
        IJobRepository repository,
        ISettingsStore settingsStore,
        IPrintJobPipeline pipeline,
        IRawTcpPrintListener listener,
        IGhostscriptPathLocator ghostscriptPathLocator,
        IWindowsPrinterManager printerManager,
        IFileDialogService fileDialogService,
        ILogger<MainWindowViewModel> logger,
        IAppVersionProvider? versionProvider = null,
        IAppUpdateService? updateService = null,
        IExternalBrowserLauncher? browserLauncher = null,
        IApplicationShutdownService? shutdownService = null)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(listener);
        ArgumentNullException.ThrowIfNull(ghostscriptPathLocator);
        ArgumentNullException.ThrowIfNull(printerManager);
        ArgumentNullException.ThrowIfNull(fileDialogService);
        ArgumentNullException.ThrowIfNull(logger);

        _repository = repository;
        _settingsStore = settingsStore;
        _pipeline = pipeline;
        _listener = listener;
        _ghostscriptPathLocator = ghostscriptPathLocator;
        _printerManager = printerManager;
        _fileDialogService = fileDialogService;
        _logger = logger;
        _updateService = updateService;
        _browserLauncher = browserLauncher;
        _shutdownService = shutdownService;

        AppUpdate.CurrentVersionText = versionProvider?.DisplayVersion ?? "v1.0.0";
        DismissAlertCommand = new RelayCommand(ClearAlert);
    }

    /// <summary>Gets the command that dismisses the active alert banner.</summary>
    public IRelayCommand DismissAlertCommand { get; }

    /// <summary>Gets the observable collection of persisted print jobs ordered newest first.</summary>
    public ObservableCollection<PrintJobItemViewModel> Jobs { get; } = [];

    /// <summary>Gets or sets the currently selected print job item.</summary>
    public PrintJobItemViewModel? SelectedJob
    {
        get => _selectedJob;
        set
        {
            if (SetProperty(ref _selectedJob, value))
            {
                ApplySelectionSync(value);
                if (value is not null && !_payloadCache.ContainsKey(value.Id))
                {
                    _ = LoadPayloadAsync(value.Id);
                }
            }
        }
    }

    /// <summary>Gets the preview canvas child view model.</summary>
    public PreviewCanvasViewModel PreviewCanvas { get; } = new();

    /// <summary>Gets the raw payload inspector child view model.</summary>
    public RawPayloadViewModel RawPayload { get; } = new();

    /// <summary>Gets the re-render parameter panel child view model.</summary>
    public ReRenderPanelViewModel ReRenderPanel { get; } = new();

    /// <summary>Gets the printer/listener status bar child view model.</summary>
    public PrinterStatusViewModel PrinterStatus { get; } = new();

    /// <summary>Gets the application update banner and footer child view model.</summary>
    public AppUpdateViewModel AppUpdate { get; } = new();

    /// <summary>Gets or sets the active workbench alert or error message.</summary>
    public string? AlertMessage
    {
        get => _alertMessage;
        private set => SetProperty(ref _alertMessage, value);
    }

    /// <summary>Gets or sets a value indicating whether an alert banner is visible.</summary>
    public bool HasAlert
    {
        get => _hasAlert;
        private set => SetProperty(ref _hasAlert, value);
    }

    /// <summary>
    /// Initializes persisted history, settings, Ghostscript detection, printer status, and TCP listening.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        await _pipeline.InitializeAsync(cancellationToken).ConfigureAwait(true);
        _currentSettings = await _settingsStore.LoadAsync(cancellationToken).ConfigureAwait(true);

        IReadOnlyList<PrintJob> persistedJobs = await _repository
            .ListJobsAsync(_currentSettings.MaxHistoryJobs, cancellationToken)
            .ConfigureAwait(true);

        foreach (PrintJob job in persistedJobs)
        {
            await CachePayloadIfSmallAsync(job, cancellationToken).ConfigureAwait(true);
            Jobs.Add(new PrintJobItemViewModel(job));
        }

        if (Jobs.Count > 0)
        {
            SelectedJob = Jobs[0];
        }

        PrinterStatus.GhostscriptPath = _ghostscriptPathLocator.ResolvePath(_currentSettings.GhostscriptPath);

        _pipeline.JobChanged += OnPipelineJobChanged;
        _pipeline.FrameRejected += OnPipelineFrameRejected;
        _listener.StateChanged += OnListenerStateChanged;

        SubscribeChildViewModelCallbacks();

        _jobUpdatePumpTask = Task.Run(() => PumpJobUpdatesAsync(_disposeCts.Token), CancellationToken.None);

        ListenerStartResult startResult = await _listener
            .StartAsync(_currentSettings.ListenPort, _currentSettings.IdleFrameTimeoutMs, _currentSettings.MaxPayloadBytes, cancellationToken)
            .ConfigureAwait(true);

        int effectivePort = GetEffectivePort();
        PrinterStatus.PortInputText = effectivePort.ToString(CultureInfo.InvariantCulture);

        ApplyListenerStartResult(startResult, effectivePort);

        AdminTaskResult printerStatus = await _printerManager
            .GetStatusAsync(_currentSettings.PrinterName, effectivePort, cancellationToken)
            .ConfigureAwait(true);
        PrinterStatus.RegistrationState = printerStatus.RegistrationState;

        _updateService?.CleanupStaleUpdateFiles();
        if (_updateService is not null && _currentSettings.AutoCheckForUpdates)
        {
            bool includePrereleases = _currentSettings.IncludePrereleases;
            string? skippedVersion = _currentSettings.SkippedUpdateVersion;
            _startupUpdateCheckTask = Task.Run(
                () => RunStartupUpdateCheckAsync(includePrereleases, skippedVersion, _disposeCts.Token),
                CancellationToken.None);
        }
    }

    /// <summary>
    /// Loads preview pages, raw payload bytes, and re-render form state for the selected job.
    /// </summary>
    /// <param name="item">Selected job item, or <see langword="null"/> to clear panels.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task SelectJobAsync(PrintJobItemViewModel? item, CancellationToken cancellationToken = default)
    {
        if (!ReferenceEquals(_selectedJob, item))
        {
            SelectedJob = item;
        }
        else
        {
            ApplySelectionSync(item);
        }

        if (item is not null && !_payloadCache.ContainsKey(item.Id))
        {
            byte[] bytes = await _repository.ReadRawPayloadAsync(item.Id, cancellationToken).ConfigureAwait(true);
            if (bytes.Length <= MaxCachedPayloadBytes)
            {
                _payloadCache[item.Id] = bytes;
            }

            if (SelectedJob?.Id == item.Id)
            {
                RawPayload.LoadPayload(item.Id, bytes);
            }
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
        _pipeline.JobChanged -= OnPipelineJobChanged;
        _pipeline.FrameRejected -= OnPipelineFrameRejected;
        _listener.StateChanged -= OnListenerStateChanged;
        UnsubscribeChildViewModelCallbacks();

        _jobUpdateChannel.Writer.TryComplete();
        await CancelActiveDownloadAsync().ConfigureAwait(false);
        await _disposeCts.CancelAsync().ConfigureAwait(false);

        if (_jobUpdatePumpTask is not null)
        {
            try
            {
                await _jobUpdatePumpTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown.
            }
        }

        if (_startupUpdateCheckTask is not null)
        {
            try
            {
                await _startupUpdateCheckTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown.
            }
        }

        PreviewCanvas.Dispose();
        await _listener.StopAsync(CancellationToken.None).ConfigureAwait(false);
        await _pipeline.DisposeAsync().ConfigureAwait(false);
        _updateCheckLock.Dispose();
        _disposeCts.Dispose();
    }

    private void SubscribeChildViewModelCallbacks()
    {
        ReRenderPanel.ReRenderRequested += OnReRenderRequestedAsync;
        RawPayload.ReplayRequested += OnReplayRequestedAsync;
        RawPayload.ExportPngRequested += OnExportPngRequestedAsync;
        RawPayload.ExportPrnRequested += OnExportPrnRequestedAsync;
        PrinterStatus.RegisterRequested += OnRegisterPrinterRequestedAsync;
        PrinterStatus.UnregisterRequested += OnUnregisterPrinterRequestedAsync;
        PrinterStatus.SelectGhostscriptRequested += OnSelectGhostscriptRequestedAsync;
        PrinterStatus.ToggleListenerRequested += OnToggleListenerRequestedAsync;
        AppUpdate.CheckForUpdatesRequested += OnManualCheckForUpdatesRequestedAsync;
        AppUpdate.DownloadUpdateRequested += OnDownloadUpdateRequestedAsync;
        AppUpdate.CancelDownloadRequested += OnCancelDownloadRequested;
        AppUpdate.RestartAndInstallRequested += OnRestartAndInstallRequestedAsync;
        AppUpdate.SkipVersionRequested += OnSkipVersionRequestedAsync;
        AppUpdate.OpenReleasePageRequested += OnOpenReleasePageRequested;
    }

    private void UnsubscribeChildViewModelCallbacks()
    {
        ReRenderPanel.ReRenderRequested -= OnReRenderRequestedAsync;
        RawPayload.ReplayRequested -= OnReplayRequestedAsync;
        RawPayload.ExportPngRequested -= OnExportPngRequestedAsync;
        RawPayload.ExportPrnRequested -= OnExportPrnRequestedAsync;
        PrinterStatus.RegisterRequested -= OnRegisterPrinterRequestedAsync;
        PrinterStatus.UnregisterRequested -= OnUnregisterPrinterRequestedAsync;
        PrinterStatus.SelectGhostscriptRequested -= OnSelectGhostscriptRequestedAsync;
        PrinterStatus.ToggleListenerRequested -= OnToggleListenerRequestedAsync;
        AppUpdate.CheckForUpdatesRequested -= OnManualCheckForUpdatesRequestedAsync;
        AppUpdate.DownloadUpdateRequested -= OnDownloadUpdateRequestedAsync;
        AppUpdate.CancelDownloadRequested -= OnCancelDownloadRequested;
        AppUpdate.RestartAndInstallRequested -= OnRestartAndInstallRequestedAsync;
        AppUpdate.SkipVersionRequested -= OnSkipVersionRequestedAsync;
        AppUpdate.OpenReleasePageRequested -= OnOpenReleasePageRequested;
    }

    private void OnPipelineJobChanged(object? sender, PrintJobChangedEventArgs args)
    {
        if (!_disposed)
        {
            _jobUpdateChannel.Writer.TryWrite(args.Job);
        }
    }

    private void OnPipelineFrameRejected(object? sender, FrameRejectedEventArgs args)
    {
        if (!_disposed)
        {
            Dispatcher.UIThread.Post(() => SetAlert(args.Message));
        }
    }

    private void OnListenerStateChanged(object? sender, EventArgs args)
    {
        if (!_disposed)
        {
            Dispatcher.UIThread.Post(() => SyncListenerStatus(_listener.LastError));
        }
    }

    private async Task PumpJobUpdatesAsync(CancellationToken ct)
    {
        await foreach (PrintJob job in _jobUpdateChannel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            await CachePayloadIfSmallAsync(job, ct).ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(() => ApplyJobUpdateOnUiThread(job));
        }
    }

    private async Task CachePayloadIfSmallAsync(PrintJob job, CancellationToken ct)
    {
        if (job.PayloadByteLength > MaxCachedPayloadBytes || _payloadCache.ContainsKey(job.Id))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(job.RawPayloadPath) && File.Exists(job.RawPayloadPath))
        {
            try
            {
                byte[] bytes = await File.ReadAllBytesAsync(job.RawPayloadPath, ct).ConfigureAwait(false);
                _payloadCache[job.Id] = bytes;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                // Job directory was concurrently evicted by FIFO retention.
            }
        }
    }

    private void ApplyJobUpdateOnUiThread(PrintJob job)
    {
        PrintJobItemViewModel? existing = Jobs.FirstOrDefault(j => j.Id == job.Id);
        if (string.Equals(job.ErrorCode, "JOB_EVICTED", StringComparison.Ordinal))
        {
            HandleEvictedJobOnUiThread(job.Id, existing);
            return;
        }

        int maxJobs = Math.Max(1, _currentSettings.MaxHistoryJobs);
        bool autoSelected = false;
        if (existing is null)
        {
            if (Jobs.Count >= maxJobs && Jobs[^1].SequenceNumber > job.SequenceNumber)
            {
                return;
            }

            existing = new PrintJobItemViewModel(job);
            int insertIndex = 0;
            while (insertIndex < Jobs.Count && Jobs[insertIndex].SequenceNumber > job.SequenceNumber)
            {
                insertIndex++;
            }

            Jobs.Insert(insertIndex, existing);
            TrimUiJobsToMax(maxJobs);
            if (SelectedJob is null)
            {
                SelectedJob = existing;
                autoSelected = true;
            }
        }
        else
        {
            existing.Update(job);
        }

        if (!autoSelected && SelectedJob?.Id == job.Id)
        {
            ApplySelectionSync(existing);
        }

        if (job.Status == PrintJobStatus.Failed && !string.IsNullOrWhiteSpace(job.ErrorMessage))
        {
            SetAlert(job.ErrorMessage);
        }
        else if (job.Status == PrintJobStatus.Succeeded && SelectedJob?.Id == job.Id)
        {
            ClearAlert();
        }
    }

    private void HandleEvictedJobOnUiThread(Guid jobId, PrintJobItemViewModel? existing)
    {
        _payloadCache.TryRemove(jobId, out _);
        if (existing is not null)
        {
            Jobs.Remove(existing);
            if (SelectedJob?.Id == jobId)
            {
                SelectedJob = Jobs.Count > 0 ? Jobs[0] : null;
            }
        }
    }

    private void TrimUiJobsToMax(int maxJobs)
    {
        while (Jobs.Count > maxJobs)
        {
            PrintJobItemViewModel removed = Jobs[^1];
            Jobs.RemoveAt(Jobs.Count - 1);
            _payloadCache.TryRemove(removed.Id, out _);

            if (SelectedJob?.Id == removed.Id)
            {
                SelectedJob = Jobs.Count > 0 ? Jobs[0] : null;
            }
        }
    }

    private void ApplySelectionSync(PrintJobItemViewModel? item)
    {
        if (item is null)
        {
            PreviewCanvas.Clear();
            RawPayload.LoadPayload(null, null);
            ReRenderPanel.LoadFromJob(null);
            return;
        }

        _payloadCache.TryGetValue(item.Id, out byte[]? cachedBytes);
        ReRenderPanel.LoadFromJob(item.Job, cachedBytes);

        if (item.Job.Status == PrintJobStatus.Succeeded && item.Job.Pages.Count > 0)
        {
            PreviewCanvas.LoadPages([.. item.Job.Pages.OrderBy(static p => p.PageIndex).Select(static p => p.ImagePath)]);
        }
        else
        {
            PreviewCanvas.Clear();
        }

        RawPayload.LoadPayload(item.Id, cachedBytes);
    }

    private async Task LoadPayloadAsync(Guid jobId)
    {
        try
        {
            byte[] bytes = await _repository.ReadRawPayloadAsync(jobId, _disposeCts.Token).ConfigureAwait(false);
            if (bytes.Length <= MaxCachedPayloadBytes)
            {
                _payloadCache[jobId] = bytes;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (SelectedJob?.Id == jobId)
                {
                    RawPayload.LoadPayload(jobId, bytes);
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown.
        }
        catch (Exception ex) when (ex is KeyNotFoundException or FileNotFoundException or DirectoryNotFoundException)
        {
            // Job evicted concurrently by FIFO.
        }
    }

    private async Task OnReRenderRequestedAsync(RenderParameters parameters)
    {
        if (SelectedJob is not { } current)
        {
            return;
        }

        await _pipeline.ReRenderAsync(current.Id, parameters, _disposeCts.Token).ConfigureAwait(false);
    }

    private async Task OnReplayRequestedAsync(Guid jobId)
    {
        await _pipeline.ReplayAsync(jobId, _disposeCts.Token).ConfigureAwait(false);
    }

    private async Task OnExportPngRequestedAsync(Guid jobId)
    {
        PrintJob? job = Jobs.FirstOrDefault(j => j.Id == jobId)?.Job
            ?? await _repository.GetJobAsync(jobId, _disposeCts.Token).ConfigureAwait(true);

        if (job is null || job.Pages.Count == 0)
        {
            SetAlert("当前没有可导出的已渲染 PNG 页面。");
            return;
        }

        int zeroBasedIndex = PreviewCanvas.CurrentPageIndex >= 1 ? PreviewCanvas.CurrentPageIndex - 1 : 0;
        if (zeroBasedIndex >= job.Pages.Count)
        {
            zeroBasedIndex = 0;
        }

        string sourcePath = job.Pages[zeroBasedIndex].ImagePath;
        if (!File.Exists(sourcePath))
        {
            SetAlert("磁盘上找不到已渲染的 PNG 页面文件。");
            return;
        }

        string suggestedName = string.Create(CultureInfo.InvariantCulture, $"job_{job.SequenceNumber}_page_{zeroBasedIndex + 1}.png");
        string? destPath = await _fileDialogService
            .PickSaveFileAsync("导出渲染后的 PNG", suggestedName, "PNG 图像", "png", _disposeCts.Token)
            .ConfigureAwait(true);

        if (string.IsNullOrWhiteSpace(destPath))
        {
            return;
        }

        EnsureParentDirectoryExists(destPath);
        byte[] bytes = await File.ReadAllBytesAsync(sourcePath, _disposeCts.Token).ConfigureAwait(false);
        await File.WriteAllBytesAsync(destPath, bytes, _disposeCts.Token).ConfigureAwait(false);
    }

    private async Task OnExportPrnRequestedAsync(Guid jobId)
    {
        PrintJob? job = Jobs.FirstOrDefault(j => j.Id == jobId)?.Job
            ?? await _repository.GetJobAsync(jobId, _disposeCts.Token).ConfigureAwait(true);

        long sequence = job?.SequenceNumber ?? 0;
        string suggestedName = string.Create(CultureInfo.InvariantCulture, $"job_{sequence}.prn");
        string? destPath = await _fileDialogService
            .PickSaveFileAsync("导出原始 PRN 数据", suggestedName, "原始打印流", "prn", _disposeCts.Token)
            .ConfigureAwait(true);

        if (string.IsNullOrWhiteSpace(destPath))
        {
            return;
        }

        byte[] rawBytes = await _repository.ReadRawPayloadAsync(jobId, _disposeCts.Token).ConfigureAwait(false);
        EnsureParentDirectoryExists(destPath);
        await File.WriteAllBytesAsync(destPath, rawBytes, _disposeCts.Token).ConfigureAwait(false);
    }

    private async Task OnSelectGhostscriptRequestedAsync()
    {
        string? selectedPath = await _fileDialogService
            .PickExecutableFileAsync("选择 Ghostscript 可执行文件 (gswin64c.exe)", _disposeCts.Token)
            .ConfigureAwait(true);

        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return;
        }

        _currentSettings = _currentSettings with { GhostscriptPath = selectedPath };
        await _settingsStore.SaveAsync(_currentSettings, _disposeCts.Token).ConfigureAwait(true);
        PrinterStatus.GhostscriptPath = selectedPath;
        ClearAlert();
    }

    private async Task OnRegisterPrinterRequestedAsync()
    {
        AdminTaskResult result = await _printerManager
            .RegisterPrinterAsync(_currentSettings.PrinterName, GetEffectivePort(), _disposeCts.Token)
            .ConfigureAwait(true);

        ApplyAdminResult(result, "Windows 打印机注册未完成。");
    }

    private async Task OnUnregisterPrinterRequestedAsync()
    {
        AdminTaskResult result = await _printerManager
            .UnregisterPrinterAsync(_currentSettings.PrinterName, GetEffectivePort(), _disposeCts.Token)
            .ConfigureAwait(true);

        ApplyAdminResult(result, "Windows 打印机注销失败。");
    }

    private async Task OnToggleListenerRequestedAsync()
    {
        if (_listener.IsListening)
        {
            await _listener.StopAsync(_disposeCts.Token).ConfigureAwait(true);
            SyncListenerStatus(null);
            ClearAlert();
            return;
        }

        if (!PrinterStatus.TryGetValidPort(out int targetPort))
        {
            return;
        }

        ListenerStartResult startResult = await _listener
            .StartAsync(targetPort, _currentSettings.IdleFrameTimeoutMs, _currentSettings.MaxPayloadBytes, _disposeCts.Token)
            .ConfigureAwait(true);

        if (startResult.Success)
        {
            int bound = startResult.BoundPort > 0 ? startResult.BoundPort : targetPort;
            bool portChanged = _currentSettings.ListenPort != bound;
            if (portChanged)
            {
                _currentSettings = _currentSettings with { ListenPort = bound };
                await _settingsStore.SaveAsync(_currentSettings, _disposeCts.Token).ConfigureAwait(true);
            }

            PrinterStatus.PortInputText = bound.ToString(CultureInfo.InvariantCulture);
            SyncListenerStatus(null);
            ClearAlert();

            if (portChanged)
            {
                AdminTaskResult printerStatus = await _printerManager
                    .GetStatusAsync(_currentSettings.PrinterName, bound, _disposeCts.Token)
                    .ConfigureAwait(true);
                PrinterStatus.RegistrationState = printerStatus.RegistrationState;
            }

            return;
        }

        ApplyListenerStartResult(startResult, targetPort);
    }

    private void ApplyListenerStartResult(ListenerStartResult startResult, int attemptedPort)
    {
        if (startResult.Success)
        {
            SyncListenerStatus(null);
            ClearAlert();
            return;
        }

        string message = string.IsNullOrWhiteSpace(startResult.ErrorMessage)
            ? string.Create(CultureInfo.InvariantCulture, $"无法在 127.0.0.1:{attemptedPort} 上启动监听。")
            : startResult.ErrorMessage;
        SyncListenerStatus(message);
        SetAlert(message);
    }

    private void ApplyAdminResult(AdminTaskResult result, string fallbackAlert)
    {
        PrinterStatus.RegistrationState = result.RegistrationState;

        if (!result.Success)
        {
            string message = string.IsNullOrWhiteSpace(result.Message) ? fallbackAlert : result.Message;
            LogPrinterAdminWarning(_logger, result.ErrorCode ?? "ADMIN_FAILED", message);
            SetAlert(message);
            return;
        }

        ClearAlert();
    }

    private int GetEffectivePort()
    {
        if (_listener.BoundPort > 0)
        {
            return _listener.BoundPort;
        }

        return _currentSettings.ListenPort > 0 ? _currentSettings.ListenPort : 9100;
    }

    private static void EnsureParentDirectoryExists(string filePath)
    {
        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }

    private void SyncListenerStatus(string? errorMessage)
    {
        PrinterStatus.IsListening = _listener.IsListening;
        PrinterStatus.BoundPort = _listener.BoundPort;
        PrinterStatus.ListenerErrorBanner = errorMessage;
    }

    private void SetAlert(string message)
    {
        AlertMessage = message;
        HasAlert = true;
    }

    private void ClearAlert()
    {
        AlertMessage = null;
        HasAlert = false;
    }

    private async Task RunStartupUpdateCheckAsync(bool includePrereleases, string? skippedVersion, CancellationToken ct)
    {
        if (_updateService is null || ct.IsCancellationRequested)
        {
            return;
        }

        bool lockAcquired = false;
        try
        {
            await _updateCheckLock.WaitAsync(ct).ConfigureAwait(false);
            lockAcquired = true;

            UpdateCheckResult result = await _updateService
                .CheckForUpdatesAsync(includePrereleases, skippedVersion, ignoreSkippedVersion: false, ct)
                .ConfigureAwait(false);

            if (result.Status == UpdateCheckStatus.UpdateAvailable && result.AvailableUpdate is { } update)
            {
                await RunOnUiThreadAsync(() =>
                {
                    if (!_disposed && AppUpdate.State == AppUpdateBannerState.Hidden)
                    {
                        AppUpdate.ShowUpdateAvailable(update);
                    }
                }).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Expected during shutdown.
        }
        catch (ObjectDisposedException)
        {
            // Expected during shutdown.
        }
        catch (Exception ex)
        {
            LogStartupUpdateCheckWarning(_logger, ex);
        }
        finally
        {
            if (lockAcquired && !_disposed)
            {
                try
                {
                    _updateCheckLock.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Ignored during teardown.
                }
            }
        }
    }

    private async Task OnManualCheckForUpdatesRequestedAsync()
    {
        if (_disposed)
        {
            return;
        }

        if (_updateService is null)
        {
            await RunOnUiThreadAsync(() => AppUpdate.SetFooterStatus("未启用更新服务")).ConfigureAwait(true);
            return;
        }

        await RunOnUiThreadAsync(() => AppUpdate.SetChecking(true)).ConfigureAwait(true);
        bool lockAcquired = false;
        try
        {
            await _updateCheckLock.WaitAsync(_disposeCts.Token).ConfigureAwait(true);
            lockAcquired = true;

            UpdateCheckResult result = await _updateService
                .CheckForUpdatesAsync(
                    _currentSettings.IncludePrereleases,
                    _currentSettings.SkippedUpdateVersion,
                    ignoreSkippedVersion: true,
                    _disposeCts.Token)
                .ConfigureAwait(true);

            await RunOnUiThreadAsync(() => ApplyManualUpdateCheckResult(result)).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (_disposeCts.IsCancellationRequested)
        {
            // Expected during shutdown.
        }
        finally
        {
            if (lockAcquired && !_disposed)
            {
                try
                {
                    _updateCheckLock.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Ignored during teardown.
                }
            }

            if (!_disposed)
            {
                await RunOnUiThreadAsync(() => AppUpdate.SetChecking(false)).ConfigureAwait(true);
            }
        }
    }

    private void ApplyManualUpdateCheckResult(UpdateCheckResult result)
    {
        switch (result.Status)
        {
            case UpdateCheckStatus.UpdateAvailable when result.AvailableUpdate is { } update:
                AppUpdate.ShowUpdateAvailable(update);
                break;

            case UpdateCheckStatus.UpToDate:
                AppUpdate.SetFooterStatus("已是最新");
                if (AppUpdate.State == AppUpdateBannerState.Error)
                {
                    AppUpdate.HideBanner();
                }

                break;

            case UpdateCheckStatus.Failed:
                AppUpdate.ShowError(
                    string.IsNullOrWhiteSpace(result.ErrorMessage) ? "检查更新失败，请稍后重试。" : result.ErrorMessage,
                    result.ReleasesPageUri ?? UpdateUrlPolicy.ReleasesPageUri);
                break;
        }
    }

    private async Task OnDownloadUpdateRequestedAsync(AppUpdateInfo update)
    {
        if (_disposed || _updateService is null)
        {
            return;
        }

        CancellationTokenSource downloadCts = await BeginNewDownloadCancellationAsync().ConfigureAwait(true);
        await RunOnUiThreadAsync(() => AppUpdate.ShowDownloading(update)).ConfigureAwait(true);

        var progress = new UiDispatchProgress(updateProgress =>
        {
            if (!_disposed && AppUpdate.State == AppUpdateBannerState.Downloading)
            {
                AppUpdate.ApplyDownloadProgress(updateProgress);
            }
        });

        try
        {
            UpdateDownloadResult downloadResult = await _updateService
                .DownloadAndVerifyAsync(update, progress, downloadCts.Token)
                .ConfigureAwait(true);

            await RunOnUiThreadAsync(() => ApplyDownloadResult(update, downloadResult)).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (!_disposeCts.IsCancellationRequested)
        {
            await RunOnUiThreadAsync(AppUpdate.RestoreAfterDownloadCancelled).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Expected during shutdown.
        }
        finally
        {
            EndDownloadCancellation(downloadCts);
        }
    }

    private void ApplyDownloadResult(AppUpdateInfo update, UpdateDownloadResult downloadResult)
    {
        if (downloadResult.Success && !string.IsNullOrWhiteSpace(downloadResult.InstallerFilePath))
        {
            AppUpdate.ShowReadyToInstall(update, downloadResult.InstallerFilePath);
            return;
        }

        if (downloadResult.IsCancelled)
        {
            AppUpdate.RestoreAfterDownloadCancelled();
            return;
        }

        string message = string.IsNullOrWhiteSpace(downloadResult.ErrorMessage)
            ? "下载或校验更新包失败。"
            : downloadResult.ErrorMessage;
        AppUpdate.ShowError(message, update.ReleasePageUri, retainedUpdate: update);
    }

    private async Task OnRestartAndInstallRequestedAsync(string verifiedInstallerPath)
    {
        if (_disposed || _updateService is null)
        {
            return;
        }

        AppUpdateInfo? activeUpdate = AppUpdate.AvailableUpdate;
        bool wasListening = _listener.IsListening;
        int currentPort = GetEffectivePort();

        await RunOnUiThreadAsync(() => AppUpdate.ShowInstalling(activeUpdate, "正在停止监听并等待在途打印任务完成…")).ConfigureAwait(true);
        await _listener.StopAsync(_disposeCts.Token).ConfigureAwait(true);
        await RunOnUiThreadAsync(() => SyncListenerStatus(null)).ConfigureAwait(true);

        _ = await _pipeline.WaitForIdleAsync(RestartDrainTimeout, _disposeCts.Token).ConfigureAwait(true);
        await RunOnUiThreadAsync(() => AppUpdate.ShowInstalling(activeUpdate, "正在启动安装程序…")).ConfigureAwait(true);

        UpdateLaunchResult launchResult = await _updateService
            .LaunchInstallerAndHandoffAsync(verifiedInstallerPath, _disposeCts.Token)
            .ConfigureAwait(true);

        if (launchResult.Success)
        {
            _shutdownService?.RequestShutdown();
            return;
        }

        if (wasListening)
        {
            ListenerStartResult restartResult = await _listener
                .StartAsync(currentPort, _currentSettings.IdleFrameTimeoutMs, _currentSettings.MaxPayloadBytes, _disposeCts.Token)
                .ConfigureAwait(true);
            await RunOnUiThreadAsync(() => ApplyListenerStartResult(restartResult, currentPort)).ConfigureAwait(true);
        }

        string message = string.IsNullOrWhiteSpace(launchResult.ErrorMessage)
            ? "无法启动升级交接进程。"
            : launchResult.ErrorMessage;
        await RunOnUiThreadAsync(() => AppUpdate.ShowError(message, AppUpdate.TargetReleasePageUri, activeUpdate)).ConfigureAwait(true);
    }

    private async Task OnSkipVersionRequestedAsync(AppUpdateInfo update)
    {
        if (_disposed)
        {
            return;
        }

        _currentSettings = _currentSettings with { SkippedUpdateVersion = update.Version.NormalizedVersion };
        await _settingsStore.SaveAsync(_currentSettings, _disposeCts.Token).ConfigureAwait(true);
        await RunOnUiThreadAsync(() =>
        {
            AppUpdate.SetFooterStatus($"已跳过 {update.TagName}");
            AppUpdate.HideBanner();
        }).ConfigureAwait(true);
    }

    private void OnOpenReleasePageRequested(Uri uri)
    {
        _ = _browserLauncher?.TryOpenReleasePage(uri);
    }

    private void OnCancelDownloadRequested()
    {
        _ = CancelActiveDownloadAsync();
    }

    private async Task<CancellationTokenSource> BeginNewDownloadCancellationAsync()
    {
        CancellationTokenSource? previous;
        CancellationTokenSource next = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token);
        lock (_downloadSync)
        {
            previous = _downloadCts;
            _downloadCts = next;
        }

        if (previous is not null)
        {
            try
            {
                await previous.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                // Previous cancellation source already completed and disposed.
            }

            previous.Dispose();
        }

        return next;
    }

    private async Task CancelActiveDownloadAsync()
    {
        CancellationTokenSource? current;
        lock (_downloadSync)
        {
            current = _downloadCts;
        }

        if (current is not null)
        {
            try
            {
                await current.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                // Active cancellation source already completed and disposed.
            }
        }
    }

    private void EndDownloadCancellation(CancellationTokenSource completed)
    {
        bool shouldDispose = false;
        lock (_downloadSync)
        {
            if (ReferenceEquals(_downloadCts, completed))
            {
                _downloadCts = null;
                shouldDispose = true;
            }
        }

        if (shouldDispose)
        {
            completed.Dispose();
        }
    }

    private static async Task RunOnUiThreadAsync(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(action);
    }

    private sealed class UiDispatchProgress(Action<UpdateDownloadProgress> callback) : IProgress<UpdateDownloadProgress>
    {
        public void Report(UpdateDownloadProgress value)
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                callback(value);
                return;
            }

            Dispatcher.UIThread.Post(() => callback(value));
        }
    }

    [LoggerMessage(EventId = 80, Level = LogLevel.Warning, Message = "Printer admin action warning ({ErrorCode}): {Message}")]
    private static partial void LogPrinterAdminWarning(ILogger logger, string errorCode, string message);

    [LoggerMessage(EventId = 81, Level = LogLevel.Warning, Message = "Startup update check encountered an unexpected error")]
    private static partial void LogStartupUpdateCheckWarning(ILogger logger, Exception exception);
}
