using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Framing;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.TestSupport.TestData;

namespace YesVirtualPrinter.Core.UnitTests.Framing;

public sealed class PrintStreamFramerTests
{
    [Fact]
    public async Task MOD_CORE_002_1_AppendChunkThenEof_EmitsSingleConcatenatedFrameAndCompletes()
    {
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        using var framer = new PrintStreamFramer(maxPayloadBytes: 1024, idleTimeoutMs: 500, timeProvider);
        int chunkBufferedCount = 0;
        framer.ChunkBuffered += (_, _) => chunkBufferedCount++;

        byte[] part1 = [0x1B, 0x40];
        byte[] part2 = [0x48, 0x69, 0x0A];

        framer.AppendChunk(part1);
        framer.AppendChunk(part2);
        framer.CompleteEof();

        List<FrameOutput> frames = await DrainFramesAsync(framer.Frames, TestContext.Current.CancellationToken);

        chunkBufferedCount.ShouldBe(2);
        frames.Count.ShouldBe(1);
        frames[0].RejectReason.ShouldBe(FrameRejectReason.None);
        frames[0].Payload.ShouldBe([0x1B, 0x40, 0x48, 0x69, 0x0A]);
    }

    [Fact]
    public async Task MOD_CORE_002_2_IdleTimeout_FlushesFrameOnlyAfterTimeoutAndResetsForNextFrame()
    {
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        using var framer = new PrintStreamFramer(maxPayloadBytes: 1024, idleTimeoutMs: 500, timeProvider);

        byte[] firstPayload = [1, 2, 3];
        byte[] secondPayload = [4, 5];

        framer.AppendChunk(firstPayload);
        timeProvider.Advance(TimeSpan.FromMilliseconds(499));
        framer.Frames.TryRead(out _).ShouldBeFalse();

        timeProvider.Advance(TimeSpan.FromMilliseconds(1));
        FrameOutput firstFrame = await framer.Frames.ReadAsync(TestContext.Current.CancellationToken);
        firstFrame.RejectReason.ShouldBe(FrameRejectReason.None);
        firstFrame.Payload.ShouldBe(firstPayload);

        framer.AppendChunk(secondPayload);
        framer.CompleteEof();

        List<FrameOutput> remaining = await DrainFramesAsync(framer.Frames, TestContext.Current.CancellationToken);
        remaining.Count.ShouldBe(1);
        remaining[0].RejectReason.ShouldBe(FrameRejectReason.None);
        remaining[0].Payload.ShouldBe(secondPayload);
    }

    [Fact]
    public async Task MOD_CORE_002_3_ChunkWithinIdleWindow_ResetsTimerAndMergesIntoSingleFrame()
    {
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        using var framer = new PrintStreamFramer(maxPayloadBytes: 1024, idleTimeoutMs: 500, timeProvider);

        framer.AppendChunk([10, 20]);
        timeProvider.Advance(TimeSpan.FromMilliseconds(400));
        framer.Frames.TryRead(out _).ShouldBeFalse();

        framer.AppendChunk([30, 40]);
        timeProvider.Advance(TimeSpan.FromMilliseconds(400));
        framer.Frames.TryRead(out _).ShouldBeFalse();

        timeProvider.Advance(TimeSpan.FromMilliseconds(100));
        FrameOutput mergedFrame = await framer.Frames.ReadAsync(TestContext.Current.CancellationToken);
        mergedFrame.RejectReason.ShouldBe(FrameRejectReason.None);
        mergedFrame.Payload.ShouldBe([10, 20, 30, 40]);

        framer.CompleteEof();
        List<FrameOutput> trailing = await DrainFramesAsync(framer.Frames, TestContext.Current.CancellationToken);
        trailing.ShouldBeEmpty();
    }

    [Fact]
    public async Task MOD_CORE_002_4_ExactMaxPayloadBytesThenEof_SucceedsWithoutRejection()
    {
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        using var framer = new PrintStreamFramer(maxPayloadBytes: 8, idleTimeoutMs: 500, timeProvider);

        framer.AppendChunk([1, 2, 3, 4]);
        framer.AppendChunk([5, 6, 7, 8]);
        framer.CompleteEof();

        List<FrameOutput> frames = await DrainFramesAsync(framer.Frames, TestContext.Current.CancellationToken);

        frames.Count.ShouldBe(1);
        frames[0].RejectReason.ShouldBe(FrameRejectReason.None);
        frames[0].Payload.ShouldBe([1, 2, 3, 4, 5, 6, 7, 8]);
    }

    [Fact]
    public async Task MOD_CORE_002_5_ExceedingMaxPayloadBytes_EmitsPayloadTooLargeRejectionAndCompletesChannel()
    {
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        using var framer = new PrintStreamFramer(maxPayloadBytes: 5, idleTimeoutMs: 500, timeProvider);

        framer.AppendChunk([1, 2, 3]);
        framer.AppendChunk([4, 5, 6]);
        framer.CompleteEof();

        List<FrameOutput> frames = await DrainFramesAsync(framer.Frames, TestContext.Current.CancellationToken);

        frames.Count.ShouldBe(1);
        frames[0].RejectReason.ShouldBe(FrameRejectReason.PayloadTooLarge);
        frames[0].Payload.ShouldBeNull();
    }

    [Fact]
    public async Task MOD_CORE_002_6_EmptyConnectionEof_EmitsZeroFramesAndCompletesChannel()
    {
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        using var framer = new PrintStreamFramer(maxPayloadBytes: 1024, idleTimeoutMs: 500, timeProvider);

        framer.AppendChunk(ReadOnlySpan<byte>.Empty);
        framer.CompleteEof();

        List<FrameOutput> frames = await DrainFramesAsync(framer.Frames, TestContext.Current.CancellationToken);

        frames.ShouldBeEmpty();
    }

    [Fact]
    public async Task AppendChunk_WithLongMaxValueLimit_DoesNotOverflow()
    {
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        using var framer = new PrintStreamFramer(maxPayloadBytes: long.MaxValue, idleTimeoutMs: 500, timeProvider);

        framer.AppendChunk([1, 2, 3]);
        framer.AppendChunk([4, 5]);
        framer.CompleteEof();

        List<FrameOutput> frames = await DrainFramesAsync(framer.Frames, TestContext.Current.CancellationToken);

        frames.Count.ShouldBe(1);
        frames[0].RejectReason.ShouldBe(FrameRejectReason.None);
        frames[0].Payload.ShouldBe([1, 2, 3, 4, 5]);
    }

    [Fact]
    public async Task IdleFlush_WhenBoundedChannelReachesCapacity_CompletesCleanly()
    {
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        using var framer = new PrintStreamFramer(maxPayloadBytes: 1024, idleTimeoutMs: 100, timeProvider);

        for (int i = 0; i < 65; i++)
        {
            framer.AppendChunk([(byte)(i + 1)]);
            timeProvider.Advance(TimeSpan.FromMilliseconds(100));
        }

        List<FrameOutput> frames = await DrainFramesAsync(framer.Frames, TestContext.Current.CancellationToken);

        frames.Count.ShouldBe(64);
        frames.ShouldAllBe(f => f.RejectReason == FrameRejectReason.None);
    }

    private static async Task<List<FrameOutput>> DrainFramesAsync(
        ChannelReader<FrameOutput> reader,
        CancellationToken cancellationToken)
    {
        List<FrameOutput> results = [];
        await foreach (FrameOutput frame in reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(frame);
        }

        return results;
    }
}
