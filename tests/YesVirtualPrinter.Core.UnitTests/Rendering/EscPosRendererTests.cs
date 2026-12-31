using Shouldly;
using SkiaSharp;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Rendering.EscPos;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;

namespace YesVirtualPrinter.Core.UnitTests.Rendering;

public sealed class EscPosRendererTests
{
    [Fact]
    public async Task MOD_CORE_004_1_Render80mmGb18030CenteredScaled_Produces576PxPngWithNonWhitePixels()
    {
        byte[] payload = PrintPayloadSamples.CreateEscPosGb18030CenteredScaled();
        var renderer = new EscPosSkiaRenderer();
        using var tempDir = new TempDirectoryScope("escpos-004-1");

        renderer.CanRender(DetectedProtocol.EscPos).ShouldBeTrue();
        RenderOutput output = await renderer.RenderAsync(
            CreateJob(paperWidthMm: 80, encodingName: "GB18030", payload.Length),
            payload,
            tempDir.DirectoryPath,
            TestContext.Current.CancellationToken);

        output.Success.ShouldBeTrue(output.ErrorMessage);
        output.Pages.ShouldBeNonEmpty();
        RenderedPage page = output.Pages[0];
        page.ImagePath.ShouldExistAsNonEmptyFile();

        using SKBitmap? bitmap = SKBitmap.Decode(page.ImagePath);
        bitmap.ShouldNotBeNull();
        bitmap.Width.ShouldBe(576);
        page.PixelWidth.ShouldBe(576);
        page.PixelHeight.ShouldBe(bitmap.Height);
        CountNonWhitePixels(bitmap, 0, bitmap.Height).ShouldBeGreaterThan(50);
    }

    [Fact]
    public async Task MOD_CORE_004_2_Render58mmUtf8Chinese_Produces384PxPngWithNonWhitePixels()
    {
        byte[] payload = PrintPayloadSamples.CreateEscPosUtf8Chinese();
        var renderer = new EscPosSkiaRenderer();
        using var tempDir = new TempDirectoryScope("escpos-004-2");

        RenderOutput output = await renderer.RenderAsync(
            CreateJob(paperWidthMm: 58, encodingName: "UTF-8", payload.Length),
            payload,
            tempDir.DirectoryPath,
            TestContext.Current.CancellationToken);

        output.Success.ShouldBeTrue(output.ErrorMessage);
        output.Pages.ShouldBeNonEmpty();
        RenderedPage page = output.Pages[0];
        page.ImagePath.ShouldExistAsNonEmptyFile();

        using SKBitmap? bitmap = SKBitmap.Decode(page.ImagePath);
        bitmap.ShouldNotBeNull();
        bitmap.Width.ShouldBe(384);
        CountNonWhitePixels(bitmap, 0, bitmap.Height).ShouldBeGreaterThan(50);
    }

    [Fact]
    public async Task MOD_CORE_004_3_RenderRasterCheckerboard_DrawsNonWhitePixelsInBitmapRegion()
    {
        byte[] payload = PrintPayloadSamples.CreateEscPosRasterCheckerboard();
        var renderer = new EscPosSkiaRenderer();
        using var tempDir = new TempDirectoryScope("escpos-004-3");

        RenderOutput output = await renderer.RenderAsync(
            CreateJob(paperWidthMm: 80, encodingName: "UTF-8", payload.Length),
            payload,
            tempDir.DirectoryPath,
            TestContext.Current.CancellationToken);

        output.Success.ShouldBeTrue(output.ErrorMessage);
        output.Pages.ShouldBeNonEmpty();

        using SKBitmap? bitmap = SKBitmap.Decode(output.Pages[0].ImagePath);
        bitmap.ShouldNotBeNull();
        bitmap.Width.ShouldBe(576);
        CountNonWhitePixels(bitmap, 0, bitmap.Height).ShouldBeGreaterThanOrEqualTo(16);
    }

