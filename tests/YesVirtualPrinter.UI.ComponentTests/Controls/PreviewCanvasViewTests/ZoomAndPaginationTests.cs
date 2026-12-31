using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Shouldly;
using SkiaSharp;
using Xunit;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.UI.ComponentTests.Controls.PreviewCanvasViewTests;

public sealed class ZoomAndPaginationTests
{
    [AvaloniaFact]
    public async Task MOD_UI_001_Pagination_PrevAndNextButtons_UpdatePageIndicatorBitmapAndBoundaryStates()
    {
        using var tempDir = new TempDirectoryScope("ui-preview-pages");
        CancellationToken ct = TestContext.Current.CancellationToken;
        string[] pages =
        [
            await CreatePngFileAsync(tempDir.GetPath("page_1.png"), 10, 10, ct),
            await CreatePngFileAsync(tempDir.GetPath("page_2.png"), 20, 20, ct),
            await CreatePngFileAsync(tempDir.GetPath("page_3.png"), 30, 30, ct),
        ];

        var vm = new PreviewCanvasViewModel();
        var view = new PreviewCanvasView { DataContext = vm };
        var window = new Window { Width = 800, Height = 600, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Button prevButton = view.FindControl<Button>("PrevPageButton").ShouldNotBeNull();
            Button nextButton = view.FindControl<Button>("NextPageButton").ShouldNotBeNull();
            TextBlock pageText = view.FindControl<TextBlock>("PageIndicatorText").ShouldNotBeNull();
            Image previewImage = view.FindControl<Image>("PreviewImage").ShouldNotBeNull();

            vm.LoadPages(pages);
            Dispatcher.UIThread.RunJobs();

            previewImage.Source.ShouldNotBeNull();
            AssertPageState(pageText, prevButton, nextButton, vm, "1 / 3", false, true, 10);

            ExecuteButtonCommand(nextButton);
            AssertPageState(pageText, prevButton, nextButton, vm, "2 / 3", true, true, 20);

            ExecuteButtonCommand(nextButton);
            AssertPageState(pageText, prevButton, nextButton, vm, "3 / 3", true, false, 30);

            ExecuteButtonCommand(prevButton);
            AssertPageState(pageText, prevButton, nextButton, vm, "2 / 3", true, true, 20);

            vm.Clear();
            Dispatcher.UIThread.RunJobs();
            pageText.Text.ShouldBe("0 / 0");
            prevButton.IsEnabled.ShouldBeFalse();
            nextButton.IsEnabled.ShouldBeFalse();
            vm.CurrentPageBitmap.ShouldBeNull();
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MOD_UI_001_Zoom_ZoomInOutAndFitButtons_ClampBetween10And800Percent()
    {
        using var tempDir = new TempDirectoryScope("ui-preview-zoom");
        string pagePath = await CreatePngFileAsync(tempDir.GetPath("page_1.png"), 40, 40, TestContext.Current.CancellationToken);

        var vm = new PreviewCanvasViewModel();
        var view = new PreviewCanvasView { DataContext = vm };
        var window = new Window { Width = 800, Height = 600, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Button zoomInButton = view.FindControl<Button>("ZoomInButton").ShouldNotBeNull();
            Button zoomOutButton = view.FindControl<Button>("ZoomOutButton").ShouldNotBeNull();
            Button fitButton = view.FindControl<Button>("FitWindowButton").ShouldNotBeNull();
            TextBlock zoomText = view.FindControl<TextBlock>("ZoomIndicatorText").ShouldNotBeNull();

            vm.LoadPages([pagePath]);
            Dispatcher.UIThread.RunJobs();

            zoomText.Text.ShouldBe("100%");
            vm.ZoomPercent.ShouldBe(100);
            vm.IsFitToWindow.ShouldBeTrue();

            for (int i = 0; i < 32; i++)
            {
                ExecuteButtonCommand(zoomInButton);
            }

            vm.ZoomPercent.ShouldBe(800);
            zoomText.Text.ShouldBe("800%");
            vm.IsFitToWindow.ShouldBeFalse();

            for (int i = 0; i < 40; i++)
            {
                ExecuteButtonCommand(zoomOutButton);
            }

            vm.ZoomPercent.ShouldBe(10);
            zoomText.Text.ShouldBe("10%");

            ExecuteButtonCommand(fitButton);
            vm.IsFitToWindow.ShouldBeTrue();
            vm.ZoomPercent.ShouldBe(100);
            zoomText.Text.ShouldBe("100%");

            ExecuteButtonCommand(fitButton);
            vm.IsFitToWindow.ShouldBeTrue();
            vm.ZoomPercent.ShouldBe(100);
            vm.Clear();
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertPageState(
        TextBlock pageText,
        Button prevButton,
        Button nextButton,
        PreviewCanvasViewModel vm,
        string expectedText,
        bool expectedPrevEnabled,
        bool expectedNextEnabled,
        int expectedWidth)
    {
        pageText.Text.ShouldBe(expectedText);
        prevButton.IsEnabled.ShouldBe(expectedPrevEnabled);
        nextButton.IsEnabled.ShouldBe(expectedNextEnabled);
        vm.CurrentPageBitmap.ShouldNotBeNull();
        vm.CurrentPageBitmap.PixelSize.Width.ShouldBe(expectedWidth);
    }

    private static void ExecuteButtonCommand(Button button)
    {
        button.IsEffectivelyEnabled.ShouldBeTrue($"Expected button '{button.Name}' to be enabled.");
        button.Command.ShouldNotBeNull($"Expected button '{button.Name}' Command to be bound.");
        button.Command.CanExecute(button.CommandParameter).ShouldBeTrue();
        button.Command.Execute(button.CommandParameter);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task<string> CreatePngFileAsync(string path, int width, int height, CancellationToken ct)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var paint = new SKPaint { Color = SKColors.Black };
        canvas.DrawRect(1, 1, width - 2, height - 2, paint);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        await File.WriteAllBytesAsync(path, data.ToArray(), ct).ConfigureAwait(false);
        return path;
    }
}
