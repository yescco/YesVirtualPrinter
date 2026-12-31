using Shouldly;
using SkiaSharp;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Rendering.Cpcl;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;

namespace YesVirtualPrinter.Core.UnitTests.Rendering;

public sealed class CpclRendererTests
{
    [Fact]
    public async Task MOD_CORE_005_1_RenderBasicBoxAndText_ProducesSingle300PxTallPngWithNonWhitePixels()
    {
        byte[] payload = PrintPayloadSamples.CreateCpclBasicLabel();
        var renderer = new CpclSkiaRenderer();
        using var tempDir = new TempDirectoryScope("cpcl-005-1");

        renderer.CanRender(DetectedProtocol.Cpcl).ShouldBeTrue();
        RenderOutput output = await renderer.RenderAsync(
            CreateJob(payload.Length),
            payload,
            tempDir.DirectoryPath,
            TestContext.Current.CancellationToken);

        output.Success.ShouldBeTrue(output.ErrorMessage);
        output.Pages.Count.ShouldBe(1);
        RenderedPage page = output.Pages[0];
        page.ImagePath.ShouldExistAsNonEmptyFile();

        using SKBitmap? bitmap = SKBitmap.Decode(page.ImagePath);
        bitmap.ShouldNotBeNull();
        bitmap.Height.ShouldBe(300);
        page.PixelHeight.ShouldBe(300);
        CountNonWhitePixels(bitmap, 0, bitmap.Height).ShouldBeGreaterThan(100);
    }

    [Fact]
    public async Task MOD_CORE_005_2_RenderBinaryCgWithCrLfBytes_PreservesExactBytesAndTrailingText()
    {
        byte[] payload = PrintPayloadSamples.CreateCpclBinaryCgWithCrLfBytes();
        var parser = new CpclByteParser();
        parser.Parse(payload);

        var renderer = new CpclSkiaRenderer();
        using var tempDir = new TempDirectoryScope("cpcl-005-2");

        RenderOutput output = await renderer.RenderAsync(
            CreateJob(payload.Length),
            payload,
            tempDir.DirectoryPath,
            TestContext.Current.CancellationToken);

        output.Success.ShouldBeTrue(output.ErrorMessage);
        output.Pages.Count.ShouldBe(1);

        using SKBitmap? bitmap = SKBitmap.Decode(output.Pages[0].ImagePath);
        bitmap.ShouldNotBeNull();
        // CG bitmap occupies y=[10..12), while trailing TEXT 4 0 10 50 AFTER renders at y >= 50.
        CountNonWhitePixels(bitmap, 10, 15).ShouldBeGreaterThan(0);
        CountNonWhitePixels(bitmap, 45, bitmap.Height).ShouldBeGreaterThan(20);
    }

    [Fact]
    public async Task MOD_CORE_005_3_RenderTwoConsecutivePrintBlocks_ProducesTwoIndependentPngPages()
    {
        byte[] payload = PrintPayloadSamples.CreateCpclMultiPage();
        var renderer = new CpclSkiaRenderer();
        using var tempDir = new TempDirectoryScope("cpcl-005-3");

        RenderOutput output = await renderer.RenderAsync(
            CreateJob(payload.Length),
            payload,
            tempDir.DirectoryPath,
            TestContext.Current.CancellationToken);

        output.Success.ShouldBeTrue(output.ErrorMessage);
        output.Pages.Count.ShouldBe(2);
        output.Pages[0].PageIndex.ShouldBe(0);
        output.Pages[1].PageIndex.ShouldBe(1);
        string.Equals(output.Pages[0].ImagePath, output.Pages[1].ImagePath, StringComparison.OrdinalIgnoreCase).ShouldBeFalse();
        output.Pages[0].ImagePath.ShouldExistAsNonEmptyFile();
        output.Pages[1].ImagePath.ShouldExistAsNonEmptyFile();

        using SKBitmap? page1 = SKBitmap.Decode(output.Pages[0].ImagePath);
        using SKBitmap? page2 = SKBitmap.Decode(output.Pages[1].ImagePath);
        page1.ShouldNotBeNull();
        page2.ShouldNotBeNull();
        page1.Height.ShouldBe(200);
        page2.Height.ShouldBe(220);
        CountNonWhitePixels(page1, 0, page1.Height).ShouldBeGreaterThan(20);
        CountNonWhitePixels(page2, 0, page2.Height).ShouldBeGreaterThan(20);
    }

