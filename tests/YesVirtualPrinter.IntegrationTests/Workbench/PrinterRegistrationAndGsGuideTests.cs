using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.IntegrationTests.Harness;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.IntegrationTests.Workbench;

public sealed class PrinterRegistrationAndGsGuideTests
{
    [AvaloniaFact]
    public async Task SYS_007_MissingGhostscript_SelectExecutableAndReRender_SucceedsWithoutDataLoss()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var app = await VirtualPrinterAppFixture.CreateAsync(
            overrideGhostscriptLocator: true,
            ghostscriptPath: null,
            cancellationToken: ct);
        app.LabelaryServer.ExpectNoRequests();

        PrinterStatusBarView statusBar = app.Window.FindControl<PrinterStatusBarView>("PrinterStatusBarControl").ShouldNotBeNull();
        StackPanel guidancePanel = statusBar.FindControl<StackPanel>("GhostscriptGuidancePanel").ShouldNotBeNull();
        TextBlock guideText = statusBar.FindControl<TextBlock>("GhostscriptInstallCommandsText").ShouldNotBeNull();

        guidancePanel.IsVisible.ShouldBeTrue();
        guideText.Text.ShouldNotBeNull();
        guideText.Text.ShouldContain("winget install ArtifexSoftware.GhostScript");
        guideText.Text.ShouldContain("scoop install ghostscript");

        byte[] psPayload = PrintPayloadSamples.CreatePostScriptStandard();
        await app.SendTcpPayloadAsync(psPayload, closeAfterSend: true, ct);

        PrintJobItemViewModel failedJob = await app.WaitForJobAsync(
            j => j.Protocol == DetectedProtocol.PostScript && j.Status == PrintJobStatus.Failed,
            ct);
        failedJob.ErrorCode.ShouldBe("GS_NOT_FOUND");
        (await app.Repository.ReadRawPayloadAsync(failedJob.Id, ct)).ShouldBe(psPayload);

        string fakeGsExe = app.TempDirectory.GetPath(Path.Combine("gs", "gswin64c.exe"));
        Directory.CreateDirectory(Path.GetDirectoryName(fakeGsExe)!);
        await File.WriteAllBytesAsync(fakeGsExe, [0x4D, 0x5A], ct);

        app.FileDialogService.EnqueueExecutablePath(fakeGsExe);
        Button selectGsButton = statusBar.FindControl<Button>("SelectGhostscriptButton").ShouldNotBeNull();
        await ExecuteAsyncCommand(selectGsButton);

        guidancePanel.IsVisible.ShouldBeFalse();
        app.ProcessLauncher.ExpectGhostscriptPages(pageCount: 1);

        app.Window.FindControl<ListBox>("JobHistoryListBox").ShouldNotBeNull().SelectedItem = failedJob;
        Dispatcher.UIThread.RunJobs();
        ReRenderPanelView reRenderPanel = app.Window.FindControl<ReRenderPanelView>("ReRenderPanelControl").ShouldNotBeNull();
        await ExecuteAsyncCommand(reRenderPanel.FindControl<Button>("ReRenderButton").ShouldNotBeNull());

        PrintJobItemViewModel succeeded = await app.WaitForJobAsync(
            j => j.Id == failedJob.Id && j.Status == PrintJobStatus.Succeeded,
            ct);
        succeeded.PageCount.ShouldBe(1);

