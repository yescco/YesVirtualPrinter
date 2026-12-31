using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Shouldly;
using SkiaSharp;
using Xunit;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.UI.ComponentTests.Harness;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.UI.ComponentTests.Controls.PreviewCanvasViewTests;

public sealed class PreviewLayoutTests
{
    [AvaloniaFact]
    public async Task PreviewCanvas_AtTightCenterPaneSize_ShowsEmptyStateThenPaperCardWithoutClippingOrOverlap()
    {
        using var tempDir = new TempDirectoryScope("ui-preview-layout");
        CancellationToken ct = TestContext.Current.CancellationToken;
        string samplePagePath = await CreatePngFileAsync(tempDir.GetPath("page_1.png"), 120, 160, ct).ConfigureAwait(true);

        using var vm = new PreviewCanvasViewModel();
        var view = new PreviewCanvasView { DataContext = vm };
        var window = new Window { Width = 480, Height = 500, Content = view };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Border viewportWell = view.FindControl<Border>("PreviewViewportWell").ShouldNotBeNull();
            TextBlock emptyStateText = view.FindControl<TextBlock>("PreviewEmptyStateText").ShouldNotBeNull();
            Border paperCard = view.FindControl<Border>("PreviewPaperCard").ShouldNotBeNull();
            Image previewImage = view.FindControl<Image>("PreviewImage").ShouldNotBeNull();

            emptyStateText.IsVisible.ShouldBeTrue();
            paperCard.IsVisible.ShouldBeFalse();
            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(viewportWell, window);
            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(emptyStateText, window);
            AssertToolbarGeometry(view, window, viewportWell);

            vm.LoadPages([samplePagePath]);
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            vm.CurrentPageBitmap.ShouldNotBeNull();
            emptyStateText.IsVisible.ShouldBeFalse();
            paperCard.IsVisible.ShouldBeTrue();
            previewImage.IsVisible.ShouldBeTrue();

            LayoutGeometryAssert.ControlIsVisibleAndWithinWindow(paperCard, window);
            LayoutGeometryAssert.ControlsAreNotClipped(viewportWell, paperCard);
            AssertToolbarGeometry(view, window, viewportWell);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertToolbarGeometry(PreviewCanvasView view, Window window, Border viewportWell)
    {
        Button zoomOutButton = view.FindControl<Button>("ZoomOutButton").ShouldNotBeNull();
        TextBlock zoomText = view.FindControl<TextBlock>("ZoomIndicatorText").ShouldNotBeNull();
        Button zoomInButton = view.FindControl<Button>("ZoomInButton").ShouldNotBeNull();
        Button fitButton = view.FindControl<Button>("FitWindowButton").ShouldNotBeNull();
        Button prevButton = view.FindControl<Button>("PrevPageButton").ShouldNotBeNull();
        TextBlock pageText = view.FindControl<TextBlock>("PageIndicatorText").ShouldNotBeNull();
        Button nextButton = view.FindControl<Button>("NextPageButton").ShouldNotBeNull();

        LayoutGeometryAssert.ControlsAreNotClipped(
            view,
            zoomOutButton,
            zoomText,
            zoomInButton,
            fitButton,
            prevButton,
            pageText,
            nextButton);

        LayoutGeometryAssert.ControlsDoNotOverlap(
            window,
            zoomOutButton,
            zoomText,
            zoomInButton,
            fitButton,
            prevButton,
            pageText,
            nextButton,
            viewportWell);
    }

    private static async Task<string> CreatePngFileAsync(string path, int width, int height, CancellationToken ct)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var paint = new SKPaint { Color = SKColors.Black };
        canvas.DrawRect(2, 2, width - 4, height - 4, paint);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        await File.WriteAllBytesAsync(path, data.ToArray(), ct).ConfigureAwait(false);
        return path;
    }
}
