using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.UI.ComponentTests.Controls.PrinterStatusBarViewTests;

public sealed class RegistrationAndGhostscriptGuideTests
{
    [AvaloniaFact]
    public async Task MOD_UI_004_GhostscriptGuidance_ShowsCommandsWhenMissingAndCollapsesWhenConfigured()
    {
        var vm = new PrinterStatusViewModel();
        var view = new PrinterStatusBarView { DataContext = vm };
        var window = new Window { Width = 1000, Height = 200, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            StackPanel guidancePanel = view.FindControl<StackPanel>("GhostscriptGuidancePanel").ShouldNotBeNull();
            TextBlock commandsText = view.FindControl<TextBlock>("GhostscriptInstallCommandsText").ShouldNotBeNull();
            Button selectGsButton = view.FindControl<Button>("SelectGhostscriptButton").ShouldNotBeNull();

            guidancePanel.IsVisible.ShouldBeTrue();
            commandsText.Text.ShouldNotBeNull();
            commandsText.Text.ShouldContain("winget install ArtifexSoftware.GhostScript");
            commandsText.Text.ShouldContain("scoop install ghostscript");

            IAsyncRelayCommand selectCommand = selectGsButton.Command.ShouldBeAssignableTo<IAsyncRelayCommand>().ShouldNotBeNull();
            await selectCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            vm.GhostscriptPath = @"C:\tools\gs\bin\gswin64c.exe";
            Dispatcher.UIThread.RunJobs();
            vm.IsGhostscriptAvailable.ShouldBeTrue();
            guidancePanel.IsVisible.ShouldBeFalse();
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MOD_UI_004_RegistrationStatesBusyGuardAndErrorBanner_ReflectInControls()
    {
        var vm = new PrinterStatusViewModel();
        var view = new PrinterStatusBarView { DataContext = vm };
        var window = new Window { Width = 1000, Height = 200, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            TextBlock regBadge = view.FindControl<TextBlock>("RegistrationStatusBadge").ShouldNotBeNull();
            Button toggleListenerButton = view.FindControl<Button>("ToggleListenerButton").ShouldNotBeNull();
            Button registerButton = view.FindControl<Button>("RegisterPrinterButton").ShouldNotBeNull();
            Button unregisterButton = view.FindControl<Button>("UnregisterPrinterButton").ShouldNotBeNull();
            IAsyncRelayCommand registerCmd = registerButton.Command.ShouldBeAssignableTo<IAsyncRelayCommand>().ShouldNotBeNull();
            IAsyncRelayCommand unregisterCmd = unregisterButton.Command.ShouldBeAssignableTo<IAsyncRelayCommand>().ShouldNotBeNull();

            toggleListenerButton.Content.ShouldBe("启动监听");
            vm.IsListening = true;
            Dispatcher.UIThread.RunJobs();
            toggleListenerButton.Content.ShouldBe("停止监听");

            // Unknown -> shows Register only
            AssertPrinterButtonExclusivity(registerButton, unregisterButton, registerCmd, unregisterCmd, expectRegistered: false);

            AssertRegistrationStateTransitions(vm, regBadge, registerButton, unregisterButton, registerCmd, unregisterCmd);

            vm.ListenerErrorBanner = "Port 9100 is already in use";
            Dispatcher.UIThread.RunJobs();
            TextBlock errorBanner = view.GetVisualDescendants()
                .OfType<TextBlock>()
                .Single(tb => string.Equals(tb.Text, "Port 9100 is already in use", StringComparison.Ordinal));
            errorBanner.IsVisible.ShouldBeTrue();

            vm.IsBusy = true;
            Dispatcher.UIThread.RunJobs();
            registerButton.IsEnabled.ShouldBeFalse();
            unregisterButton.IsEnabled.ShouldBeFalse();
            registerCmd.CanExecute(null).ShouldBeFalse();
            unregisterCmd.CanExecute(null).ShouldBeFalse();

            vm.IsBusy = false;
            Dispatcher.UIThread.RunJobs();
            AssertPrinterButtonExclusivity(registerButton, unregisterButton, registerCmd, unregisterCmd, expectRegistered: true);
            await unregisterCmd.ExecuteAsync(null);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertRegistrationStateTransitions(
        PrinterStatusViewModel vm,
        TextBlock regBadge,
        Button registerButton,
        Button unregisterButton,
        IAsyncRelayCommand registerCmd,
        IAsyncRelayCommand unregisterCmd)
    {
        // NotRegistered -> shows Register only
        vm.RegistrationState = PrinterRegistrationState.NotRegistered;
        Dispatcher.UIThread.RunJobs();
        AssertPrinterButtonExclusivity(registerButton, unregisterButton, registerCmd, unregisterCmd, expectRegistered: false);

        // ProtectedPrintModeBlocked -> shows Register only
        vm.RegistrationState = PrinterRegistrationState.ProtectedPrintModeBlocked;
        Dispatcher.UIThread.RunJobs();
        regBadge.Text.ShouldNotBeNull();
        string.Equals(regBadge.Text, "打印机：状态未知", StringComparison.Ordinal).ShouldBeFalse();
        regBadge.Text.ShouldContain("WPP");
        AssertPrinterButtonExclusivity(registerButton, unregisterButton, registerCmd, unregisterCmd, expectRegistered: false);

        // NotRegistered -> ElevationCancelled preserves Register only
        vm.RegistrationState = PrinterRegistrationState.ElevationCancelled;
        Dispatcher.UIThread.RunJobs();
        AssertPrinterButtonExclusivity(registerButton, unregisterButton, registerCmd, unregisterCmd, expectRegistered: false);

        // NotRegistered -> Error preserves Register only and shows register failure text
        vm.RegistrationState = PrinterRegistrationState.Error;
        Dispatcher.UIThread.RunJobs();
        regBadge.Text.ShouldBe("打印机注册失败");
        AssertPrinterButtonExclusivity(registerButton, unregisterButton, registerCmd, unregisterCmd, expectRegistered: false);

        // Registered -> shows Unregister only
        vm.RegistrationState = PrinterRegistrationState.Registered;
        Dispatcher.UIThread.RunJobs();
        AssertPrinterButtonExclusivity(registerButton, unregisterButton, registerCmd, unregisterCmd, expectRegistered: true);

        // Registered -> ElevationCancelled preserves Unregister only
        vm.RegistrationState = PrinterRegistrationState.ElevationCancelled;
        Dispatcher.UIThread.RunJobs();
        AssertPrinterButtonExclusivity(registerButton, unregisterButton, registerCmd, unregisterCmd, expectRegistered: true);

        // Registered -> Error preserves Unregister only and shows unregister failure text
        vm.RegistrationState = PrinterRegistrationState.Error;
        Dispatcher.UIThread.RunJobs();
        regBadge.Text.ShouldBe("打印机注销失败");
        AssertPrinterButtonExclusivity(registerButton, unregisterButton, registerCmd, unregisterCmd, expectRegistered: true);
    }

    [AvaloniaFact]
    public async Task MOD_UI_004_PortValidation_BlocksInvalidPortsAndExecutesValidPortCommand()
    {
        var vm = new PrinterStatusViewModel();
        int toggleCalls = 0;
        vm.ToggleListenerRequested += () =>
        {
            toggleCalls++;
            return Task.CompletedTask;
        };

        var view = new PrinterStatusBarView { DataContext = vm };
        var window = new Window { Width = 1000, Height = 200, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            view.FindControl<Button>("ApplyPortButton").ShouldBeNull();
            TextBox portBox = view.FindControl<TextBox>("PortInputTextBox").ShouldNotBeNull();
            Button toggleButton = view.FindControl<Button>("ToggleListenerButton").ShouldNotBeNull();
            IAsyncRelayCommand toggleCmd = toggleButton.Command.ShouldBeAssignableTo<IAsyncRelayCommand>().ShouldNotBeNull();

            foreach (string invalidPort in new[] { "0", "70000", "", "abc" })
            {
                portBox.Text = invalidPort;
                Dispatcher.UIThread.RunJobs();
                toggleCmd.CanExecute(null).ShouldBeFalse($"Expected invalid port '{invalidPort}' to disable start listener.");
            }

            // While listening, invalid port text must not disable stopping the listener.
            vm.IsListening = true;
            Dispatcher.UIThread.RunJobs();
            toggleCmd.CanExecute(null).ShouldBeTrue();

            // Flipping back to stopped while invalid port text remains must disable starting again.
            vm.IsListening = false;
            Dispatcher.UIThread.RunJobs();
            toggleCmd.CanExecute(null).ShouldBeFalse();

            portBox.Text = "19100";
            Dispatcher.UIThread.RunJobs();
            toggleCmd.CanExecute(null).ShouldBeTrue();
            await toggleCmd.ExecuteAsync(null);
            toggleCalls.ShouldBe(1);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertPrinterButtonExclusivity(
        Button registerButton,
        Button unregisterButton,
        IAsyncRelayCommand registerCmd,
        IAsyncRelayCommand unregisterCmd,
        bool expectRegistered)
    {
        registerButton.IsVisible.ShouldBe(!expectRegistered);
        unregisterButton.IsVisible.ShouldBe(expectRegistered);
        registerCmd.CanExecute(null).ShouldBe(!expectRegistered);
        unregisterCmd.CanExecute(null).ShouldBe(expectRegistered);
    }
}
