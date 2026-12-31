using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.UI.ComponentTests.Harness;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.UI.ComponentTests.Controls.PrinterStatusBarViewTests;

public sealed class StatusBarLayoutTests
{
    [AvaloniaFact]
    public void PrinterStatusBar_At1280Width_KeepsPrimaryCommandStripOnSingleCompactRow()
    {
        var vm = new PrinterStatusViewModel
        {
            IsListening = true,
            BoundPort = 9100,
            PortInputText = "9100",
            RegistrationState = PrinterRegistrationState.Registered,
            GhostscriptPath = @"C:\tools\gs\bin\gswin64c.exe",
        };

        var view = new PrinterStatusBarView { DataContext = vm };
        var window = new Window { Width = 1280, Height = 200, Content = view };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Border primaryToolbar = view.FindControl<Border>("PrimaryStatusToolbar").ShouldNotBeNull();
            TextBlock listenerBadge = view.FindControl<TextBlock>("ListenerStatusBadge").ShouldNotBeNull();
            TextBox portInput = view.FindControl<TextBox>("PortInputTextBox").ShouldNotBeNull();
            view.FindControl<Button>("ApplyPortButton").ShouldBeNull();
            Button toggleListener = view.FindControl<Button>("ToggleListenerButton").ShouldNotBeNull();
            TextBlock regBadge = view.FindControl<TextBlock>("RegistrationStatusBadge").ShouldNotBeNull();
            Button registerPrinter = view.FindControl<Button>("RegisterPrinterButton").ShouldNotBeNull();
            Button unregisterPrinter = view.FindControl<Button>("UnregisterPrinterButton").ShouldNotBeNull();

            registerPrinter.IsVisible.ShouldBeFalse();
            unregisterPrinter.IsVisible.ShouldBeTrue();
            AssertSingleRowToolbarGeometry(window, primaryToolbar, listenerBadge, portInput, toggleListener, regBadge, unregisterPrinter);

            vm.RegistrationState = PrinterRegistrationState.NotRegistered;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            registerPrinter.IsVisible.ShouldBeTrue();
            unregisterPrinter.IsVisible.ShouldBeFalse();
            AssertSingleRowToolbarGeometry(window, primaryToolbar, listenerBadge, portInput, toggleListener, regBadge, registerPrinter);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertSingleRowToolbarGeometry(
        Window window,
        Border primaryToolbar,
        TextBlock listenerBadge,
        TextBox portInput,
        Button toggleListener,
        TextBlock regBadge,
        Button activePrinterButton)
    {
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(primaryToolbar, window);
        primaryToolbar.Bounds.Height.ShouldBeLessThanOrEqualTo(44);

        LayoutGeometryAssert.ControlsAreNotClipped(
            primaryToolbar,
            listenerBadge,
            portInput,
            toggleListener,
            regBadge,
            activePrinterButton);

        LayoutGeometryAssert.ControlsDoNotOverlap(
            window,
            listenerBadge,
            portInput,
            toggleListener,
            regBadge,
            activePrinterButton);
    }

    [AvaloniaFact]
    public void PrinterStatusBar_At1000WidthWithErrorAndMissingGhostscript_WrapsWithoutClippingOrOverlap()
    {
        var vm = new PrinterStatusViewModel
        {
            IsListening = false,
            BoundPort = 0,
            PortInputText = "9100",
            ListenerErrorBanner = "Port 9100 is already in use by another process.",
            RegistrationState = PrinterRegistrationState.NotRegistered,
            GhostscriptPath = null,
        };

        var view = new PrinterStatusBarView { DataContext = vm };
        var window = new Window { Width = 1000, Height = 260, Content = view };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Border primaryToolbar = view.FindControl<Border>("PrimaryStatusToolbar").ShouldNotBeNull();
            TextBlock errorBanner = view.GetVisualDescendants()
                .OfType<TextBlock>()
                .Single(tb => string.Equals(tb.Text, vm.ListenerErrorBanner, StringComparison.Ordinal));
            StackPanel guidancePanel = view.FindControl<StackPanel>("GhostscriptGuidancePanel").ShouldNotBeNull();
            TextBlock commandsText = view.FindControl<TextBlock>("GhostscriptInstallCommandsText").ShouldNotBeNull();
            Button selectGsButton = view.FindControl<Button>("SelectGhostscriptButton").ShouldNotBeNull();

            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(primaryToolbar, window);
            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(errorBanner, window);
            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(guidancePanel, window);
            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(commandsText, window);
            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(selectGsButton, window);

            LayoutGeometryAssert.ControlsAreNotClipped(guidancePanel, commandsText, selectGsButton);
            LayoutGeometryAssert.ControlsDoNotOverlap(window, primaryToolbar, errorBanner, guidancePanel);
            LayoutGeometryAssert.ControlsDoNotOverlap(window, commandsText, selectGsButton);
        }
        finally
        {
            window.Close();
        }
    }
}
