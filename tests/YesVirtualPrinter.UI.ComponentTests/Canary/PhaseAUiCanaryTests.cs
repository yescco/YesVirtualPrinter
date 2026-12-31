using Avalonia.Headless.XUnit;
using Shouldly;
using YesVirtualPrinter.UI.Views;

namespace YesVirtualPrinter.UI.ComponentTests.Canary;

public sealed class PhaseAUiCanaryTests
{
    [AvaloniaFact]
    public void MainWindow_WhenShownHeadless_IsVisibleWithExpectedTitle()
    {
        var window = new MainWindow();
        window.Show();

        try
        {
            window.IsVisible.ShouldBeTrue();
            window.Title.ShouldBe("Yes 虚拟打印机");
        }
        finally
        {
            window.Close();
        }
    }
}
