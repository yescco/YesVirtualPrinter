using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.UI.ComponentTests.Controls.ReRenderPanelViewTests;

public sealed class ProtocolFormAndValidationTests
{
    [AvaloniaFact]
    public void MOD_UI_003_LoadFromJob_SwitchesVisibleOptionsPanelPerProtocol()
    {
        var vm = new ReRenderPanelViewModel();
        var view = new ReRenderPanelView { DataContext = vm };
        var window = new Window { Width = 600, Height = 600, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            StackPanel zplPanel = view.FindControl<StackPanel>("ZplOptionsPanel").ShouldNotBeNull();
            StackPanel escPosPanel = view.FindControl<StackPanel>("EscPosOptionsPanel").ShouldNotBeNull();
            StackPanel cpclPanel = view.FindControl<StackPanel>("CpclOptionsPanel").ShouldNotBeNull();
            StackPanel psPanel = view.FindControl<StackPanel>("PostScriptOptionsPanel").ShouldNotBeNull();

            vm.LoadFromJob(CreateJob(DetectedProtocol.Zpl));
            Dispatcher.UIThread.RunJobs();
            AssertPanelVisibility(zplPanel, escPosPanel, cpclPanel, psPanel, zpl: true, escPos: false, cpcl: false, ps: false);

            vm.LoadFromJob(CreateJob(DetectedProtocol.EscPos));
            Dispatcher.UIThread.RunJobs();
            AssertPanelVisibility(zplPanel, escPosPanel, cpclPanel, psPanel, zpl: false, escPos: true, cpcl: false, ps: false);

            vm.LoadFromJob(CreateJob(DetectedProtocol.Cpcl));
            Dispatcher.UIThread.RunJobs();
            AssertPanelVisibility(zplPanel, escPosPanel, cpclPanel, psPanel, zpl: false, escPos: false, cpcl: true, ps: false);

            vm.LoadFromJob(CreateJob(DetectedProtocol.PostScript));
            Dispatcher.UIThread.RunJobs();
            AssertPanelVisibility(zplPanel, escPosPanel, cpclPanel, psPanel, zpl: false, escPos: false, cpcl: false, ps: true);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MOD_UI_003_ZplForm_ValidSubmitAndInvalidDimensionValidation()
    {
        var vm = new ReRenderPanelViewModel();
        var view = new ReRenderPanelView { DataContext = vm };
        var window = new Window { Width = 600, Height = 600, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            List<RenderParameters> submitted = [];
            vm.ReRenderRequested += parameters =>
            {
                submitted.Add(parameters);
                return Task.CompletedTask;
            };

            ComboBox dpmmCombo = view.FindControl<ComboBox>("ZplDpmmComboBox").ShouldNotBeNull();
            TextBox widthBox = view.FindControl<TextBox>("ZplWidthTextBox").ShouldNotBeNull();
            TextBox heightBox = view.FindControl<TextBox>("ZplHeightTextBox").ShouldNotBeNull();
            TextBlock errorText = view.FindControl<TextBlock>("ValidationErrorText").ShouldNotBeNull();
            Button reRenderButton = view.FindControl<Button>("ReRenderButton").ShouldNotBeNull();

            vm.LoadFromJob(CreateJob(DetectedProtocol.Zpl));
            Dispatcher.UIThread.RunJobs();

            dpmmCombo.SelectedItem = 12;
            widthBox.Text = "3.50";
            heightBox.Text = "5.00";
            Dispatcher.UIThread.RunJobs();

            errorText.IsVisible.ShouldBeFalse();
            string.IsNullOrEmpty(vm.ValidationError).ShouldBeTrue();
            reRenderButton.IsEnabled.ShouldBeTrue();

            IAsyncRelayCommand command = reRenderButton.Command.ShouldBeAssignableTo<IAsyncRelayCommand>().ShouldNotBeNull();
            command.CanExecute(null).ShouldBeTrue();
            await command.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            submitted.Count.ShouldBe(1);
            submitted[0].Dpi.ShouldBe(300);
            submitted[0].ZplWidthInches.ShouldBe(3.5);
            submitted[0].ZplHeightInches.ShouldBe(5.0);

            widthBox.Text = "0";
            AssertValidationError(errorText, reRenderButton, command);

            widthBox.Text = "3.50";
            heightBox.Text = "99";
            AssertValidationError(errorText, reRenderButton, command);
            submitted.Count.ShouldBe(1);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MOD_UI_003_EscPosForm_UpdatesPaperWidthAndEncodingAndFiresReRenderRequested()
    {
        var vm = new ReRenderPanelViewModel();
        var view = new ReRenderPanelView { DataContext = vm };
        var window = new Window { Width = 600, Height = 600, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            List<RenderParameters> submitted = [];
            vm.ReRenderRequested += parameters =>
            {
                submitted.Add(parameters);
                return Task.CompletedTask;
            };

            ComboBox paperWidthCombo = view.FindControl<ComboBox>("EscPosPaperWidthComboBox").ShouldNotBeNull();
            ComboBox encodingCombo = view.FindControl<ComboBox>("ReRenderEncodingComboBox").ShouldNotBeNull();
            Button reRenderButton = view.FindControl<Button>("ReRenderButton").ShouldNotBeNull();

            vm.LoadFromJob(CreateJob(DetectedProtocol.EscPos));
            Dispatcher.UIThread.RunJobs();

            paperWidthCombo.SelectedItem = 58;
            encodingCombo.SelectedItem = "UTF-8";
            Dispatcher.UIThread.RunJobs();

            reRenderButton.IsEnabled.ShouldBeTrue();
            IAsyncRelayCommand command = reRenderButton.Command.ShouldBeAssignableTo<IAsyncRelayCommand>().ShouldNotBeNull();
            await command.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            submitted.Count.ShouldBe(1);
            submitted[0].EscPosPaperWidthMm.ShouldBe(58);
            submitted[0].TextEncodingName.ShouldBe("UTF-8");
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertValidationError(TextBlock errorText, Button reRenderButton, IAsyncRelayCommand command)
    {
        Dispatcher.UIThread.RunJobs();
        errorText.IsVisible.ShouldBeTrue();
        errorText.Text.ShouldNotBeBlank();
        reRenderButton.IsEnabled.ShouldBeFalse();
        command.CanExecute(null).ShouldBeFalse();
    }

    private static void AssertPanelVisibility(
        StackPanel zplPanel,
        StackPanel escPosPanel,
        StackPanel cpclPanel,
        StackPanel psPanel,
        bool zpl,
        bool escPos,
        bool cpcl,
        bool ps)
    {
        zplPanel.IsVisible.ShouldBe(zpl);
        escPosPanel.IsVisible.ShouldBe(escPos);
        cpclPanel.IsVisible.ShouldBe(cpcl);
        psPanel.IsVisible.ShouldBe(ps);
    }

    private static PrintJob CreateJob(DetectedProtocol protocol) => new()
    {
        Id = Guid.NewGuid(),
        SequenceNumber = 1,
        ReceivedAtUtc = TestTimeBaseline.DefaultUtcNow,
        Protocol = protocol,
        Status = PrintJobStatus.Succeeded,
        PayloadByteLength = 64,
        RenderParameters = new RenderParameters(),
    };
}
