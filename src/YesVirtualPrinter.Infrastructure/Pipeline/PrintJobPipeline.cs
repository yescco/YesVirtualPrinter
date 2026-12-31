using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Protocol;

namespace YesVirtualPrinter.Infrastructure.Pipeline;

/// <summary>
/// Coordinates raw job persistence, protocol sniffing, bounded concurrent rendering, and notifications.
/// </summary>
public sealed partial class PrintJobPipeline : IPrintJobPipeline
{
    private const int MaxConcurrentRenders = 2;

    private readonly IJobRepository _repository;
    private readonly ISettingsStore _settingsStore;
    private readonly IReadOnlyList<IPrintRenderer> _renderers;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PrintJobPipeline> _logger;
    private readonly SemaphoreSlim _renderSemaphore = new(MaxConcurrentRenders, MaxConcurrentRenders);
    private readonly ConcurrentDictionary<Guid, Task> _activeRenderTasks = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="PrintJobPipeline"/> class.
    /// </summary>
    /// <param name="repository">Print job repository.</param>
    /// <param name="settingsStore">Application settings store.</param>
    /// <param name="renderers">Registered protocol renderers.</param>
    /// <param name="timeProvider">Time provider.</param>
    /// <param name="logger">Logger instance.</param>
    public PrintJobPipeline(
        IJobRepository repository,
        ISettingsStore settingsStore,
        IEnumerable<IPrintRenderer> renderers,
        TimeProvider timeProvider,
        ILogger<PrintJobPipeline> logger)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(renderers);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _repository = repository;
        _settingsStore = settingsStore;
        _renderers = [.. renderers];
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public event EventHandler<PrintJobChangedEventArgs>? JobChanged;

    /// <inheritdoc />
    public event EventHandler<FrameRejectedEventArgs>? FrameRejected;

    /// <inheritdoc />
    public Task InitializeAsync(CancellationToken cancellationToken = default)
        => _repository.InitializeAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<PrintJob> EnqueueRawAsync(
        byte[] rawPayload,
        RenderParameters? overrideParameters = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(rawPayload);

        DetectedProtocol protocol = ProtocolSniffer.Sniff(rawPayload);
        AppSettings settings = await _settingsStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        RenderParameters renderParameters = overrideParameters ?? RenderParameters.ForProtocolDefaults(protocol, settings);

        Guid jobId = Guid.NewGuid();
        PrintJob queuedJob = await _repository
            .CreateQueuedJobAsync(jobId, _timeProvider.GetUtcNow(), protocol, rawPayload, renderParameters, cancellationToken)
            .ConfigureAwait(false);

        RaiseJobChanged(queuedJob);
        ScheduleBackgroundRender(queuedJob);

        await _repository.EnforceFifoLimitAsync(settings.MaxHistoryJobs, cancellationToken).ConfigureAwait(false);
        return queuedJob;
    }