        await app.VerifyAndDisposeAsync();
    }

    [AvaloniaFact]
    public async Task SYS_007_PrinterRegistration_HandlesWppElevationCancelledSuccessAndUnregister()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var app = await VirtualPrinterAppFixture.CreateAsync(cancellationToken: ct);
        app.LabelaryServer.ExpectNoRequests();

        PrinterStatusBarView statusBar = app.Window.FindControl<PrinterStatusBarView>("PrinterStatusBarControl").ShouldNotBeNull();
        Button registerButton = statusBar.FindControl<Button>("RegisterPrinterButton").ShouldNotBeNull();
        Button unregisterButton = statusBar.FindControl<Button>("UnregisterPrinterButton").ShouldNotBeNull();
        TextBlock alertText = app.Window.FindControl<TextBlock>("AlertBannerText").ShouldNotBeNull();

        AssertRegisterButtonVisible(registerButton, unregisterButton);

        app.ProcessLauncher.ExpectUacElevation(
            new AdminTaskResult(false, "WPP_ENABLED", "Windows Protected Print Mode blocks V3 drivers.", PrinterRegistrationState.ProtectedPrintModeBlocked));
        await ExecuteAsyncCommand(registerButton);
        app.ViewModel.PrinterStatus.RegistrationState.ShouldBe(PrinterRegistrationState.ProtectedPrintModeBlocked);
        app.ViewModel.HasAlert.ShouldBeTrue();
        alertText.Text.ShouldNotBeBlank();
        AssertRegisterButtonVisible(registerButton, unregisterButton);

        app.ProcessLauncher.ExpectUacElevation(
            new AdminTaskResult(false, null, string.Empty, PrinterRegistrationState.Unknown),
            isElevationCancelled: true);
        await ExecuteAsyncCommand(registerButton);
        app.ViewModel.PrinterStatus.RegistrationState.ShouldBe(PrinterRegistrationState.ElevationCancelled);
        app.ViewModel.HasAlert.ShouldBeTrue();
        AssertRegisterButtonVisible(registerButton, unregisterButton);

        app.ProcessLauncher.ExpectUacElevation(
            new AdminTaskResult(true, null, "Registered", PrinterRegistrationState.Registered));
        await ExecuteAsyncCommand(registerButton);
        app.ViewModel.PrinterStatus.RegistrationState.ShouldBe(PrinterRegistrationState.Registered);
        AssertUnregisterButtonVisible(registerButton, unregisterButton);

        AssertAdminTaskArgs(app.ProcessLauncher.RecordedInvocations[^1].Request.Arguments, "register", includePortAndResult: true);

        app.ProcessLauncher.ExpectUacElevation(
            new AdminTaskResult(false, null, string.Empty, PrinterRegistrationState.Unknown),
            isElevationCancelled: true);
        await ExecuteAsyncCommand(unregisterButton);
        app.ViewModel.PrinterStatus.RegistrationState.ShouldBe(PrinterRegistrationState.ElevationCancelled);
        app.ViewModel.HasAlert.ShouldBeTrue();
        AssertUnregisterButtonVisible(registerButton, unregisterButton);

        app.ProcessLauncher.ExpectUacElevation(
            new AdminTaskResult(true, null, "Unregistered", PrinterRegistrationState.NotRegistered));
        await ExecuteAsyncCommand(unregisterButton);
        app.ViewModel.PrinterStatus.RegistrationState.ShouldBe(PrinterRegistrationState.NotRegistered);
        AssertRegisterButtonVisible(registerButton, unregisterButton);

        AssertAdminTaskArgs(app.ProcessLauncher.RecordedInvocations[^1].Request.Arguments, "unregister", includePortAndResult: false);

        await app.VerifyAndDisposeAsync();
    }

    private static void AssertRegisterButtonVisible(Button registerButton, Button unregisterButton)
    {
        registerButton.IsVisible.ShouldBeTrue();
        unregisterButton.IsVisible.ShouldBeFalse();
    }

    private static void AssertUnregisterButtonVisible(Button registerButton, Button unregisterButton)
    {
        registerButton.IsVisible.ShouldBeFalse();
        unregisterButton.IsVisible.ShouldBeTrue();
    }

    private static void AssertAdminTaskArgs(IReadOnlyList<string> args, string action, bool includePortAndResult)
    {
        args.ShouldContain(a => string.Equals(a, "--admin-task", StringComparison.Ordinal));
        args.ShouldContain(a => string.Equals(a, action, StringComparison.OrdinalIgnoreCase));
        if (includePortAndResult)
        {
            args.ShouldContain(a => string.Equals(a, "--printer", StringComparison.Ordinal));
            args.ShouldContain(a => string.Equals(a, "--port", StringComparison.Ordinal));
            args.ShouldContain(a => string.Equals(a, "--result-file", StringComparison.Ordinal));
        }
    }

    private static async Task ExecuteAsyncCommand(Button button)
    {
        button.IsVisible.ShouldBeTrue($"Expected button '{button.Name}' to be visible.");
        button.IsEffectivelyEnabled.ShouldBeTrue($"Expected button '{button.Name}' to be enabled.");
        IAsyncRelayCommand command = button.Command.ShouldBeAssignableTo<IAsyncRelayCommand>().ShouldNotBeNull();
        await command.ExecuteAsync(button.CommandParameter).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();
    }
}
