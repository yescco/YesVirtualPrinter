using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Framing;
using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Infrastructure.Network;

/// <summary>
/// Loopback-only Raw TCP print listener bound strictly to <c>127.0.0.1</c>.
/// </summary>
public sealed partial class RawTcpPrintListener : IRawTcpPrintListener
{
    private const int ReadBufferSize = 65_536;
    private const int MaxConcurrentConnections = 64;
    private static readonly TimeSpan ConnectionIdleTimeout = TimeSpan.FromMinutes(10);

    private readonly IPrintJobPipeline _pipeline;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RawTcpPrintListener> _logger;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly SemaphoreSlim _connectionSlots = new(MaxConcurrentConnections, MaxConcurrentConnections);
    private readonly ConcurrentDictionary<Guid, Task> _activeConnections = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _shutdownCts;
    private Task? _acceptLoopTask;
    private int _idleFrameTimeoutMs = 500;
    private long _maxPayloadBytes = 104_857_600;
    private bool _isListening;
    private int _boundPort;
    private string? _lastError;
    private long _bufferedChunkCount;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="RawTcpPrintListener"/> class.
    /// </summary>
    /// <param name="pipeline">Print job ingestion pipeline.</param>
    /// <param name="timeProvider">Time provider driving connection framers.</param>
    /// <param name="logger">Logger instance.</param>
    public RawTcpPrintListener(
        IPrintJobPipeline pipeline,
        TimeProvider timeProvider,
        ILogger<RawTcpPrintListener> logger)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _pipeline = pipeline;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public bool IsListening => Volatile.Read(ref _isListening);

    /// <inheritdoc />
    public int BoundPort => Volatile.Read(ref _boundPort);

    /// <inheritdoc />
    public string? LastError => Volatile.Read(ref _lastError);

    /// <inheritdoc />
    public long BufferedChunkCount => Interlocked.Read(ref _bufferedChunkCount);

    /// <inheritdoc />
    public event EventHandler? StateChanged;

    /// <inheritdoc />
    public event EventHandler? ChunkBuffered;

    /// <inheritdoc />
    public event EventHandler<FrameRejectedEventArgs>? FrameRejected;

    /// <inheritdoc />
    public async Task<ListenerStartResult> StartAsync(
        int port,
        int idleFrameTimeoutMs,
        long maxPayloadBytes,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(idleFrameTimeoutMs, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxPayloadBytes, 0);

        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);

            Volatile.Write(ref _idleFrameTimeoutMs, idleFrameTimeoutMs);
            Volatile.Write(ref _maxPayloadBytes, maxPayloadBytes);

            var tcpListener = new TcpListener(IPAddress.Loopback, port);
            try
            {
                tcpListener.Start();
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
            {
                tcpListener.Dispose();
                string message = string.Create(CultureInfo.InvariantCulture, $"127.0.0.1:{port} 端口已被其他程序占用。");
                SetStoppedState(message);
                return new ListenerStartResult(false, "PORT_IN_USE", message, 0);
            }
            catch (SocketException ex)
            {
                tcpListener.Dispose();
                SetStoppedState(ex.Message);
                return new ListenerStartResult(false, "SOCKET_ERROR", ex.Message, 0);
            }

            int actualPort = ((IPEndPoint)tcpListener.LocalEndpoint).Port;
            var shutdownCts = new CancellationTokenSource();

            _listener = tcpListener;
            _shutdownCts = shutdownCts;
            Volatile.Write(ref _boundPort, actualPort);
            Volatile.Write(ref _isListening, true);
            Volatile.Write(ref _lastError, null);
            _acceptLoopTask = Task.Run(() => AcceptLoopAsync(tcpListener, shutdownCts.Token), CancellationToken.None);

            StateChanged?.Invoke(this, EventArgs.Empty);
            return new ListenerStartResult(true, null, null, actualPort);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    /// <inheritdoc />
    public Task UpdateFramingAsync(
        int idleFrameTimeoutMs,
        long maxPayloadBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(idleFrameTimeoutMs, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxPayloadBytes, 0);
        cancellationToken.ThrowIfCancellationRequested();

        Volatile.Write(ref _idleFrameTimeoutMs, idleFrameTimeoutMs);
        Volatile.Write(ref _maxPayloadBytes, maxPayloadBytes);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        await _lifecycleLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
            _lifecycleLock.Dispose();
            _connectionSlots.Dispose();
        }
    }

