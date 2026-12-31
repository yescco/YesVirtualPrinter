using System.Globalization;
using System.Net;
using System.Net.Sockets;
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

namespace YesVirtualPrinter.IntegrationTests.Resilience;

public sealed class PortLifecycleTests
{
    [AvaloniaFact]
    public async Task SYS_012_PortConflict_KeepsAppAliveAndRebindsViaStartListenerAndReleasesOnDispose()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var blocker = new TcpListener(IPAddress.Loopback, 0);
        blocker.Start();
        int occupiedPort = ((IPEndPoint)blocker.LocalEndpoint).Port;

        await using var app = await VirtualPrinterAppFixture.CreateAsync(
            settingsOverride: s => s with { ListenPort = occupiedPort },
            cancellationToken: ct);
        app.LabelaryServer.ExpectNoRequests();

        app.Listener.IsListening.ShouldBeFalse();
        app.ViewModel.HasAlert.ShouldBeTrue();
        app.ViewModel.PrinterStatus.ListenerErrorBanner.ShouldNotBeBlank();

        PrinterStatusBarView statusBar = app.Window.FindControl<PrinterStatusBarView>("PrinterStatusBarControl").ShouldNotBeNull();
        statusBar.FindControl<Button>("ApplyPortButton").ShouldBeNull();
        TextBox portBox = statusBar.FindControl<TextBox>("PortInputTextBox").ShouldNotBeNull();
        Button toggleButton = statusBar.FindControl<Button>("ToggleListenerButton").ShouldNotBeNull();
        toggleButton.Content.ShouldBe("启动监听");

        int freePort = AllocateFreeLoopbackPort();
        portBox.Text = freePort.ToString(CultureInfo.InvariantCulture);
        Dispatcher.UIThread.RunJobs();
        await ExecuteToggleListenerAsync(toggleButton);

        app.Listener.IsListening.ShouldBeTrue();
        app.Listener.BoundPort.ShouldBe(freePort);
        toggleButton.Content.ShouldBe("停止监听");
        (await app.SettingsStore.LoadAsync(ct)).ListenPort.ShouldBe(freePort);

        await app.VerifyAndDisposeAsync();

        using var verifyReleased = new TcpListener(IPAddress.Loopback, freePort);
        verifyReleased.Start();
        verifyReleased.Stop();
    }

    [AvaloniaFact]
    public async Task SYS_013_EditPortThenRestartListener_RefusesOldPortAcceptsOnNewPortAndPersistsSetting()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var app = await VirtualPrinterAppFixture.CreateAsync(cancellationToken: ct);
        app.LabelaryServer.ExpectNoRequests();

        int oldPort = app.Listener.BoundPort;
        oldPort.ShouldBeGreaterThan(0);

        int newPort = AllocateFreeLoopbackPort();
        newPort.ShouldNotBe(oldPort);

        PrinterStatusBarView statusBar = app.Window.FindControl<PrinterStatusBarView>("PrinterStatusBarControl").ShouldNotBeNull();
        statusBar.FindControl<Button>("ApplyPortButton").ShouldBeNull();
        TextBox portBox = statusBar.FindControl<TextBox>("PortInputTextBox").ShouldNotBeNull();
        Button toggleButton = statusBar.FindControl<Button>("ToggleListenerButton").ShouldNotBeNull();

        portBox.Text = newPort.ToString(CultureInfo.InvariantCulture);
        Dispatcher.UIThread.RunJobs();
        app.ViewModel.PrinterStatus.ListenerAddressFooterText.ShouldBe(
            string.Create(CultureInfo.InvariantCulture, $"监听地址：127.0.0.1:{oldPort}"));

        await ExecuteToggleListenerAsync(toggleButton);
        app.Listener.IsListening.ShouldBeFalse();
        app.ViewModel.PrinterStatus.PortInputText.ShouldBe(newPort.ToString(CultureInfo.InvariantCulture));
        toggleButton.Content.ShouldBe("启动监听");

        await ExecuteToggleListenerAsync(toggleButton);
        app.Listener.IsListening.ShouldBeTrue();
        app.Listener.BoundPort.ShouldBe(newPort);
        toggleButton.Content.ShouldBe("停止监听");

        using var staleClient = new TcpClient();
        await Should.ThrowAsync<SocketException>(() => staleClient.ConnectAsync(IPAddress.Loopback, oldPort, ct).AsTask());

        byte[] payload = PrintPayloadSamples.CreateEscPosStandard();
        await app.SendTcpPayloadAsync(payload, closeAfterSend: true, ct);

        PrintJobItemViewModel job = await app.WaitForJobAsync(
            j => j.Protocol == DetectedProtocol.EscPos && j.Status == PrintJobStatus.Succeeded,
            ct);
        job.PageCount.ShouldBeGreaterThan(0);
        (await app.SettingsStore.LoadAsync(ct)).ListenPort.ShouldBe(newPort);

        await app.VerifyAndDisposeAsync();
    }

    [AvaloniaFact]
    public async Task SYS_013_StopThenEditPortThenStart_BindsAndPersistsNewPort()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var app = await VirtualPrinterAppFixture.CreateAsync(cancellationToken: ct);
        app.LabelaryServer.ExpectNoRequests();

        int oldPort = app.Listener.BoundPort;
        oldPort.ShouldBeGreaterThan(0);

        int newPort = AllocateFreeLoopbackPort();
        newPort.ShouldNotBe(oldPort);

        PrinterStatusBarView statusBar = app.Window.FindControl<PrinterStatusBarView>("PrinterStatusBarControl").ShouldNotBeNull();
        TextBox portBox = statusBar.FindControl<TextBox>("PortInputTextBox").ShouldNotBeNull();
        Button toggleButton = statusBar.FindControl<Button>("ToggleListenerButton").ShouldNotBeNull();

        await ExecuteToggleListenerAsync(toggleButton);
        app.Listener.IsListening.ShouldBeFalse();
        app.ViewModel.PrinterStatus.ListenerAddressFooterText.ShouldBe("监听地址：已停止");

        portBox.Text = newPort.ToString(CultureInfo.InvariantCulture);
        Dispatcher.UIThread.RunJobs();

        await ExecuteToggleListenerAsync(toggleButton);
        app.Listener.IsListening.ShouldBeTrue();
        app.Listener.BoundPort.ShouldBe(newPort);
        app.ViewModel.PrinterStatus.ListenerAddressFooterText.ShouldBe(
            string.Create(CultureInfo.InvariantCulture, $"监听地址：127.0.0.1:{newPort}"));

        using var staleClient = new TcpClient();
        await Should.ThrowAsync<SocketException>(() => staleClient.ConnectAsync(IPAddress.Loopback, oldPort, ct).AsTask());

        (await app.SettingsStore.LoadAsync(ct)).ListenPort.ShouldBe(newPort);

        await app.VerifyAndDisposeAsync();
    }

    private static async Task ExecuteToggleListenerAsync(Button toggleButton)
    {
        toggleButton.IsVisible.ShouldBeTrue();
        toggleButton.IsEffectivelyEnabled.ShouldBeTrue();
        IAsyncRelayCommand toggleCmd = toggleButton.Command.ShouldBeAssignableTo<IAsyncRelayCommand>().ShouldNotBeNull();
        await toggleCmd.ExecuteAsync(null).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();
    }

    private static int AllocateFreeLoopbackPort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }
}