    [Fact]
    public async Task MOD_CORE_004_4_RenderCode128AndQr_DrawsBothBarcodesInPng()
    {
        byte[] payload = PrintPayloadSamples.CreateEscPosBarcodeAndQr();
        var renderer = new EscPosSkiaRenderer();
        using var tempDir = new TempDirectoryScope("escpos-004-4");

        RenderOutput output = await renderer.RenderAsync(
            CreateJob(paperWidthMm: 80, encodingName: "UTF-8", payload.Length),
            payload,
            tempDir.DirectoryPath,
            TestContext.Current.CancellationToken);

        output.Success.ShouldBeTrue(output.ErrorMessage);
        output.Pages.ShouldBeNonEmpty();

        using SKBitmap? bitmap = SKBitmap.Decode(output.Pages[0].ImagePath);
        bitmap.ShouldNotBeNull();
        bitmap.Height.ShouldBeGreaterThan(100);

        int midpoint = bitmap.Height / 2;
        CountNonWhitePixels(bitmap, 0, midpoint).ShouldBeGreaterThan(100);
        CountNonWhitePixels(bitmap, midpoint, bitmap.Height).ShouldBeGreaterThan(100);
    }

    [Fact]
    public async Task MOD_CORE_004_5_RenderUnknownAndTruncatedCommandsWithCut_SucceedsAndDrawsCutMarker()
    {
        byte[] payload = PrintPayloadSamples.CreateEscPosWithUnknownAndTruncatedCommands();
        var renderer = new EscPosSkiaRenderer();
        using var tempDir = new TempDirectoryScope("escpos-004-5");

        RenderOutput output = await renderer.RenderAsync(
            CreateJob(paperWidthMm: 80, encodingName: "UTF-8", payload.Length),
            payload,
            tempDir.DirectoryPath,
            TestContext.Current.CancellationToken);

        output.Success.ShouldBeTrue(output.ErrorMessage);
        output.Pages.ShouldBeNonEmpty();

        using SKBitmap? bitmap = SKBitmap.Decode(output.Pages[0].ImagePath);
        bitmap.ShouldNotBeNull();
        CountNonWhitePixels(bitmap, 0, bitmap.Height).ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task EscPosSkiaRenderer_VeryTallInput_CapsCanvasHeightAt32768()
    {
        string lines = string.Concat(Enumerable.Repeat("A\n", 1500));
        byte[] payload = [0x1B, 0x40, .. System.Text.Encoding.ASCII.GetBytes(lines)];
        var renderer = new EscPosSkiaRenderer();
        using var tempDir = new TempDirectoryScope("escpos-height-cap");

        RenderOutput output = await renderer.RenderAsync(
            CreateJob(paperWidthMm: 80, encodingName: "UTF-8", payload.Length),
            payload,
            tempDir.DirectoryPath,
            TestContext.Current.CancellationToken);

        output.Success.ShouldBeTrue(output.ErrorMessage);
        output.Pages.Count.ShouldBe(1);
        output.Pages[0].PixelHeight.ShouldBeLessThanOrEqualTo(32_768);
        output.Pages[0].PixelHeight.ShouldBeGreaterThan(30_000);

        using SKBitmap? bitmap = SKBitmap.Decode(output.Pages[0].ImagePath);
        bitmap.ShouldNotBeNull();
        bitmap.Height.ShouldBe(output.Pages[0].PixelHeight);
    }

    private static PrintJob CreateJob(int paperWidthMm, string encodingName, int payloadLength) => new()
    {
        Id = Guid.NewGuid(),
        SequenceNumber = 1,
        ReceivedAtUtc = TestTimeBaseline.DefaultUtcNow,
        Protocol = DetectedProtocol.EscPos,
        Status = PrintJobStatus.Rendering,
        PayloadByteLength = payloadLength,
        RenderParameters = new RenderParameters
        {
            EscPosPaperWidthMm = paperWidthMm,
            TextEncodingName = encodingName,
        },
    };

    private static int CountNonWhitePixels(SKBitmap bitmap, int yStart, int yEnd)
    {
        int count = 0;
        for (int y = yStart; y < yEnd; y++)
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
