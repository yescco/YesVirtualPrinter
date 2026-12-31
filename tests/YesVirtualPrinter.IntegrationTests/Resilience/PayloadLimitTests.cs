using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.IntegrationTests.Harness;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.IntegrationTests.Resilience;

public sealed class PayloadLimitTests
{
    [AvaloniaFact]
    public async Task SYS_008_OversizedPayload_IsAbortedWithAlertZeroOrphansAndNextValidJobSucceeds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const long maxBytes = 64 * 1024;
        await using var app = await VirtualPrinterAppFixture.CreateAsync(
            settingsOverride: s => s with { MaxPayloadBytes = maxBytes },
            cancellationToken: ct);
        app.LabelaryServer.ExpectNoRequests();

        var rejectedTcs = new TaskCompletionSource<FrameRejectedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Pipeline.FrameRejected += (_, args) => rejectedTcs.TrySetResult(args);

        byte[] oversized = new byte[maxBytes + 4096];
        Array.Fill(oversized, (byte)'A');
        await app.SendTcpPayloadAsync(oversized, closeAfterSend: true, ct);

        FrameRejectedEventArgs rejected = await rejectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        rejected.Reason.ShouldBe(FrameRejectReason.PayloadTooLarge);
        Dispatcher.UIThread.RunJobs();

        app.ViewModel.HasAlert.ShouldBeTrue();
        app.ViewModel.AlertMessage.ShouldNotBeBlank();
        app.Window.FindControl<Border>("AlertBanner").ShouldNotBeNull().IsVisible.ShouldBeTrue();
        app.ViewModel.Jobs.ShouldBeEmpty();
        (await app.Repository.ListJobsAsync(100, ct)).ShouldBeEmpty();
        Directory.EnumerateFiles(app.TempDirectory.DirectoryPath, "*.prn", SearchOption.AllDirectories).ShouldBeEmpty();

        byte[] validEscPos = PrintPayloadSamples.CreateEscPosStandard();
        await app.SendTcpPayloadAsync(validEscPos, closeAfterSend: true, ct);

        PrintJobItemViewModel succeeded = await app.WaitForJobAsync(
            j => j.Protocol == DetectedProtocol.EscPos && j.Status == PrintJobStatus.Succeeded,
            ct);
        succeeded.PayloadByteLength.ShouldBe(validEscPos.Length);

        await app.VerifyAndDisposeAsync();
    }
}
