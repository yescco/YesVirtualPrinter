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

namespace YesVirtualPrinter.IntegrationTests.Workbench;

public sealed class PersistenceReplayExportFifoTests
{
    [AvaloniaFact]
    public async Task SYS_006_ExportReplayAndRestart_PreservesHistorySettingsAndPreview()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var app = await VirtualPrinterAppFixture.CreateAsync(cancellationToken: ct);
        app.LabelaryServer.ExpectNoRequests();

        byte[] payload = PrintPayloadSamples.CreateEscPosGb18030CenteredScaled();
        await app.SendTcpPayloadAsync(payload, closeAfterSend: true, ct);

        PrintJobItemViewModel firstJob = await app.WaitForJobAsync(
            j => j.Protocol == DetectedProtocol.EscPos && j.Status == PrintJobStatus.Succeeded,
            ct);

        app.Window.FindControl<ListBox>("JobHistoryListBox").ShouldNotBeNull().SelectedItem = firstJob;
        Dispatcher.UIThread.RunJobs();

        await VerifyExportsAsync(app, payload, ct);
        await VerifyReplayAsync(app, firstJob.Id, payload, ct);
        await VerifyRestartRestoresHistoryAsync(app, ct);

        await app.VerifyAndDisposeAsync();
    }

    [AvaloniaFact]
    public async Task SYS_006_FifoRetention_ExceedingMaxHistoryJobs_EvictsOldestDbAndDiskArtifacts()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var app = await VirtualPrinterAppFixture.CreateAsync(
            settingsOverride: s => s with { MaxHistoryJobs = 3 },
            cancellationToken: ct);
        app.LabelaryServer.ExpectNoRequests();

        List<PrintJobItemViewModel> created = [];
        for (int i = 0; i < 5; i++)
        {
            byte[] payload = PrintPayloadSamples.CreatePlainTextSample();
            await app.SendTcpPayloadAsync(payload, closeAfterSend: true, ct);
            int expectedSeq = i + 1;
            PrintJobItemViewModel item = await app.WaitForJobAsync(
                j => j.SequenceNumber == expectedSeq && j.Status == PrintJobStatus.Succeeded,
                ct);
            created.Add(item);
        }

        app.ViewModel.Jobs.Count.ShouldBe(3);
        app.ViewModel.Jobs.Select(j => j.Id).ShouldBe([created[4].Id, created[3].Id, created[2].Id]);

        IReadOnlyList<PrintJob> persisted = await app.Repository.ListJobsAsync(100, ct);
        persisted.Count.ShouldBe(3);
        Directory.Exists(Path.GetDirectoryName(created[0].Job.RawPayloadPath)!).ShouldBeFalse();
        Directory.Exists(Path.GetDirectoryName(created[1].Job.RawPayloadPath)!).ShouldBeFalse();
        created[2].Job.RawPayloadPath.ShouldExistAsNonEmptyFile();

        await app.VerifyAndDisposeAsync();
    }

    private static async Task VerifyExportsAsync(VirtualPrinterAppFixture app, byte[] expectedPayload, CancellationToken ct)
    {
        RawPayloadInspectorView inspector = app.Window.FindControl<RawPayloadInspectorView>("RawPayloadControl").ShouldNotBeNull();
        string pngExportPath = app.TempDirectory.GetPath(Path.Combine("exports", "exported_page.png"));
        string prnExportPath = app.TempDirectory.GetPath(Path.Combine("exports", "exported_raw.prn"));
        Directory.CreateDirectory(Path.GetDirectoryName(pngExportPath)!);

        app.FileDialogService.EnqueueSavePath(pngExportPath);
        Button exportPngButton = inspector.FindControl<Button>("ExportPngButton").ShouldNotBeNull();
        await ExecuteAsyncCommand(exportPngButton).ConfigureAwait(true);
        pngExportPath.ShouldExistAsNonEmptyFile();
        using (SKBitmap? exportedBitmap = SKBitmap.Decode(pngExportPath))
        {
            exportedBitmap.ShouldNotBeNull();
            exportedBitmap.Width.ShouldBe(576);
        }

        app.FileDialogService.EnqueueSavePath(prnExportPath);
        Button exportPrnButton = inspector.FindControl<Button>("ExportPrnButton").ShouldNotBeNull();
        await ExecuteAsyncCommand(exportPrnButton).ConfigureAwait(true);
        (await File.ReadAllBytesAsync(prnExportPath, ct).ConfigureAwait(true)).ShouldBe(expectedPayload);
    }

    private static async Task VerifyReplayAsync(
        VirtualPrinterAppFixture app,
        Guid originalJobId,
        byte[] expectedPayload,
        CancellationToken ct)
    {
        RawPayloadInspectorView inspector = app.Window.FindControl<RawPayloadInspectorView>("RawPayloadControl").ShouldNotBeNull();
        Button replayButton = inspector.FindControl<Button>("ReplayButton").ShouldNotBeNull();
        await ExecuteAsyncCommand(replayButton).ConfigureAwait(true);

        PrintJobItemViewModel replayed = await app.WaitForJobAsync(
            j => j.Id != originalJobId && j.Status == PrintJobStatus.Succeeded,
            ct).ConfigureAwait(true);

        replayed.Protocol.ShouldBe(DetectedProtocol.EscPos);
        app.ViewModel.Jobs.Count.ShouldBe(2);
        (await app.Repository.ReadRawPayloadAsync(replayed.Id, ct).ConfigureAwait(true)).ShouldBe(expectedPayload);
    }

    private static async Task VerifyRestartRestoresHistoryAsync(VirtualPrinterAppFixture app, CancellationToken ct)
    {
        await app.RestartAsync(ct).ConfigureAwait(true);

        app.ViewModel.Jobs.Count.ShouldBe(2);
        app.ViewModel.Jobs[0].SequenceNumber.ShouldBeGreaterThan(app.ViewModel.Jobs[1].SequenceNumber);
        app.ViewModel.SelectedJob.ShouldNotBeNull();

        PreviewCanvasView preview = app.Window.FindControl<PreviewCanvasView>("PreviewCanvasControl").ShouldNotBeNull();
        preview.FindControl<TextBlock>("PageIndicatorText").ShouldNotBeNull().Text.ShouldBe("1 / 1");
        app.ViewModel.PreviewCanvas.CurrentPageBitmap.ShouldNotBeNull();
    }

    private static async Task ExecuteAsyncCommand(Button button)
    {
        button.IsEffectivelyEnabled.ShouldBeTrue($"Expected button '{button.Name}' to be enabled.");
        IAsyncRelayCommand command = button.Command.ShouldBeAssignableTo<IAsyncRelayCommand>().ShouldNotBeNull();
        await command.ExecuteAsync(button.CommandParameter).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();
    }
}
