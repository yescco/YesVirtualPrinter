using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Shouldly;
using Xunit;
using YesVirtualPrinter.TestSupport.TestData;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.UI.ComponentTests.Controls.RawPayloadInspectorViewTests;

public sealed class HexTextAndReplayTests
{
    [AvaloniaFact]
    public void MOD_UI_002_HexAndTextMode_FormatsHexDumpAndDecodesGb18030VsUtf8()
    {
        byte[] payload = PrintPayloadSamples.CreateEscPosGb18030CenteredScaled();
        Guid jobId = Guid.NewGuid();

        var vm = new RawPayloadViewModel();
        var view = new RawPayloadInspectorView { DataContext = vm };
        var window = new Window { Width = 800, Height = 600, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            RadioButton hexRadio = view.FindControl<RadioButton>("HexModeRadio").ShouldNotBeNull();
            RadioButton textRadio = view.FindControl<RadioButton>("TextModeRadio").ShouldNotBeNull();
            ComboBox encodingCombo = view.FindControl<ComboBox>("EncodingComboBox").ShouldNotBeNull();
            TextBox contentBox = view.FindControl<TextBox>("PayloadContentTextBox").ShouldNotBeNull();

            vm.LoadPayload(jobId, payload);
            Dispatcher.UIThread.RunJobs();

            hexRadio.IsChecked.ShouldBe(true);
            contentBox.Text.ShouldNotBeNull();
            contentBox.Text.ShouldContain("0000");
            contentBox.Text.ShouldContain("1B 40");

            textRadio.IsChecked = true;
            Dispatcher.UIThread.RunJobs();

            encodingCombo.IsEnabled.ShouldBeTrue();
            (encodingCombo.SelectedItem as string).ShouldBe("GB18030");
            contentBox.Text.ShouldNotBeNull();
            contentBox.Text.ShouldContain("测试小票");

            encodingCombo.SelectedItem = "UTF-8";
            Dispatcher.UIThread.RunJobs();

            contentBox.Text.ShouldNotBeNull();
            contentBox.Text.ShouldNotContain("测试小票");

            encodingCombo.SelectedItem = "GB18030";
            Dispatcher.UIThread.RunJobs();
            contentBox.Text.ShouldContain("测试小票");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MOD_UI_002_ActionButtons_InvokeReplayAndExportCallbacksWithActiveJobId()
    {
        byte[] payload = PrintPayloadSamples.CreateEscPosGb18030CenteredScaled();
        Guid jobId = Guid.NewGuid();

        var vm = new RawPayloadViewModel();
        var view = new RawPayloadInspectorView { DataContext = vm };
        var window = new Window { Width = 800, Height = 600, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            List<Guid> replayedIds = [];
            List<Guid> exportedPngIds = [];
            List<Guid> exportedPrnIds = [];

            vm.ReplayRequested += id =>
            {
                replayedIds.Add(id);
                return Task.CompletedTask;
            };
            vm.ExportPngRequested += id =>
            {
                exportedPngIds.Add(id);
                return Task.CompletedTask;
            };
            vm.ExportPrnRequested += id =>
            {
                exportedPrnIds.Add(id);
                return Task.CompletedTask;
            };

            Button replayButton = view.FindControl<Button>("ReplayButton").ShouldNotBeNull();
            Button exportPngButton = view.FindControl<Button>("ExportPngButton").ShouldNotBeNull();
            Button exportPrnButton = view.FindControl<Button>("ExportPrnButton").ShouldNotBeNull();

            replayButton.IsEnabled.ShouldBeFalse();
            exportPngButton.IsEnabled.ShouldBeFalse();
            exportPrnButton.IsEnabled.ShouldBeFalse();

            vm.LoadPayload(jobId, payload);
            Dispatcher.UIThread.RunJobs();

            await ExecuteAsyncButtonCommandAsync(replayButton);
            Dispatcher.UIThread.RunJobs();
            await ExecuteAsyncButtonCommandAsync(exportPngButton);
            Dispatcher.UIThread.RunJobs();
            await ExecuteAsyncButtonCommandAsync(exportPrnButton);
            Dispatcher.UIThread.RunJobs();

            replayedIds.ShouldBe([jobId]);
            exportedPngIds.ShouldBe([jobId]);
            exportedPrnIds.ShouldBe([jobId]);
        }
        finally
        {
            window.Close();
        }
    }

    private static Task ExecuteAsyncButtonCommandAsync(Button button)
    {
        button.IsEffectivelyEnabled.ShouldBeTrue($"Expected button '{button.Name}' to be enabled.");
        IAsyncRelayCommand command = button.Command.ShouldBeAssignableTo<IAsyncRelayCommand>().ShouldNotBeNull();
        command.CanExecute(button.CommandParameter).ShouldBeTrue();
        return command.ExecuteAsync(button.CommandParameter);
    }
}
