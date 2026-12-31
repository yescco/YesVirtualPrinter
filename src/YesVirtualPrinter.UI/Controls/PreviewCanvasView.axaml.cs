using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.UI.Controls;

/// <summary>
/// Preview canvas control displaying rendered print job pages with zoom and pagination controls.
/// </summary>
public partial class PreviewCanvasView : UserControl
{
    private const double WheelPanPixelsPerNotch = 48.0;

    private Cursor? _panningCursor;
    private bool _isPanning;
    private Point _lastPointerPosition;

    /// <summary>
    /// Initializes a new instance of the <see cref="PreviewCanvasView"/> class.
    /// </summary>
    public PreviewCanvasView()
    {
        InitializeComponent();
        PreviewViewportCanvas.PropertyChanged += OnViewportCanvasPropertyChanged;
        PreviewViewportWell.PointerWheelChanged += OnViewportPointerWheelChanged;
        PreviewViewportWell.PointerPressed += OnViewportPointerPressed;
        PreviewViewportWell.PointerMoved += OnViewportPointerMoved;
        PreviewViewportWell.PointerReleased += OnViewportPointerReleased;
        PreviewViewportWell.PointerCaptureLost += OnViewportPointerCaptureLost;
        DataContextChanged += OnDataContextChanged;
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SyncViewportSize();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        StopPanning(pointer: null);
        _panningCursor?.Dispose();
        _panningCursor = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnViewportCanvasPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == BoundsProperty)
        {
            SyncViewportSize();
        }
    }

    private void OnViewportPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not PreviewCanvasViewModel vm || vm.CurrentPageBitmap is null)
        {
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            Point anchor = e.GetPosition(PreviewViewportCanvas);
            vm.ZoomAtViewportPoint(e.Delta.Y, anchor.X, anchor.Y);
            e.Handled = true;
            return;
        }

        bool horizontalFromShift = e.KeyModifiers.HasFlag(KeyModifiers.Shift)
            && Math.Abs(e.Delta.X) < 1e-9
            && Math.Abs(e.Delta.Y) > 1e-9;
        double deltaX = horizontalFromShift ? e.Delta.Y * WheelPanPixelsPerNotch : e.Delta.X * WheelPanPixelsPerNotch;
        double deltaY = horizontalFromShift ? 0 : e.Delta.Y * WheelPanPixelsPerNotch;

        vm.PanBy(deltaX, deltaY);
        e.Handled = true;
    }

    private void OnViewportPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not PreviewCanvasViewModel vm || vm.CurrentPageBitmap is null)
        {
            return;
        }

        PointerPoint point = e.GetCurrentPoint(PreviewViewportCanvas);
        if (point.Properties.PointerUpdateKind != PointerUpdateKind.MiddleButtonPressed)
        {
            return;
        }

        _isPanning = true;
        _lastPointerPosition = point.Position;
        e.Pointer.Capture(PreviewViewportWell);
        PreviewViewportWell.Cursor = _panningCursor ??= new Cursor(StandardCursorType.SizeAll);
        e.Handled = true;
    }

    private void OnViewportPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isPanning)
        {
            return;
        }

        PointerPoint point = e.GetCurrentPoint(PreviewViewportCanvas);
        if (DataContext is not PreviewCanvasViewModel vm
            || vm.CurrentPageBitmap is null
            || !point.Properties.IsMiddleButtonPressed)
        {
            StopPanning(e.Pointer);
            return;
        }

        Point current = point.Position;
        Vector delta = current - _lastPointerPosition;
        _lastPointerPosition = current;
        vm.PanBy(delta.X, delta.Y);
        e.Handled = true;
    }

    private void OnViewportPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isPanning)
        {
            return;
        }

        PointerPointProperties properties = e.GetCurrentPoint(PreviewViewportCanvas).Properties;
        if (properties.PointerUpdateKind == PointerUpdateKind.MiddleButtonReleased
            || !properties.IsMiddleButtonPressed)
        {
            StopPanning(e.Pointer);
            e.Handled = true;
        }
    }

    private void OnViewportPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        StopPanning(pointer: null);
    }

    private void StopPanning(IPointer? pointer)
    {
        _isPanning = false;
        PreviewViewportWell.Cursor = null;
        if (pointer is not null && Equals(pointer.Captured, PreviewViewportWell))
        {
            pointer.Capture(null);
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        SyncViewportSize();
    }

    private void SyncViewportSize()
    {
        if (DataContext is PreviewCanvasViewModel vm)
        {
            Rect bounds = PreviewViewportCanvas.Bounds;
            vm.UpdateViewportSize(bounds.Width, bounds.Height);
        }
    }
}
