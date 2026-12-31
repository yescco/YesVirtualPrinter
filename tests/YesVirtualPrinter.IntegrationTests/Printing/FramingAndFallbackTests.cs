using System.Net;
using System.Net.Sockets;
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

public sealed class FramingAndFallbackTests
{
    [AvaloniaFact]
    public async Task SYS_005_SingleOpenConnection_SplitsByIdleTimeoutAndFallsBackToPlainText()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var app = await VirtualPrinterAppFixture.CreateAsync(cancellationToken: ct);
        app.LabelaryServer.ExpectNoRequests();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, app.Listener.BoundPort, ct);
        NetworkStream stream = client.GetStream();
        await using (stream.ConfigureAwait(true))
        {
            await stream.WriteAsync(PrintPayloadSamples.CreatePlainTextSample(), ct);
            await stream.FlushAsync(ct);
            await app.WaitForChunkBufferedAsync(1, ct);

            app.TimeProvider.Advance(TimeSpan.FromMilliseconds(550));
            PrintJobItemViewModel plainJob = await app.WaitForJobAsync(
                j => j.Protocol == DetectedProtocol.PlainText && j.Status == PrintJobStatus.Succeeded,
                ct);

            plainJob.Job.Pages.ShouldBeNonEmpty();
            plainJob.Job.Pages[0].ImagePath.ShouldExistAsNonEmptyFile();

            await stream.WriteAsync(PrintPayloadSamples.CreateEscPosStandard(), ct);
            await stream.FlushAsync(ct);
            await app.WaitForChunkBufferedAsync(2, ct);
            client.Client.Shutdown(SocketShutdown.Send);

            PrintJobItemViewModel escPosJob = await app.WaitForJobAsync(
                j => j.Protocol == DetectedProtocol.EscPos && j.Status == PrintJobStatus.Succeeded,
                ct);

            escPosJob.Id.ShouldNotBe(plainJob.Id);
            app.ViewModel.Jobs.Count.ShouldBe(2);

            ListBox jobList = app.Window.FindControl<ListBox>("JobHistoryListBox").ShouldNotBeNull();
            jobList.SelectedItem = plainJob;
            Dispatcher.UIThread.RunJobs();

            RawPayloadInspectorView inspector = app.Window.FindControl<RawPayloadInspectorView>("RawPayloadControl").ShouldNotBeNull();
            inspector.FindControl<TextBox>("PayloadContentTextBox").ShouldNotBeNull().Text.ShouldNotBeBlank();
        }

        await app.VerifyAndDisposeAsync();
    }
}
