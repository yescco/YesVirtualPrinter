using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Shouldly;
using Xunit;
using YesVirtualPrinter.UI.ComponentTests.Harness;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.UI.ComponentTests.Controls.RawPayloadInspectorViewTests;

public sealed class InspectorLayoutTests
{
    [AvaloniaFact]
    public void RawPayloadInspector_AtTight300pxWidth_FitsHeaderContentAndFooterWithoutClippingOrOverlap()
    {
        var vm = new RawPayloadViewModel();
        vm.LoadPayload(Guid.NewGuid(), "^XA^FO20,20^FDHello Workbench^FS^XZ"u8.ToArray());

        var view = new RawPayloadInspectorView { DataContext = vm };
        var window = new Window { Width = 300, Height = 300, Content = view };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            AssertInspectorGeometry(view, window);

            vm.IsTextMode = true;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            AssertInspectorGeometry(view, window);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertInspectorGeometry(RawPayloadInspectorView view, Window window)
    {
        Border headerBar = view.FindControl<Border>("InspectorHeaderBar").ShouldNotBeNull();
        RadioButton hexRadio = view.FindControl<RadioButton>("HexModeRadio").ShouldNotBeNull();
        RadioButton textRadio = view.FindControl<RadioButton>("TextModeRadio").ShouldNotBeNull();
        ComboBox encodingCombo = view.FindControl<ComboBox>("EncodingComboBox").ShouldNotBeNull();
        TextBox payloadBox = view.FindControl<TextBox>("PayloadContentTextBox").ShouldNotBeNull();
        Border actionFooter = view.FindControl<Border>("InspectorActionFooter").ShouldNotBeNull();
        Button replayButton = view.FindControl<Button>("ReplayButton").ShouldNotBeNull();
        Button exportPngButton = view.FindControl<Button>("ExportPngButton").ShouldNotBeNull();
        Button exportPrnButton = view.FindControl<Button>("ExportPrnButton").ShouldNotBeNull();

        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(headerBar, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(payloadBox, window);
        LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(actionFooter, window);
        LayoutGeometryAssert.ControlsDoNotOverlap(window, headerBar, payloadBox, actionFooter);

        LayoutGeometryAssert.ControlsAreNotClipped(headerBar, hexRadio, textRadio, encodingCombo);
        LayoutGeometryAssert.ControlsDoNotOverlap(window, hexRadio, textRadio, encodingCombo);

        LayoutGeometryAssert.ControlsAreNotClipped(actionFooter, replayButton, exportPngButton, exportPrnButton);
        LayoutGeometryAssert.ControlsDoNotOverlap(window, replayButton, exportPngButton, exportPrnButton);
    }
}