    private void SetStoppedState(string? errorMessage)
    {
        Volatile.Write(ref _isListening, false);
        Volatile.Write(ref _boundPort, 0);
        Volatile.Write(ref _lastError, errorMessage);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task StopCoreAsync()
    {
        TcpListener? listener = _listener;
        CancellationTokenSource? shutdownCts = _shutdownCts;
        Task? acceptTask = _acceptLoopTask;

        _listener = null;
        _shutdownCts = null;
        _acceptLoopTask = null;

        if (shutdownCts is not null)
        {
            await shutdownCts.CancelAsync().ConfigureAwait(false);
        }

        listener?.Stop();
        listener?.Dispose();

        if (acceptTask is not null)
        {
            try
            {
                await acceptTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown.
            }
        }

        Task[] pendingConnections = [.. _activeConnections.Values];
        if (pendingConnections.Length > 0)
        {
            await Task.WhenAll(pendingConnections).ConfigureAwait(false);
        }

        shutdownCts?.Dispose();
        SetStoppedState(Volatile.Read(ref _lastError));
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            bool slotAcquired;
            try
            {
                slotAcquired = await _connectionSlots.WaitAsync(0, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                client.Dispose();
                break;
            }

            if (!slotAcquired)
            {
                LogConnectionLimitReached(_logger, MaxConcurrentConnections);
                client.Dispose();
                continue;
            }

            Guid connectionId = Guid.NewGuid();
            Task connectionTask = HandleClientAsync(connectionId, client, ct);
            _activeConnections[connectionId] = connectionTask;
        }
    }

    private async Task HandleClientAsync(Guid connectionId, TcpClient client, CancellationToken listenerCt)
    {
        try
        {
            using (client)
            {
                NetworkStream stream = client.GetStream();
                await using (stream.ConfigureAwait(false))
                {
                    long maxBytes = Volatile.Read(ref _maxPayloadBytes);
                    int idleMs = Volatile.Read(ref _idleFrameTimeoutMs);
                    using var framer = new PrintStreamFramer(maxBytes, idleMs, _timeProvider);
                    framer.ChunkBuffered += OnFramerChunkBuffered;
                    try
                    {
                        using var connectionCts = CancellationTokenSource.CreateLinkedTokenSource(listenerCt);
                        Task readTask = ReadStreamIntoFramerAsync(stream, framer, connectionCts.Token);
                        Task consumeTask = ConsumeFramerOutputAsync(framer, maxBytes, connectionCts, listenerCt);

                        await Task.WhenAll(readTask, consumeTask).ConfigureAwait(false);
                    }
                    finally
                    {
                        framer.ChunkBuffered -= OnFramerChunkBuffered;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown or payload rejection.
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            LogConnectionClosed(_logger, connectionId, ex);
        }
        finally
        {
            _activeConnections.TryRemove(connectionId, out _);
            _connectionSlots.Release();
        }
    }

    private void OnFramerChunkBuffered(object? sender, EventArgs args)
    {
        Interlocked.Increment(ref _bufferedChunkCount);
        ChunkBuffered?.Invoke(this, EventArgs.Empty);
    }

    private async Task ReadStreamIntoFramerAsync(
        NetworkStream stream,
        PrintStreamFramer framer,
        CancellationToken ct)
    {
        using var idleCts = new CancellationTokenSource(ConnectionIdleTimeout, _timeProvider);
        using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct, idleCts.Token);
        byte[] buffer = new byte[ReadBufferSize];
        try
        {
            while (!readCts.IsCancellationRequested)
            {
                int bytesRead = await stream.ReadAsync(buffer, readCts.Token).ConfigureAwait(false);
                if (bytesRead <= 0)
                {
                    break;
                }

                idleCts.CancelAfter(ConnectionIdleTimeout);
                framer.AppendChunk(buffer.AsSpan(0, bytesRead));
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when consumer aborts on oversized frame, idle timeout elapses, or listener stops.
        }
        catch (IOException)
        {
            // Client aborted connection unexpectedly.
        }
        finally
        {
            framer.CompleteEof();
        }
    }

    private async Task ConsumeFramerOutputAsync(
        PrintStreamFramer framer,
        long maxBytes,
        CancellationTokenSource connectionCts,
        CancellationToken listenerCt)
    {
        await foreach (FrameOutput frame in framer.Frames.ReadAllAsync(listenerCt).ConfigureAwait(false))
        {
            if (frame.RejectReason == FrameRejectReason.PayloadTooLarge)
            {
                long attemptedBytes = maxBytes < long.MaxValue ? maxBytes + 1 : long.MaxValue;
                var rejectedArgs = new FrameRejectedEventArgs(
                    FrameRejectReason.PayloadTooLarge,
                    attemptedBytes,
                    maxBytes,
                    string.Create(CultureInfo.InvariantCulture, $"接收到的打印数据流超过最大限制（{maxBytes} 字节），已拒绝接收。"));
                FrameRejected?.Invoke(this, rejectedArgs);
                _pipeline.NotifyFrameRejected(rejectedArgs);
                await connectionCts.CancelAsync().ConfigureAwait(false);
                break;
            }

            if (frame.Payload is { Length: > 0 } payload)
            {
                await _pipeline.EnqueueRawAsync(payload, cancellationToken: listenerCt).ConfigureAwait(false);
            }
        }
    }

    [LoggerMessage(EventId = 60, Level = LogLevel.Debug, Message = "TCP client connection {ConnectionId} closed")]
    private static partial void LogConnectionClosed(ILogger logger, Guid connectionId, Exception exception);

    [LoggerMessage(EventId = 61, Level = LogLevel.Warning, Message = "Rejected TCP connection because concurrent limit ({MaxConnections}) was reached")]
    private static partial void LogConnectionLimitReached(ILogger logger, int maxConnections);
}