    [Fact]
    public async Task MOD_CORE_005_4_RenderQrRotatedTextAndInverseLine_ProducesNonWhitePixelsWithoutError()
    {
        byte[] payload = PrintPayloadSamples.CreateCpclQrRotatedAndInverseLine();
        var renderer = new CpclSkiaRenderer();
        using var tempDir = new TempDirectoryScope("cpcl-005-4");

        RenderOutput output = await renderer.RenderAsync(
            CreateJob(payload.Length),
            payload,
            tempDir.DirectoryPath,
            TestContext.Current.CancellationToken);

        output.Success.ShouldBeTrue(output.ErrorMessage);
        output.Pages.Count.ShouldBe(1);

        using SKBitmap? bitmap = SKBitmap.Decode(output.Pages[0].ImagePath);
        bitmap.ShouldNotBeNull();
        CountNonWhitePixels(bitmap, 0, 200).ShouldBeGreaterThan(100);
        CountNonWhitePixels(bitmap, 250, bitmap.Height).ShouldBeGreaterThan(100);
    }

    [Fact]
    public async Task MOD_CORE_005_5_RenderMalformedEgFollowedByValidText_SkipsBadHexAndRendersText()
    {
        byte[] payload = PrintPayloadSamples.CreateCpclMalformedEgFollowedByText();
        var renderer = new CpclSkiaRenderer();
        using var tempDir = new TempDirectoryScope("cpcl-005-5");

        RenderOutput output = await renderer.RenderAsync(
            CreateJob(payload.Length),
            payload,
            tempDir.DirectoryPath,
            TestContext.Current.CancellationToken);

        output.Success.ShouldBeTrue(output.ErrorMessage);
        output.Pages.Count.ShouldBe(1);

        using SKBitmap? bitmap = SKBitmap.Decode(output.Pages[0].ImagePath);
        bitmap.ShouldNotBeNull();
        CountNonWhitePixels(bitmap, 50, bitmap.Height).ShouldBeGreaterThan(20);
    }

    [Theory]
    [InlineData("mid-bitmap")]
    [InlineData("zero-bitmap-bytes")]
    [InlineData("partial-header")]
    public async Task MOD_CORE_005_6_RenderTruncatedBinaryCg_NeverThrowsAndCompletesCleanly(string variant)
    {
        byte[] payload = variant switch
        {
            "mid-bitmap" => [.. System.Text.Encoding.ASCII.GetBytes("! 0 200 200 200 1\r\nPAGE-WIDTH 300\r\nCG 4 10 0 0 "), 0xFF, 0x0A, 0x80],
            "zero-bitmap-bytes" => System.Text.Encoding.ASCII.GetBytes("! 0 200 200 200 1\r\nPAGE-WIDTH 300\r\nCG 4 10 0 0"),
            _ => System.Text.Encoding.ASCII.GetBytes("! 0 200 200 200 1\r\nPAGE-WIDTH 300\r\nCG 4 10"),
        };

        var parser = new CpclByteParser();
        IReadOnlyList<CpclPage> pages = parser.Parse(payload);
        pages.Count.ShouldBe(1);

        var renderer = new CpclSkiaRenderer();
        using var tempDir = new TempDirectoryScope($"cpcl-005-6-{variant}");
        RenderOutput output = await renderer.RenderAsync(
            CreateJob(payload.Length),
            payload,
            tempDir.DirectoryPath,
            TestContext.Current.CancellationToken);

        output.Success.ShouldBeTrue(output.ErrorMessage);
        output.Pages.Count.ShouldBe(1);
        output.Pages[0].ImagePath.ShouldExistAsNonEmptyFile();
    }

