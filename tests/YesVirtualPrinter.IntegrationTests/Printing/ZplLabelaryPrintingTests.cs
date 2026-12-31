using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Shouldly;
using SkiaSharp;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.IntegrationTests.Harness;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.IntegrationTests.Printing;

public sealed class ZplLabelaryPrintingTests
{
    [AvaloniaFact]
    public async Task SYS_004_ZplLabelary_Handles429ErrorThenReRendersAt12DpmmMultiPageAndPaginates()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var app = await VirtualPrinterAppFixture.CreateAsync(cancellationToken: ct);

        byte[] zplPayload = PrintPayloadSamples.CreateZplStandard();
        byte[] pngBytes = CreateValidPngBytes();

        app.LabelaryServer.ExpectStatus("/v1/printers/8dpmm/labels/4.00x6.00/0/", 429, "Rate limit exceeded");
        await app.SendTcpPayloadAsync(zplPayload, closeAfterSend: true, ct);

        PrintJobItemViewModel failedItem = await app.WaitForJobAsync(
            j => j.Protocol == DetectedProtocol.Zpl && j.Status == PrintJobStatus.Failed,
            ct);

        failedItem.ErrorMessage.ShouldNotBeBlank();
        (await app.Repository.ReadRawPayloadAsync(failedItem.Id, ct)).ShouldBe(zplPayload);

        ListBox jobList = app.Window.FindControl<ListBox>("JobHistoryListBox").ShouldNotBeNull();
        jobList.SelectedItem = failedItem;
        Dispatcher.UIThread.RunJobs();

        app.LabelaryServer.ExpectPngPage("/v1/printers/12dpmm/labels/4.00x6.00/0/", pngBytes, totalCount: 2);
        app.LabelaryServer.ExpectPngPage("/v1/printers/12dpmm/labels/4.00x6.00/1/", pngBytes, totalCount: 2);

        ReRenderPanelView reRenderPanel = app.Window.FindControl<ReRenderPanelView>("ReRenderPanelControl").ShouldNotBeNull();
        reRenderPanel.FindControl<ComboBox>("ZplDpmmComboBox").ShouldNotBeNull().SelectedItem = 12;
        Dispatcher.UIThread.RunJobs();

        Button reRenderButton = reRenderPanel.FindControl<Button>("ReRenderButton").ShouldNotBeNull();
        IAsyncRelayCommand reRenderCmd = reRenderButton.Command.ShouldBeAssignableTo<IAsyncRelayCommand>().ShouldNotBeNull();
        await reRenderCmd.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        PrintJobItemViewModel succeededItem = await app.WaitForJobAsync(
            j => j.Id == failedItem.Id && j.Status == PrintJobStatus.Succeeded && j.PageCount == 2,
            ct);

        succeededItem.PageCount.ShouldBe(2);
        PreviewCanvasView preview = app.Window.FindControl<PreviewCanvasView>("PreviewCanvasControl").ShouldNotBeNull();
        TextBlock pageText = preview.FindControl<TextBlock>("PageIndicatorText").ShouldNotBeNull();
        Button nextButton = preview.FindControl<Button>("NextPageButton").ShouldNotBeNull();

        pageText.Text.ShouldBe("1 / 2");
        nextButton.IsEffectivelyEnabled.ShouldBeTrue();
        nextButton.Command!.Execute(nextButton.CommandParameter);
        Dispatcher.UIThread.RunJobs();
        pageText.Text.ShouldBe("2 / 2");

        await app.VerifyAndDisposeAsync();
    }

    private static byte[] CreateValidPngBytes()
    {
        using var bitmap = new SKBitmap(16, 16);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var paint = new SKPaint { Color = SKColors.Black };
        canvas.DrawRect(2, 2, 12, 12, paint);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
