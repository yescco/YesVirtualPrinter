using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.IntegrationTests.Harness;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.IntegrationTests.Printing;

public sealed class PostScriptPrintingTests
{
    [AvaloniaFact]
    public async Task SYS_001_PostScriptOverTcp_RendersMultiPagePaginatesAndInspectsHexAndText()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var app = await VirtualPrinterAppFixture.CreateAsync(
            overrideGhostscriptLocator: true,
            ghostscriptPath: @"C:\gs\bin\gswin64c.exe",
            cancellationToken: ct);

        app.LabelaryServer.ExpectNoRequests();
        app.ProcessLauncher.ExpectGhostscriptPages(pageCount: 2);

        byte[] payload = PrintPayloadSamples.CreatePostScriptWithUelAndPjl();
        await app.SendTcpPayloadAsync(payload, closeAfterSend: true, ct);

        PrintJobItemViewModel jobItem = await app.WaitForJobAsync(
            j => j.Protocol == DetectedProtocol.PostScript && j.Status == PrintJobStatus.Succeeded,
            ct);

        jobItem.PageCount.ShouldBe(2);
        jobItem.PayloadByteLength.ShouldBe(payload.Length);
        app.ProcessLauncher.RecordedInvocations.Count.ShouldBe(1);
        app.ProcessLauncher.RecordedInvocations[0].Request.Arguments.ShouldContain(
            a => string.Equals(a, "-dSAFER", StringComparison.Ordinal));

        ListBox jobList = app.Window.FindControl<ListBox>("JobHistoryListBox").ShouldNotBeNull();
        jobList.SelectedItem = jobItem;
        Dispatcher.UIThread.RunJobs();

        PreviewCanvasView preview = app.Window.FindControl<PreviewCanvasView>("PreviewCanvasControl").ShouldNotBeNull();
        TextBlock pageText = preview.FindControl<TextBlock>("PageIndicatorText").ShouldNotBeNull();
        Button nextButton = preview.FindControl<Button>("NextPageButton").ShouldNotBeNull();
        pageText.Text.ShouldBe("1 / 2");
        nextButton.IsEffectivelyEnabled.ShouldBeTrue();
        nextButton.Command!.Execute(nextButton.CommandParameter);
        Dispatcher.UIThread.RunJobs();
        pageText.Text.ShouldBe("2 / 2");

        VerifyRawPayloadInspector(app);
        await app.VerifyAndDisposeAsync();
    }

    private static void VerifyRawPayloadInspector(VirtualPrinterAppFixture app)
    {
        RawPayloadInspectorView inspector = app.Window.FindControl<RawPayloadInspectorView>("RawPayloadControl").ShouldNotBeNull();
        RadioButton hexRadio = inspector.FindControl<RadioButton>("HexModeRadio").ShouldNotBeNull();
        RadioButton textRadio = inspector.FindControl<RadioButton>("TextModeRadio").ShouldNotBeNull();
        TextBox contentBox = inspector.FindControl<TextBox>("PayloadContentTextBox").ShouldNotBeNull();

        hexRadio.IsChecked.ShouldBe(true);
        contentBox.Text.ShouldNotBeBlank();
        contentBox.Text!.ShouldContain("1B 25");

        textRadio.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        contentBox.Text.ShouldNotBeBlank();
        contentBox.Text!.ShouldContain("%!PS-Adobe-3.0");
    }
}
