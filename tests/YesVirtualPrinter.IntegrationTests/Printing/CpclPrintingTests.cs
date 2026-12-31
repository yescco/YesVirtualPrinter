using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Shouldly;
using SkiaSharp;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.IntegrationTests.Harness;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.IntegrationTests.Printing;

public sealed class CpclPrintingTests
{
    [AvaloniaFact]
    public async Task SYS_003_CpclOverTcp_Renders400PxLabelWithQrAndBinaryCgOffline()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var app = await VirtualPrinterAppFixture.CreateAsync(cancellationToken: ct);
        app.LabelaryServer.ExpectNoRequests();

        byte[] payload = BuildRichCpclPayload();
        await app.SendTcpPayloadAsync(payload, closeAfterSend: true, ct);

        PrintJobItemViewModel jobItem = await app.WaitForJobAsync(
            j => j.Protocol == DetectedProtocol.Cpcl && j.Status == PrintJobStatus.Succeeded,
            ct);

        jobItem.PayloadByteLength.ShouldBe(payload.Length);
        jobItem.PageCount.ShouldBe(1);
        jobItem.Job.Pages[0].ImagePath.ShouldExistAsNonEmptyFile();

        using (SKBitmap? bitmap = SKBitmap.Decode(jobItem.Job.Pages[0].ImagePath))
        {
            bitmap.ShouldNotBeNull();
            bitmap.Height.ShouldBe(400);
            CountNonWhitePixels(bitmap).ShouldBeGreaterThan(100);
        }

        ListBox jobList = app.Window.FindControl<ListBox>("JobHistoryListBox").ShouldNotBeNull();
        jobList.SelectedItem = jobItem;
        Dispatcher.UIThread.RunJobs();

        PreviewCanvasView preview = app.Window.FindControl<PreviewCanvasView>("PreviewCanvasControl").ShouldNotBeNull();
        preview.FindControl<TextBlock>("PageIndicatorText").ShouldNotBeNull().Text.ShouldBe("1 / 1");
        app.LabelaryServer.RecordedRequests.ShouldBeEmpty();

        await app.VerifyAndDisposeAsync();
    }

    private static byte[] BuildRichCpclPayload()
    {
        byte[] prefix = Encoding.ASCII.GetBytes(
            "! 0 200 200 400 1\r\nPAGE-WIDTH 400\r\n" +
            "BOX 10 10 380 380 2\r\n" +
            "TEXT 4 0 20 20 CPCL LABEL\r\n" +
            "BARCODE QR 20 80 M 2 U 5\r\nMA,https://yes.example\r\nENDQR\r\n" +
            "CG 2 2 20 300 ");
        byte[] binary = [0xFF, 0x0A, 0x0D, 0xFF];
        byte[] suffix = Encoding.ASCII.GetBytes("\r\nTEXT 4 0 20 330 AFTER CG\r\nPRINT\r\n");
        return [.. prefix, .. binary, .. suffix];
    }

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
