using System.Threading.Channels;
using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Framing;

/// <summary>
/// Thread-safe TCP print stream framer splitting incoming byte chunks by EOF, idle timeout, and size cap.
/// </summary>
public sealed class PrintStreamFramer : IDisposable
{
    private const int ChannelCapacity = 64;

    private readonly long _maxPayloadBytes;
    private readonly TimeSpan _idleTimeout;
    private readonly TimeProvider _timeProvider;
    private readonly Lock _sync = new();
    private readonly Channel<FrameOutput> _channel;
    private readonly ITimer _idleTimer;

    private MemoryStream? _buffer;
    private long _lastChunkTimestamp;
    private bool _completed;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="PrintStreamFramer"/> class.
    /// </summary>
    /// <param name="maxPayloadBytes">Maximum allowed payload bytes per frame.</param>
    /// <param name="idleTimeoutMs">Idle timeout in milliseconds before flushing a buffered frame.</param>
    /// <param name="timeProvider">Time provider driving the idle timer.</param>
    public PrintStreamFramer(long maxPayloadBytes, int idleTimeoutMs, TimeProvider timeProvider)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxPayloadBytes, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(idleTimeoutMs, 0);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _maxPayloadBytes = maxPayloadBytes;
        _idleTimeout = TimeSpan.FromMilliseconds(idleTimeoutMs);
        _timeProvider = timeProvider;
        _channel = Channel.CreateBounded<FrameOutput>(new BoundedChannelOptions(ChannelCapacity)
        {
            SingleReader = false,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
        });
        _idleTimer = _timeProvider.CreateTimer(
            static state => ((PrintStreamFramer)state!).OnIdleTimerFired(),
            this,
            Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// Gets the channel reader emitting completed or rejected frames.
    /// </summary>
    public ChannelReader<FrameOutput> Frames => _channel.Reader;

    /// <summary>
    /// Occurs whenever a non-empty chunk is buffered and the idle timer is armed or reset.
    /// </summary>
    public event EventHandler? ChunkBuffered;

    /// <summary>
    /// Appends an incoming byte chunk to the active frame buffer.
    /// </summary>
    /// <param name="chunk">Received payload bytes.</param>
    public void AppendChunk(ReadOnlySpan<byte> chunk)
    {
        if (chunk.IsEmpty)
        {
            return;
        }

        bool shouldRaiseChunkBuffered = false;

        lock (_sync)
        {
            if (_disposed || _completed)
            {
                return;
            }

            long currentLength = _buffer?.Length ?? 0;
            if (chunk.Length > _maxPayloadBytes - currentLength)
            {
                _idleTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                ReleaseBufferNoLock();
                _completed = true;
                _ = _channel.Writer.TryWrite(new FrameOutput(null, FrameRejectReason.PayloadTooLarge));
                _channel.Writer.TryComplete();
                return;
            }

            _buffer ??= new MemoryStream();
            _buffer.Write(chunk);
            _lastChunkTimestamp = _timeProvider.GetTimestamp();
            _idleTimer.Change(_idleTimeout, Timeout.InfiniteTimeSpan);
            shouldRaiseChunkBuffered = true;
        }

        if (shouldRaiseChunkBuffered)
        {
            ChunkBuffered?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Signals end-of-stream (TCP EOF) and flushes any buffered frame.
    /// </summary>
    public void CompleteEof()
    {
        lock (_sync)
        {
            if (_disposed || _completed)
            {
                return;
            }

            _completed = true;
            _idleTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            FlushBufferNoLock();
            _channel.Writer.TryComplete();
        }
    }

    /// <summary>
    /// Releases framing resources and stops active timers.
    /// </summary>
    public void Dispose()
    {
        MemoryStream? bufferToDispose;

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _completed = true;
            bufferToDispose = _buffer;
            _buffer = null;
            _channel.Writer.TryComplete();
        }

        bufferToDispose?.Dispose();
        _idleTimer.Dispose();
    }

    private void OnIdleTimerFired()
    {
        lock (_sync)
        {
            if (_disposed || _completed || _buffer is null || _buffer.Length == 0)
            {
                return;
            }

            if (_timeProvider.GetElapsedTime(_lastChunkTimestamp) < _idleTimeout)
            {
                return;
            }

            FlushBufferNoLock();
        }
    }

    private void FlushBufferNoLock()
    {
        if (_buffer is not { Length: > 0 })
        {
            return;
        }

        byte[] payload = _buffer.ToArray();
        ReleaseBufferNoLock();
        if (!_channel.Writer.TryWrite(new FrameOutput(payload, FrameRejectReason.None)))
        {
            _completed = true;
            _idleTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _channel.Writer.TryComplete();
        }
    }

    private void ReleaseBufferNoLock()
    {
        if (_buffer is not null)
        {
            _buffer.SetLength(0);
            _buffer.Capacity = 0;
            _buffer = null;
        }
    }
}
