using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.UI.ComponentTests.Harness;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.UI.ComponentTests.Controls.ReRenderPanelViewTests;

public sealed class ReRenderLayoutTests
{
    [AvaloniaFact]
    public void ReRenderPanel_AtTight300pxWidth_SwitchesProtocolsAndValidationWithoutClippingOrOverlap()
    {
        var vm = new ReRenderPanelViewModel();
        var view = new ReRenderPanelView { DataContext = vm };
        var window = new Window { Width = 300, Height = 320, Content = view };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            AssertProtocolState(view, window, vm, DetectedProtocol.PostScript, "DpiTextBox");
            AssertProtocolState(view, window, vm, DetectedProtocol.Zpl, "ZplDpmmComboBox", "ZplWidthTextBox", "ZplHeightTextBox");
            AssertProtocolState(view, window, vm, DetectedProtocol.EscPos, "EscPosPaperWidthComboBox");
            AssertProtocolState(view, window, vm, DetectedProtocol.Cpcl, "CpclWidthTextBox");

            vm.LoadFromJob(CreateJob(DetectedProtocol.PostScript));
            vm.DpiText = "10";
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            Border headerBar = view.FindControl<Border>("ReRenderHeaderBar").ShouldNotBeNull();
            TextBox dpiBox = view.FindControl<TextBox>("DpiTextBox").ShouldNotBeNull();
            ComboBox encodingBox = view.FindControl<ComboBox>("ReRenderEncodingComboBox").ShouldNotBeNull();
            TextBlock validationError = view.FindControl<TextBlock>("ValidationErrorText").ShouldNotBeNull();
            Button reRenderButton = view.FindControl<Button>("ReRenderButton").ShouldNotBeNull();

            validationError.IsVisible.ShouldBeTrue();
            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(validationError, window);
            LayoutGeometryAssert.ControlsAreNotClipped(view, reRenderButton, dpiBox, encodingBox, validationError);
            LayoutGeometryAssert.ControlsDoNotOverlap(window, headerBar, dpiBox, encodingBox, validationError);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertProtocolState(
        ReRenderPanelView view,
        Window window,
        ReRenderPanelViewModel vm,
        DetectedProtocol protocol,
        params string[] visibleInputNames)
    {
        vm.LoadFromJob(CreateJob(protocol));
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        Border headerBar = view.FindControl<Border>("ReRenderHeaderBar").ShouldNotBeNull();
        TextBlock protocolBadge = view.FindControl<TextBlock>("ReRenderProtocolBadge").ShouldNotBeNull();
        Button reRenderButton = view.FindControl<Button>("ReRenderButton").ShouldNotBeNull();
        ComboBox encodingBox = view.FindControl<ComboBox>("ReRenderEncodingComboBox").ShouldNotBeNull();

        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(headerBar, window);
        LayoutGeometryAssert.ControlsAreNotClipped(headerBar, protocolBadge, reRenderButton);
        LayoutGeometryAssert.ControlsDoNotOverlap(window, protocolBadge, reRenderButton);

        List<Control> bodyControls = [encodingBox];
        foreach (string inputName in visibleInputNames)
        {
            Control input = view.FindControl<Control>(inputName).ShouldNotBeNull();
            bodyControls.Add(input);
        }

        LayoutGeometryAssert.ControlsAreNotClipped(view, [reRenderButton, .. bodyControls]);
        LayoutGeometryAssert.ControlsDoNotOverlap(window, [headerBar, .. bodyControls]);
    }

    private static PrintJob CreateJob(DetectedProtocol protocol)
    {
        return new PrintJob
        {
            Id = Guid.NewGuid(),
            SequenceNumber = 1,
            ReceivedAtUtc = DateTimeOffset.UtcNow,
            Protocol = protocol,
            Status = PrintJobStatus.Succeeded,
            RenderParameters = new RenderParameters
            {
                Dpi = 203,
                ZplWidthInches = 4.0,
                ZplHeightInches = 6.0,
                EscPosPaperWidthMm = 80,
                TextEncodingName = "GB18030",
                CpclWidthDotsOverride = 576,
            },
        };
    }
}
