using System.Diagnostics;
using Avalonia.Headless.XUnit;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.IntegrationTests.Harness;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.IntegrationTests.Resilience;

public sealed class RenderTimeoutTests
{
    [AvaloniaFact]
    public async Task SYS_009_PostScriptTimeout_KillsOsProcessTreePreservesPrnAndReportsTimeout()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var app = await VirtualPrinterAppFixture.CreateAsync(
            settingsOverride: s => s with { PostScriptTimeout = TimeSpan.FromSeconds(30) },
            overrideGhostscriptLocator: true,
            ghostscriptPath: @"C:\gs\bin\gswin64c.exe",
            cancellationToken: ct);
        app.LabelaryServer.ExpectNoRequests();

        string startedFlag = app.TempDirectory.GetPath("gs-hang.flag");
        var startedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new FileSystemWatcher(app.TempDirectory.DirectoryPath, "gs-hang.flag");
        watcher.Created += (_, _) => startedTcs.TrySetResult();
        watcher.EnableRaisingEvents = true;

        app.ProcessLauncher.ExpectGhostscriptHangUntilKilled(startedFlag);
        byte[] psPayload = PrintPayloadSamples.CreatePostScriptStandard();
        await app.SendTcpPayloadAsync(psPayload, closeAfterSend: true, ct);

        if (!File.Exists(startedFlag))
        {
            await startedTcs.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
        }

        app.TimeProvider.Advance(TimeSpan.FromSeconds(31));
        PrintJobItemViewModel failed = await app.WaitForJobAsync(
            j => j.Protocol == DetectedProtocol.PostScript && j.Status == PrintJobStatus.Failed,
            ct);

        failed.ErrorCode.ShouldBe("GS_TIMEOUT");
        failed.ErrorMessage.ShouldNotBeBlank();
        int? pid = app.ProcessLauncher.RecordedInvocations[0].Result.ProcessId;
        pid.ShouldNotBeNull();
        HasProcessExited(pid.Value).ShouldBeTrue();
        (await app.Repository.ReadRawPayloadAsync(failed.Id, ct)).ShouldBe(psPayload);

        await app.VerifyAndDisposeAsync();
    }

    [AvaloniaFact]
    public async Task SYS_010_LabelaryTimeout_FailsZplWithoutBlockingConcurrentEscPosJob()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var app = await VirtualPrinterAppFixture.CreateAsync(
            settingsOverride: s => s with { LabelaryPageTimeout = TimeSpan.FromMilliseconds(250) },
            cancellationToken: ct);

        var zplArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.LabelaryServer.ExpectRequest(
            "/v1/printers/8dpmm/labels/4.00x6.00/0/",
            async (_, token) =>
            {
                zplArrived.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
                return new LabelaryStubResponse(200, []);
            });

        byte[] zplPayload = PrintPayloadSamples.CreateZplStandard();
        await app.SendTcpPayloadAsync(zplPayload, closeAfterSend: true, ct);
        await zplArrived.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

        byte[] escPosPayload = PrintPayloadSamples.CreateEscPosStandard();
        await app.SendTcpPayloadAsync(escPosPayload, closeAfterSend: true, ct);

        PrintJobItemViewModel escPosSucceeded = await app.WaitForJobAsync(
            j => j.Protocol == DetectedProtocol.EscPos && j.Status == PrintJobStatus.Succeeded,
            ct);
        PrintJobItemViewModel zplFailed = await app.WaitForJobAsync(
            j => j.Protocol == DetectedProtocol.Zpl && j.Status == PrintJobStatus.Failed,
            ct);

        escPosSucceeded.PageCount.ShouldBeGreaterThan(0);
        zplFailed.ErrorCode.ShouldBe("LABELARY_TIMEOUT");
        zplFailed.ErrorMessage.ShouldNotBeBlank();
        (await app.Repository.ReadRawPayloadAsync(zplFailed.Id, ct)).ShouldBe(zplPayload);

        await app.VerifyAndDisposeAsync();
    }

    private static bool HasProcessExited(int pid)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }
}