    /// <inheritdoc />
    public async Task<PrintJob> ReRenderAsync(
        Guid jobId,
        RenderParameters newParameters,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(newParameters);

        PrintJob existing = await _repository.GetJobAsync(jobId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Print job '{jobId}' was not found.");

        PrintJob updatedTarget = existing with { RenderParameters = newParameters };

        return await RenderJobCoreAsync(updatedTarget, tolerateEviction: false, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PrintJob> ReplayAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        PrintJob source = await _repository.GetJobAsync(jobId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Print job '{jobId}' was not found.");

        byte[] rawPayload = await _repository.ReadRawPayloadAsync(jobId, cancellationToken).ConfigureAwait(false);
        return await EnqueueRawAsync(rawPayload, source.RenderParameters, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void NotifyFrameRejected(FrameRejectedEventArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        FrameRejected?.Invoke(this, args);
    }

    /// <inheritdoc />
    public async Task<bool> WaitForIdleAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_activeRenderTasks.IsEmpty)
        {
            return true;
        }

        if (timeout <= TimeSpan.Zero)
        {
            return false;
        }

        using var timeoutCts = new CancellationTokenSource(timeout, _timeProvider);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        while (true)
        {
            Task[] pending = [.. _activeRenderTasks.Values];
            if (pending.Length == 0)
            {
                return true;
            }

            try
            {
                await Task.WhenAll(pending).WaitAsync(linkedCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                return false;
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
        await _disposeCts.CancelAsync().ConfigureAwait(false);

        Task[] pending = [.. _activeRenderTasks.Values];
        if (pending.Length > 0)
        {
            try
            {
                await Task.WhenAll(pending).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown.
            }
        }

        _disposeCts.Dispose();
        _renderSemaphore.Dispose();
    }

    private void ScheduleBackgroundRender(PrintJob job)
    {
        Guid trackingId = Guid.NewGuid();
        Task renderTask = Task.Run(
            async () =>
            {
                try
                {
                    await RenderJobCoreAsync(job, tolerateEviction: true, _disposeCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Expected during pipeline disposal.
                }
                catch (Exception ex)
                {
                    LogUnexpectedRenderError(_logger, job.Id, ex);
                }
                finally
                {
                    _activeRenderTasks.TryRemove(trackingId, out _);
                }
            },
            CancellationToken.None);

        _activeRenderTasks[trackingId] = renderTask;
    }

    private async Task<PrintJob> RenderJobCoreAsync(PrintJob job, bool tolerateEviction, CancellationToken cancellationToken)
    {
        await _renderSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (await _repository.GetJobAsync(job.Id, cancellationToken).ConfigureAwait(false) is null)
            {
                return job;
            }

            byte[]? rawPayload = await TryReadPayloadAsync(job.Id, tolerateEviction, cancellationToken).ConfigureAwait(false);
            if (rawPayload is null)
            {
                return job;
            }

            await _repository.UpdateJobRenderingAsync(job.Id, job.RenderParameters, cancellationToken).ConfigureAwait(false);
            PrintJob renderingSnapshot = job with
            {
                Status = PrintJobStatus.Rendering,
                PageCount = 0,
                ErrorCode = null,
                ErrorMessage = null,
                Pages = [],
            };
            RaiseJobChanged(renderingSnapshot);

            string pageOutputDir = Path.GetDirectoryName(job.RawPayloadPath)
                ?? throw new InvalidOperationException($"Job '{job.Id}' is missing raw payload directory.");
            DeleteOldRenderedPages(pageOutputDir);

            RenderOutput output = await ExecuteRendererAsync(renderingSnapshot, rawPayload, pageOutputDir, cancellationToken)
                .ConfigureAwait(false);

            PrintJobStatus terminalStatus = output.Success ? PrintJobStatus.Succeeded : PrintJobStatus.Failed;
            IReadOnlyList<RenderedPage> pages = output.Success ? output.Pages : [];

            await _repository.UpdateJobResultAsync(
                job.Id,
                terminalStatus,
                pages,
                output.Success ? null : output.ErrorCode,
                output.Success ? null : output.ErrorMessage,
                CancellationToken.None).ConfigureAwait(false);

            PrintJob terminalJob = renderingSnapshot with
            {
                Status = terminalStatus,
                PageCount = pages.Count,
                ErrorCode = output.Success ? null : output.ErrorCode,
                ErrorMessage = output.Success ? null : output.ErrorMessage,
                Pages = pages,
            };

            RaiseJobChanged(terminalJob);
            return terminalJob;
        }
        finally
        {
            _renderSemaphore.Release();
        }
    }

    private async Task<byte[]?> TryReadPayloadAsync(Guid jobId, bool tolerateEviction, CancellationToken cancellationToken)
    {
        try
        {
            return await _repository.ReadRawPayloadAsync(jobId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (tolerateEviction && ex is KeyNotFoundException or FileNotFoundException or DirectoryNotFoundException)
        {
            LogRenderAbortedAfterEviction(_logger, jobId);
            return null;
        }
    }

    private async Task<RenderOutput> ExecuteRendererAsync(
        PrintJob job,
        byte[] rawPayload,
        string pageOutputDir,
        CancellationToken cancellationToken)
    {
        IPrintRenderer? renderer = _renderers.FirstOrDefault(r => r.CanRender(job.Protocol));
        if (renderer is null)
        {
            return new RenderOutput(
                false,
                [],
                "RENDERER_NOT_FOUND",
                $"未找到协议“{job.Protocol}”对应的渲染器。");
        }

        try
        {
            return await renderer.RenderAsync(job, rawPayload, pageOutputDir, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException or IOException)
        {
            if (await _repository.GetJobAsync(job.Id, CancellationToken.None).ConfigureAwait(false) is null)
            {
                LogRenderAbortedAfterEviction(_logger, job.Id);
                return new RenderOutput(false, [], "JOB_EVICTED", "任务在渲染完成前已被历史队列清理。");
            }

            LogUnexpectedRenderError(_logger, job.Id, ex);
            return new RenderOutput(false, [], "RENDER_FAILED", ex.Message);
        }
        catch (Exception ex)
        {
            LogUnexpectedRenderError(_logger, job.Id, ex);
            return new RenderOutput(false, [], "RENDER_FAILED", ex.Message);
        }
    }

    private void DeleteOldRenderedPages(string pageOutputDir)
    {
        if (!Directory.Exists(pageOutputDir))
        {
            return;
        }

        foreach (string pngFile in Directory.EnumerateFiles(pageOutputDir, "page_*.png"))
        {
            try
            {
                File.Delete(pngFile);
            }
            catch (IOException ex)
            {
                LogPageCleanupFailed(_logger, pngFile, ex);
            }
        }
    }

    private void RaiseJobChanged(PrintJob job)
        => JobChanged?.Invoke(this, new PrintJobChangedEventArgs(job));

    [LoggerMessage(EventId = 70, Level = LogLevel.Error, Message = "Unhandled render failure for print job {JobId}")]
    private static partial void LogUnexpectedRenderError(ILogger logger, Guid jobId, Exception exception);

    [LoggerMessage(EventId = 71, Level = LogLevel.Warning, Message = "Failed to delete stale rendered page {FilePath}")]
    private static partial void LogPageCleanupFailed(ILogger logger, string filePath, Exception exception);

    [LoggerMessage(EventId = 72, Level = LogLevel.Information, Message = "Render aborted cleanly after print job {JobId} was evicted by FIFO")]
    private static partial void LogRenderAbortedAfterEviction(ILogger logger, Guid jobId);
}
