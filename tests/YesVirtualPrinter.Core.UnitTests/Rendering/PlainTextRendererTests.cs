using Shouldly;
using SkiaSharp;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Rendering.PlainText;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;

namespace YesVirtualPrinter.Core.UnitTests.Rendering;

public sealed class PlainTextRendererTests
{
    public static TheoryData<DetectedProtocol, int, int, string> ProtocolDefaultCases => new()
    {
        { DetectedProtocol.PostScript, 300, 80, "GB18030" },
        { DetectedProtocol.Zpl, 300, 80, "GB18030" },
        { DetectedProtocol.EscPos, 203, 58, "UTF-8" },
        { DetectedProtocol.Cpcl, 203, 80, "GB18030" },
        { DetectedProtocol.PlainText, 203, 80, "UTF-8" },
    };

    [Fact]
    public async Task PlainTextSkiaRenderer_RendersUtf8AndGb18030TextToNonEmptyPng()
    {
        var renderer = new PlainTextSkiaRenderer();
        renderer.CanRender(DetectedProtocol.PlainText).ShouldBeTrue();
        renderer.CanRender(DetectedProtocol.PostScript).ShouldBeFalse();

        byte[] utf8Payload = PrintPayloadSamples.CreatePlainTextSample();
        using var utf8Dir = new TempDirectoryScope("plaintext-utf8");
        RenderOutput utf8Output = await renderer.RenderAsync(
            CreateJob(utf8Payload.Length, "UTF-8"),
            utf8Payload,
            utf8Dir.DirectoryPath,
            TestContext.Current.CancellationToken);

        utf8Output.Success.ShouldBeTrue(utf8Output.ErrorMessage);
        utf8Output.Pages.Count.ShouldBe(1);
        utf8Output.Pages[0].ImagePath.ShouldExistAsNonEmptyFile();
        using SKBitmap? utf8Bitmap = SKBitmap.Decode(utf8Output.Pages[0].ImagePath);
        utf8Bitmap.ShouldNotBeNull();
        CountNonWhitePixels(utf8Bitmap).ShouldBeGreaterThan(50);

        byte[] gbPayload = PrintPayloadSamples.CreatePlainTextGb18030Sample();
        using var gbDir = new TempDirectoryScope("plaintext-gb18030");
        RenderOutput gbOutput = await renderer.RenderAsync(
            CreateJob(gbPayload.Length, "GB18030"),
            gbPayload,
            gbDir.DirectoryPath,
            TestContext.Current.CancellationToken);

        gbOutput.Success.ShouldBeTrue(gbOutput.ErrorMessage);
        gbOutput.Pages.Count.ShouldBe(1);
        using SKBitmap? gbBitmap = SKBitmap.Decode(gbOutput.Pages[0].ImagePath);
        gbBitmap.ShouldNotBeNull();
        CountNonWhitePixels(gbBitmap).ShouldBeGreaterThan(20);
    }

    [Theory]
    [MemberData(nameof(ProtocolDefaultCases))]
    public void RenderParameters_ForProtocolDefaults_MapsAllFiveProtocolsFromSettings(
        DetectedProtocol protocol,
        int expectedDpi,
        int expectedPaperWidthMm,
        string expectedEncoding)
    {
        var settings = new AppSettings
        {
            DefaultPostScriptDpi = 300,
            DefaultZplDpmm = 12,
            DefaultEscPosPaperWidthMm = expectedPaperWidthMm,
            DefaultTextEncodingName = expectedEncoding,
        };

        RenderParameters parameters = RenderParameters.ForProtocolDefaults(protocol, settings);

        parameters.Dpi.ShouldBe(expectedDpi);
        parameters.EscPosPaperWidthMm.ShouldBe(expectedPaperWidthMm);
        parameters.TextEncodingName.ShouldBe(expectedEncoding);
    }

    [Fact]
    public async Task PlainTextSkiaRenderer_VeryTallInput_CapsCanvasHeightAt32768()
    {
        string text = string.Join('\n', Enumerable.Repeat("A", 2000));
        byte[] payload = System.Text.Encoding.UTF8.GetBytes(text);
        var renderer = new PlainTextSkiaRenderer();
        using var tempDir = new TempDirectoryScope("plaintext-height-cap");

        RenderOutput output = await renderer.RenderAsync(
            CreateJob(payload.Length, "UTF-8"),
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

    private static PrintJob CreateJob(int payloadLength, string encodingName) => new()
    {
        Id = Guid.NewGuid(),
        SequenceNumber = 1,
        ReceivedAtUtc = TestTimeBaseline.DefaultUtcNow,
        Protocol = DetectedProtocol.PlainText,
        Status = PrintJobStatus.Rendering,
        PayloadByteLength = payloadLength,
        RenderParameters = new RenderParameters
        {
            TextEncodingName = encodingName,
        },
    };

    private static int CountNonWhitePixels(SKBitmap bitmap)
    {
        int count = 0;
        for (int y = 0; y < bitmap.Height; y++)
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
