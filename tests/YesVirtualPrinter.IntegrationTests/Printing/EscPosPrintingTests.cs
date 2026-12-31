using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Shouldly;
using SkiaSharp;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.IntegrationTests.Harness;
using YesVirtualPrinter.TestSupport.TestData;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.IntegrationTests.Printing;

public sealed class EscPosPrintingTests
{
    [AvaloniaFact]
    public async Task SYS_002_EscPosOverTcp_Renders80mmAndReRendersTo58mmOfflineWithImmutablePrn()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var app = await VirtualPrinterAppFixture.CreateAsync(cancellationToken: ct);
        app.LabelaryServer.ExpectNoRequests();

        byte[] payload = BuildRichEscPosPayload();
        await app.SendTcpPayloadAsync(payload, closeAfterSend: true, ct);

        PrintJobItemViewModel jobItem = await app.WaitForJobAsync(
            j => j.Protocol == DetectedProtocol.EscPos && j.Status == PrintJobStatus.Succeeded,
            ct);

        using (SKBitmap? initialBitmap = SKBitmap.Decode(jobItem.Job.Pages[0].ImagePath))
        {
            initialBitmap.ShouldNotBeNull();
            initialBitmap.Width.ShouldBe(576);
        }

        ListBox jobList = app.Window.FindControl<ListBox>("JobHistoryListBox").ShouldNotBeNull();
        jobList.SelectedItem = jobItem;
        Dispatcher.UIThread.RunJobs();

        ReRenderPanelView reRenderPanel = app.Window.FindControl<ReRenderPanelView>("ReRenderPanelControl").ShouldNotBeNull();
        ComboBox paperCombo = reRenderPanel.FindControl<ComboBox>("EscPosPaperWidthComboBox").ShouldNotBeNull();
        Button reRenderButton = reRenderPanel.FindControl<Button>("ReRenderButton").ShouldNotBeNull();

        paperCombo.SelectedItem = 58;
        Dispatcher.UIThread.RunJobs();

        IAsyncRelayCommand reRenderCmd = reRenderButton.Command.ShouldBeAssignableTo<IAsyncRelayCommand>().ShouldNotBeNull();
        await reRenderCmd.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        PrintJobItemViewModel updated = await app.WaitForJobAsync(
            j => j.Id == jobItem.Id && j.Status == PrintJobStatus.Succeeded && j.Job.Pages.Count > 0 && j.Job.Pages[0].PixelWidth == 384,
            ct);

        updated.Job.Pages[0].PixelWidth.ShouldBe(384);
        app.ViewModel.Jobs.Count.ShouldBe(1);
        (await app.Repository.ReadRawPayloadAsync(jobItem.Id, ct)).ShouldBe(payload);
        app.LabelaryServer.RecordedRequests.ShouldBeEmpty();

        await app.VerifyAndDisposeAsync();
    }

    private static byte[] BuildRichEscPosPayload()
    {
        byte[] headerAndChinese = PrintPayloadSamples.CreateEscPosGb18030CenteredScaled()[..^3];
        byte[] raster = [0x1D, 0x76, 0x30, 0x00, 0x02, 0x00, 0x02, 0x00, 0xAA, 0x55, 0x55, 0xAA];
        byte[] barcodeAndQr = PrintPayloadSamples.CreateEscPosBarcodeAndQr()[2..];
        return [.. headerAndChinese, .. raster, .. barcodeAndQr];
    }
}
