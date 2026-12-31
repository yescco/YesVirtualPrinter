using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Shouldly;
using SkiaSharp;
using Xunit;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.UI.ComponentTests.Harness;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.UI.ComponentTests.Controls.PreviewCanvasViewTests;

public sealed class ViewportInteractionTests
{
    private const double CenterTolerance = 1.0;
    private const double FitEdgeTolerance = 2.0;
    private const double FitPadding = 10.0;
    private const double PaperBorder = 1.0;

    [AvaloniaFact]
    public async Task S1_FirstPreviewLoad_ShrinksOversizedPageToFitViewportKeepsSmallPageAt100AndSupportsTallReceipts()
    {
        using var tempDir = new TempDirectoryScope("ui-preview-s1");
        CancellationToken ct = TestContext.Current.CancellationToken;
        string a4Path = await CreatePngFileAsync(tempDir.GetPath("a4.png"), 2480, 3508, ct).ConfigureAwait(true);
        string smallPath = await CreatePngFileAsync(tempDir.GetPath("small.png"), 120, 160, ct).ConfigureAwait(true);
        string tallReceiptPath = await CreatePngFileAsync(tempDir.GetPath("tall.png"), 576, 6000, ct).ConfigureAwait(true);

        using var vm = new PreviewCanvasViewModel();
        var view = new PreviewCanvasView { DataContext = vm };
        var window = new Window { Width = 640, Height = 520, Content = view };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Border viewportWell = view.FindControl<Border>("PreviewViewportWell").ShouldNotBeNull();
            Border paperCard = view.FindControl<Border>("PreviewPaperCard").ShouldNotBeNull();
            TextBlock zoomText = view.FindControl<TextBlock>("ZoomIndicatorText").ShouldNotBeNull();
            TextBlock emptyStateText = view.FindControl<TextBlock>("PreviewEmptyStateText").ShouldNotBeNull();

            // Oversized A4 page shrinks to fit available viewport and stays centered.
            vm.LoadPages([a4Path]);
            FlushLayout(window);
            AssertFittedPage(vm, viewportWell, paperCard, zoomText, expectedMaxZoom: 25, requireTightFit: true);

            // Small page stays at 100% (shrink-only, never enlarged above 100%).
            vm.LoadPages([smallPath]);
            FlushLayout(window);
            vm.ZoomPercent.ShouldBe(100);
            AssertFittedPage(vm, viewportWell, paperCard, zoomText, expectedMaxZoom: 100, requireTightFit: false);

            // Ultra-tall thermal receipt can shrink below 10% down to the 5% dynamic floor.
            vm.LoadPages([tallReceiptPath]);
            FlushLayout(window);
            vm.ZoomPercent.ShouldBeInRange(5, 10);
            AssertFittedPage(vm, viewportWell, paperCard, zoomText, expectedMaxZoom: 10, requireTightFit: true);

            // Clear resets back to empty state cleanly.
            vm.Clear();
            FlushLayout(window);

            emptyStateText.IsVisible.ShouldBeTrue();
            paperCard.IsVisible.ShouldBeFalse();
            vm.CurrentPageBitmap.ShouldBeNull();
            vm.ZoomPercent.ShouldBe(100);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task S2_ViewportResizeAndLoadBeforeLayout_TracksFitWhenActiveAndPreservesManualZoom()
    {
        using var tempDir = new TempDirectoryScope("ui-preview-s2");
        CancellationToken ct = TestContext.Current.CancellationToken;
        string a4Path = await CreatePngFileAsync(tempDir.GetPath("a4.png"), 2480, 3508, ct).ConfigureAwait(true);
        string smallPath = await CreatePngFileAsync(tempDir.GetPath("small.png"), 120, 160, ct).ConfigureAwait(true);

        AssertDynamicResizeTracksFit(a4Path);
        AssertLoadBeforeLayoutAutoFits(a4Path);
        AssertManualZoomSurvivesAttachAndResize(smallPath);
    }

    private static void AssertDynamicResizeTracksFit(string a4Path)
    {
        using var vm = new PreviewCanvasViewModel();
        var view = new PreviewCanvasView { DataContext = vm };
        var window = new Window { Width = 640, Height = 520, Content = view };
        window.Show();
        FlushLayout(window);

        try
        {
            Border viewportWell = view.FindControl<Border>("PreviewViewportWell").ShouldNotBeNull();
            Border paperCard = view.FindControl<Border>("PreviewPaperCard").ShouldNotBeNull();
            TextBlock zoomText = view.FindControl<TextBlock>("ZoomIndicatorText").ShouldNotBeNull();

            vm.LoadPages([a4Path]);
            FlushLayout(window);
            double initialZoom = vm.ZoomPercent;

            window.Width = 900;
            window.Height = 760;
            FlushLayout(window);
            vm.IsFitToWindow.ShouldBeTrue();
            vm.ZoomPercent.ShouldBeGreaterThan(initialZoom);
            AssertFittedPage(vm, viewportWell, paperCard, zoomText, expectedMaxZoom: 100, requireTightFit: true);

            double expandedZoom = vm.ZoomPercent;
            window.Width = 420;
            window.Height = 420;
            FlushLayout(window);
            vm.IsFitToWindow.ShouldBeTrue();
            vm.ZoomPercent.ShouldBeLessThan(expandedZoom);
            AssertFittedPage(vm, viewportWell, paperCard, zoomText, expectedMaxZoom: 100, requireTightFit: true);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertLoadBeforeLayoutAutoFits(string a4Path)
    {
        using var vm = new PreviewCanvasViewModel();
        vm.LoadPages([a4Path]);
        var view = new PreviewCanvasView { DataContext = vm };
        var window = new Window { Width = 640, Height = 520, Content = view };
        window.Show();
        FlushLayout(window);

        try
        {
            Border viewportWell = view.FindControl<Border>("PreviewViewportWell").ShouldNotBeNull();
            Border paperCard = view.FindControl<Border>("PreviewPaperCard").ShouldNotBeNull();
            TextBlock zoomText = view.FindControl<TextBlock>("ZoomIndicatorText").ShouldNotBeNull();
            AssertFittedPage(vm, viewportWell, paperCard, zoomText, expectedMaxZoom: 50, requireTightFit: true);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertManualZoomSurvivesAttachAndResize(string smallPath)
    {
        using var vm = new PreviewCanvasViewModel();
        vm.LoadPages([smallPath]);
        vm.ZoomInCommand.Execute(null);
        vm.ZoomInCommand.Execute(null);
        vm.IsFitToWindow.ShouldBeFalse();
        vm.ZoomPercent.ShouldBe(150);

        var view = new PreviewCanvasView { DataContext = vm };
        var window = new Window { Width = 640, Height = 520, Content = view };
        window.Show();
        FlushLayout(window);

        try
        {
            window.Width = 420;
            window.Height = 360;
            FlushLayout(window);
            vm.IsFitToWindow.ShouldBeFalse();
            vm.ZoomPercent.ShouldBe(150);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task S3_CtrlWheel_ZoomsBy115xAnchoredAtCursorClampsToRangeAndIgnoresEmptyState()
    {
        using var tempDir = new TempDirectoryScope("ui-preview-s3");
        CancellationToken ct = TestContext.Current.CancellationToken;
        string pagePath = await CreatePngFileAsync(tempDir.GetPath("page.png"), 1200, 1600, ct).ConfigureAwait(true);

        using var vm = new PreviewCanvasViewModel();
        var view = new PreviewCanvasView { DataContext = vm };
        var window = new Window { Width = 640, Height = 520, Content = view };
        window.Show();
        FlushLayout(window);

        try
        {
            Border viewportWell = view.FindControl<Border>("PreviewViewportWell").ShouldNotBeNull();
            Border paperCard = view.FindControl<Border>("PreviewPaperCard").ShouldNotBeNull();
            TextBlock zoomText = view.FindControl<TextBlock>("ZoomIndicatorText").ShouldNotBeNull();

            // Empty state ignores Ctrl+Wheel without error or zoom drift.
            Point wellCenter = ToWindowPoint(viewportWell, new Point(viewportWell.Bounds.Width / 2, viewportWell.Bounds.Height / 2), window);
            window.MouseWheel(wellCenter, new Vector(0, 1), RawInputModifiers.Control);
            FlushLayout(window);
            vm.ZoomPercent.ShouldBe(100);

            vm.LoadPages([pagePath]);
            FlushLayout(window);
            double initialZoom = vm.ZoomPercent;

            // Off-center cursor anchor inside the paper card (75% width, 30% height).
            Point cursorInWindow = ToWindowPoint(
                paperCard,
                new Point(paperCard.Bounds.Width * 0.75, paperCard.Bounds.Height * 0.30),
                window);
            Point sourceBefore = MapWindowPointToImagePixel(cursorInWindow, paperCard, window, vm.ZoomPercent);

            window.MouseWheel(cursorInWindow, new Vector(0, 1), RawInputModifiers.Control);
            FlushLayout(window);

            vm.IsFitToWindow.ShouldBeFalse();
            vm.ZoomPercent.ShouldBe(initialZoom * 1.15, 0.05);
            zoomText.Text.ShouldBe(FormatPercent(vm.ZoomPercent));
            AssertSourcePixelPinned(sourceBefore, cursorInWindow, paperCard, window, vm.ZoomPercent);

            window.MouseWheel(cursorInWindow, new Vector(0, -1), RawInputModifiers.Control);
            FlushLayout(window);
            vm.ZoomPercent.ShouldBe(initialZoom, 0.05);
            AssertSourcePixelPinned(sourceBefore, cursorInWindow, paperCard, window, vm.ZoomPercent);

            AssertCtrlWheelClamps(window, cursorInWindow, vm, zoomText);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task S4_PlainAndShiftWheel_PansViewportWithoutZoomingAndClampsToKeepPaperVisible()
    {
        using var tempDir = new TempDirectoryScope("ui-preview-s4");
        CancellationToken ct = TestContext.Current.CancellationToken;
        string pagePath = await CreatePngFileAsync(tempDir.GetPath("page.png"), 1200, 1600, ct).ConfigureAwait(true);

        using var vm = new PreviewCanvasViewModel();
        var view = new PreviewCanvasView { DataContext = vm };
        var window = new Window { Width = 640, Height = 520, Content = view };
        window.Show();
        FlushLayout(window);

        try
        {
            Border viewportWell = view.FindControl<Border>("PreviewViewportWell").ShouldNotBeNull();
            Canvas canvas = view.FindControl<Canvas>("PreviewViewportCanvas").ShouldNotBeNull();
            Border paperCard = view.FindControl<Border>("PreviewPaperCard").ShouldNotBeNull();

            vm.LoadPages([pagePath]);
            FlushLayout(window);

            double initialZoom = vm.ZoomPercent;
            double startLeft = vm.PaperLeft;
            double startTop = vm.PaperTop;
            Point center = ToWindowPoint(viewportWell, new Point(viewportWell.Bounds.Width / 2, viewportWell.Bounds.Height / 2), window);

            window.MouseWheel(center, new Vector(0, -1), RawInputModifiers.None);
            FlushLayout(window);
            vm.IsFitToWindow.ShouldBeFalse();
            vm.ZoomPercent.ShouldBe(initialZoom);
            vm.PaperTop.ShouldBe(startTop - 48.0, 0.5);
            vm.PaperLeft.ShouldBe(startLeft, 0.5);

            window.MouseWheel(center, new Vector(0, 1), RawInputModifiers.None);
            FlushLayout(window);
            vm.PaperTop.ShouldBe(startTop, 0.5);

            window.MouseWheel(center, new Vector(0, -1), RawInputModifiers.Shift);
            FlushLayout(window);
            vm.ZoomPercent.ShouldBe(initialZoom);
            vm.PaperLeft.ShouldBe(startLeft - 48.0, 0.5);
            vm.PaperTop.ShouldBe(startTop, 0.5);

            window.MouseWheel(center, new Vector(1, 0), RawInputModifiers.None);
            FlushLayout(window);
            vm.PaperLeft.ShouldBe(startLeft, 0.5);

            AssertWheelSoftBoundaryClamp(window, center, canvas, paperCard);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task S5_MiddleMouseDrag_PansWithMoveCursorWhileLeftAndRightButtonsDoNotPan()
    {
        using var tempDir = new TempDirectoryScope("ui-preview-s5");
        CancellationToken ct = TestContext.Current.CancellationToken;
        string pagePath = await CreatePngFileAsync(tempDir.GetPath("page.png"), 1200, 1600, ct).ConfigureAwait(true);

        using var vm = new PreviewCanvasViewModel();
        var view = new PreviewCanvasView { DataContext = vm };
        var window = new Window { Width = 640, Height = 520, Content = view };
        window.Show();
        FlushLayout(window);

        try
        {
            Border viewportWell = view.FindControl<Border>("PreviewViewportWell").ShouldNotBeNull();
            Canvas canvas = view.FindControl<Canvas>("PreviewViewportCanvas").ShouldNotBeNull();
            Border paperCard = view.FindControl<Border>("PreviewPaperCard").ShouldNotBeNull();

            vm.LoadPages([pagePath]);
            FlushLayout(window);
            viewportWell.Cursor.ShouldBeNull();

            Point start = ToWindowPoint(viewportWell, new Point(viewportWell.Bounds.Width / 2, viewportWell.Bounds.Height / 2), window);
            double initialLeft = vm.PaperLeft;
            double initialTop = vm.PaperTop;

            AssertButtonDragIgnored(window, start, MouseButton.Left, RawInputModifiers.LeftMouseButton, vm, initialLeft, initialTop);
            AssertButtonDragIgnored(window, start, MouseButton.Right, RawInputModifiers.RightMouseButton, vm, initialLeft, initialTop);

            AssertMiddleDragAndClamp(window, viewportWell, canvas, paperCard, start, vm, initialLeft, initialTop);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task S6_ToolbarButtonsAndPagination_FitIsIdempotentZoomStepsFromActualAndPagingRespectsFitState()
    {
        using var tempDir = new TempDirectoryScope("ui-preview-s6");
        CancellationToken ct = TestContext.Current.CancellationToken;
        string portraitPath = await CreatePngFileAsync(tempDir.GetPath("p1.png"), 2480, 3508, ct).ConfigureAwait(true);
        string landscapePath = await CreatePngFileAsync(tempDir.GetPath("p2.png"), 1600, 800, ct).ConfigureAwait(true);

        using var vm = new PreviewCanvasViewModel();
        var view = new PreviewCanvasView { DataContext = vm };
        var window = new Window { Width = 640, Height = 520, Content = view };
        window.Show();
        FlushLayout(window);

        try
        {
            Border viewportWell = view.FindControl<Border>("PreviewViewportWell").ShouldNotBeNull();
            Canvas canvas = view.FindControl<Canvas>("PreviewViewportCanvas").ShouldNotBeNull();
            Border paperCard = view.FindControl<Border>("PreviewPaperCard").ShouldNotBeNull();
            TextBlock zoomText = view.FindControl<TextBlock>("ZoomIndicatorText").ShouldNotBeNull();

            vm.LoadPages([portraitPath, landscapePath]);
            FlushLayout(window);
            double portraitFitZoom = vm.ZoomPercent;
            AssertFittedPage(vm, viewportWell, paperCard, zoomText, expectedMaxZoom: 25, requireTightFit: true);

            vm.NextPageCommand.Execute(null);
            FlushLayout(window);
            double landscapeFitZoom = vm.ZoomPercent;
            landscapeFitZoom.ShouldBeGreaterThan(portraitFitZoom);
            AssertFittedPage(vm, viewportWell, paperCard, zoomText, expectedMaxZoom: 50, requireTightFit: true);

            vm.PreviousPageCommand.Execute(null);
            FlushLayout(window);
            vm.ZoomPercent.ShouldBe(portraitFitZoom, 0.01);

            AssertManualZoomStepsAndResetsPanOnPageChange(window, canvas, paperCard, vm, landscapeFitZoom);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertManualZoomStepsAndResetsPanOnPageChange(
        Window window,
        Canvas canvas,
        Border paperCard,
        PreviewCanvasViewModel vm,
        double landscapeFitZoom)
    {
        double portraitFitZoom = vm.ZoomPercent;
        Point center = ToWindowPoint(canvas, new Point(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2), window);

        vm.PanBy(50, -30);
        FlushLayout(window);
        vm.IsFitToWindow.ShouldBeFalse();
        Point sourceAtCenterBefore = MapWindowPointToImagePixel(center, paperCard, window, vm.ZoomPercent);

        vm.ZoomInCommand.Execute(null);
        FlushLayout(window);
        vm.IsFitToWindow.ShouldBeFalse();
        vm.ZoomPercent.ShouldBe(portraitFitZoom + 25.0, 0.01);
        AssertSourcePixelPinned(sourceAtCenterBefore, center, paperCard, window, vm.ZoomPercent);

        double manualZoom = vm.ZoomPercent;
        vm.NextPageCommand.Execute(null);
        FlushLayout(window);
        vm.IsFitToWindow.ShouldBeFalse();
        vm.ZoomPercent.ShouldBe(manualZoom, 0.01);
        vm.PanOffsetX.ShouldBe(0, 0.1);
        vm.PanOffsetY.ShouldBe(0, 0.1);

        vm.PanBy(-40, 25);
        vm.FitToWindowCommand.Execute(null);
        FlushLayout(window);
        vm.IsFitToWindow.ShouldBeTrue();
        vm.ZoomPercent.ShouldBe(landscapeFitZoom, 0.01);
        vm.PanOffsetX.ShouldBe(0, 0.1);
        vm.PanOffsetY.ShouldBe(0, 0.1);

        vm.FitToWindowCommand.Execute(null);
        FlushLayout(window);
        vm.IsFitToWindow.ShouldBeTrue();
        vm.ZoomPercent.ShouldBe(landscapeFitZoom, 0.01);
    }

    private static void AssertMiddleDragAndClamp(
        Window window,
        Border viewportWell,
        Canvas canvas,
        Border paperCard,
        Point start,
        PreviewCanvasViewModel vm,
        double initialLeft,
        double initialTop)
    {
        Point dragTarget = new(start.X + 60, start.Y - 45);
        window.MouseDown(start, MouseButton.Middle, RawInputModifiers.None);
        viewportWell.Cursor.ShouldNotBeNull();

        window.MouseMove(dragTarget, RawInputModifiers.MiddleMouseButton);
        FlushLayout(window);
        vm.IsFitToWindow.ShouldBeFalse();
        vm.PaperLeft.ShouldBe(initialLeft + 60, 0.5);
        vm.PaperTop.ShouldBe(initialTop - 45, 0.5);

        window.MouseUp(dragTarget, MouseButton.Middle, RawInputModifiers.None);
        viewportWell.Cursor.ShouldBeNull();

        double afterReleaseLeft = vm.PaperLeft;
        double afterReleaseTop = vm.PaperTop;
        window.MouseMove(new Point(start.X + 120, start.Y), RawInputModifiers.None);
        FlushLayout(window);
        vm.PaperLeft.ShouldBe(afterReleaseLeft, 0.1);
        vm.PaperTop.ShouldBe(afterReleaseTop, 0.1);

        window.MouseDown(start, MouseButton.Middle, RawInputModifiers.None);
        window.MouseMove(new Point(start.X - 5000, start.Y - 5000), RawInputModifiers.MiddleMouseButton);
        window.MouseUp(new Point(start.X - 5000, start.Y - 5000), MouseButton.Middle, RawInputModifiers.None);
        FlushLayout(window);
        AssertAtLeast40PxVisible(paperCard, canvas);
    }

    private static void AssertButtonDragIgnored(
        Window window,
        Point start,
        MouseButton button,
        RawInputModifiers modifier,
        PreviewCanvasViewModel vm,
        double expectedLeft,
        double expectedTop)
    {
        Point moved = new(start.X + 80, start.Y + 60);
        window.MouseDown(start, button, RawInputModifiers.None);
        window.MouseMove(moved, modifier);
        window.MouseUp(moved, button, RawInputModifiers.None);
        FlushLayout(window);

        vm.IsFitToWindow.ShouldBeTrue();
        vm.PaperLeft.ShouldBe(expectedLeft, 0.1);
        vm.PaperTop.ShouldBe(expectedTop, 0.1);
    }

    private static void AssertWheelSoftBoundaryClamp(Window window, Point center, Canvas canvas, Border paperCard)
    {
        for (int i = 0; i < 50; i++)
        {
            window.MouseWheel(center, new Vector(-1, -1), RawInputModifiers.None);
        }

        FlushLayout(window);
        AssertAtLeast40PxVisible(paperCard, canvas);

        for (int i = 0; i < 100; i++)
        {
            window.MouseWheel(center, new Vector(1, 1), RawInputModifiers.None);
        }

        FlushLayout(window);
        AssertAtLeast40PxVisible(paperCard, canvas);
    }

    private static void AssertAtLeast40PxVisible(Control paperCard, Control canvas)
    {
        Point topLeft = paperCard.TranslatePoint(default, canvas).ShouldNotBeNull();
        double right = topLeft.X + paperCard.Bounds.Width;
        double bottom = topLeft.Y + paperCard.Bounds.Height;

        right.ShouldBeGreaterThanOrEqualTo(39.5);
        topLeft.X.ShouldBeLessThanOrEqualTo(canvas.Bounds.Width - 39.5);
        bottom.ShouldBeGreaterThanOrEqualTo(39.5);
        topLeft.Y.ShouldBeLessThanOrEqualTo(canvas.Bounds.Height - 39.5);
    }

    private static void AssertCtrlWheelClamps(
        Window window,
        Point cursorInWindow,
        PreviewCanvasViewModel vm,
        TextBlock zoomText)
    {
        for (int i = 0; i < 40; i++)
        {
            window.MouseWheel(cursorInWindow, new Vector(0, 1), RawInputModifiers.Control);
        }

        FlushLayout(window);
        vm.ZoomPercent.ShouldBe(800);
        zoomText.Text.ShouldBe("800%");

        for (int i = 0; i < 50; i++)
        {
            window.MouseWheel(cursorInWindow, new Vector(0, -1), RawInputModifiers.Control);
        }

        FlushLayout(window);
        vm.ZoomPercent.ShouldBe(10);
        zoomText.Text.ShouldBe("10%");
    }

    private static Point ToWindowPoint(Control control, Point localPoint, Window window)
    {
        return control.TranslatePoint(localPoint, window).ShouldNotBeNull();
    }

    private static Point MapWindowPointToImagePixel(Point pointInWindow, Control paperCard, Window window, double zoomPercent)
    {
        Point cardTopLeft = ToWindowPoint(paperCard, default, window);
        double scale = zoomPercent / 100.0;
        double u = (pointInWindow.X - cardTopLeft.X - PaperBorder) / scale;
        double v = (pointInWindow.Y - cardTopLeft.Y - PaperBorder) / scale;
        return new Point(u, v);
    }

    private static void AssertSourcePixelPinned(
        Point expectedSourcePixel,
        Point cursorInWindow,
        Control paperCard,
        Window window,
        double zoomPercent)
    {
        Point actualSourcePixel = MapWindowPointToImagePixel(cursorInWindow, paperCard, window, zoomPercent);
        actualSourcePixel.X.ShouldBe(expectedSourcePixel.X, 1.0);
        actualSourcePixel.Y.ShouldBe(expectedSourcePixel.Y, 1.0);
    }

    private static void AssertFittedPage(
        PreviewCanvasViewModel vm,
        Control viewportWell,
        Control paperCard,
        TextBlock zoomText,
        double expectedMaxZoom,
        bool requireTightFit)
    {
        vm.IsFitToWindow.ShouldBeTrue();
        vm.ZoomPercent.ShouldBeLessThanOrEqualTo(expectedMaxZoom);
        zoomText.Text.ShouldBe(FormatPercent(vm.ZoomPercent));
        LayoutGeometryAssert.ControlsAreNotClipped(viewportWell, paperCard);
        AssertCenteredInViewport(paperCard, viewportWell);
        if (requireTightFit)
        {
            AssertFillsAtLeastOneAxis(paperCard, viewportWell);
        }
    }

    private static void FlushLayout(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static void AssertCenteredInViewport(Control paperCard, Control viewportWell)
    {
        Point? origin = paperCard.TranslatePoint(default, viewportWell);
        Point topLeft = origin.ShouldNotBeNull();
        double expectedLeft = (viewportWell.Bounds.Width - paperCard.Bounds.Width) / 2.0;
        double expectedTop = (viewportWell.Bounds.Height - paperCard.Bounds.Height) / 2.0;

        topLeft.X.ShouldBe(expectedLeft, CenterTolerance);
        topLeft.Y.ShouldBe(expectedTop, CenterTolerance);
    }

    private static void AssertFillsAtLeastOneAxis(Control paperCard, Control viewportWell)
    {
        double availableWidth = viewportWell.Bounds.Width - ((FitPadding + PaperBorder) * 2.0);
        double availableHeight = viewportWell.Bounds.Height - ((FitPadding + PaperBorder) * 2.0);
        double imageWidth = paperCard.Bounds.Width - (PaperBorder * 2.0);
        double imageHeight = paperCard.Bounds.Height - (PaperBorder * 2.0);

        bool fillsWidth = Math.Abs(availableWidth - imageWidth) <= FitEdgeTolerance;
        bool fillsHeight = Math.Abs(availableHeight - imageHeight) <= FitEdgeTolerance;
        (fillsWidth || fillsHeight).ShouldBeTrue(
            string.Create(
                CultureInfo.InvariantCulture,
                $"Expected image ({imageWidth:0.##}x{imageHeight:0.##}) to fit tightly against available ({availableWidth:0.##}x{availableHeight:0.##})."));
    }

    private static string FormatPercent(double zoomPercent)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Round(zoomPercent)}%");
    }

    private static async Task<string> CreatePngFileAsync(string path, int width, int height, CancellationToken ct)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var paint = new SKPaint { Color = SKColors.Black };
        canvas.DrawRect(1, 1, Math.Max(1, width - 2), Math.Max(1, height - 2), paint);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        await File.WriteAllBytesAsync(path, data.ToArray(), ct).ConfigureAwait(false);
        return path;
    }
}