    [Fact]
    public async Task MOD_CORE_005_7_OverflowingCgDimensions_NeverThrowsAndSkipsSafely()
    {
        byte[] payload =
        [
            .. System.Text.Encoding.ASCII.GetBytes("! 0 200 200 200 1\r\nCG 50000 50000 0 0 "),
            0xFF,
            .. System.Text.Encoding.ASCII.GetBytes("\r\nTEXT 4 0 10 20 OK\r\nPRINT\r\n"),
        ];

        var parser = new CpclByteParser();
        IReadOnlyList<CpclPage> pages = parser.Parse(payload);
        pages.Count.ShouldBe(1);

        var renderer = new CpclSkiaRenderer();
        using var tempDir = new TempDirectoryScope("cpcl-005-7");
        RenderOutput output = await renderer.RenderAsync(
            CreateJob(payload.Length),
            payload,
            tempDir.DirectoryPath,
            TestContext.Current.CancellationToken);

        output.Success.ShouldBeTrue(output.ErrorMessage);
        output.Pages.Count.ShouldBe(1);
        output.Pages[0].ImagePath.ShouldExistAsNonEmptyFile();
    }

    [Fact]
    public async Task ExpandedGraphics_WithOverflowingOrExcessiveDimensions_IsSkippedSafely()
    {
        byte[] payload = System.Text.Encoding.ASCII.GetBytes(
            "! 0 200 200 200 1\r\n"
            + "EG 65536 65536 0 0 FF\r\n"
            + "EG 600 100 0 0 FF\r\n"
            + "TEXT 4 0 10 20 SAFE\r\n"
            + "PRINT\r\n");

        var parser = new CpclByteParser();
        IReadOnlyList<CpclPage> pages = parser.Parse(payload);
        pages.Count.ShouldBe(1);
        pages[0].Commands.OfType<CpclCommand.Bitmap>().ShouldBeEmpty();

        var renderer = new CpclSkiaRenderer();
        using var tempDir = new TempDirectoryScope("cpcl-eg-overflow");
        RenderOutput output = await renderer.RenderAsync(
            CreateJob(payload.Length),
            payload,
            tempDir.DirectoryPath,
            TestContext.Current.CancellationToken);

        output.Success.ShouldBeTrue(output.ErrorMessage);
        output.Pages.Count.ShouldBe(1);
    }

    [Fact]
    public async Task RenderAsync_WithMoreThan100Pages_CapsRenderedPagesAt100()
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < 105; i++)
        {
            sb.Append("! 0 200 200 64 1\r\nPRINT\r\n");
        }

        byte[] payload = System.Text.Encoding.ASCII.GetBytes(sb.ToString());
        var renderer = new CpclSkiaRenderer();
        using var tempDir = new TempDirectoryScope("cpcl-page-cap");
        RenderOutput output = await renderer.RenderAsync(
            CreateJob(payload.Length),
            payload,
            tempDir.DirectoryPath,
            TestContext.Current.CancellationToken);

        output.Success.ShouldBeTrue(output.ErrorMessage);
        output.Pages.Count.ShouldBe(100);
    }

    private static PrintJob CreateJob(int payloadLength) => new()
    {
        Id = Guid.NewGuid(),
        SequenceNumber = 1,
        ReceivedAtUtc = TestTimeBaseline.DefaultUtcNow,
        Protocol = DetectedProtocol.Cpcl,
        Status = PrintJobStatus.Rendering,
        PayloadByteLength = payloadLength,
        RenderParameters = new RenderParameters(),
    };

    private static int CountNonWhitePixels(SKBitmap bitmap, int yStart, int yEnd)
    {
        int count = 0;
        int clampedEnd = Math.Min(yEnd, bitmap.Height);
        for (int y = Math.Max(0, yStart); y < clampedEnd; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                SKColor color = bitmap.GetPixel(x, y);
                if (color.Alpha > 0 && (color.Red < 245 || color.Green < 245 || color.Blue < 245))
                {
                    count++;
                }
            }
        }

        return count;
    }
}
