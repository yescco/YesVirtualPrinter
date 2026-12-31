using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.VisualTree;

namespace YesVirtualPrinter.UI.Controls;

/// <summary>
/// Top status bar control exposing listener port, Windows printer registration, Ghostscript guidance, and window caption controls.
/// </summary>
public partial class PrinterStatusBarView : UserControl
{
    private Window? _attachedWindow;
    private int _emptySpaceClickCount;
    private ulong _lastEmptySpaceTimestamp;
    private Rect _lastEmptySpaceRect;

    /// <summary>
    /// Initializes a new instance of the <see cref="PrinterStatusBarView"/> class.
    /// </summary>
    public PrinterStatusBarView()
    {
        InitializeComponent();

        MinimizeWindowButton.Click += OnMinimizeClick;
        MaximizeRestoreWindowButton.Click += OnMaximizeRestoreClick;
        CloseWindowButton.Click += OnCloseClick;
        PrimaryStatusToolbar.AddHandler(PointerPressedEvent, OnPrimaryStatusToolbarPreviewPointerPressed, RoutingStrategies.Tunnel);
        PrimaryStatusToolbar.PointerPressed += OnPrimaryStatusToolbarPointerPressed;
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        DetachWindow();

        if (TopLevel.GetTopLevel(this) is Window window)
        {
            _attachedWindow = window;
            _attachedWindow.PropertyChanged += OnAttachedWindowPropertyChanged;
        }

        SyncWindowState();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);

        DetachWindow();
        SyncWindowState();
    }

    private void DetachWindow()
    {
        _emptySpaceClickCount = 0;

        if (_attachedWindow is not null)
        {
            _attachedWindow.PropertyChanged -= OnAttachedWindowPropertyChanged;
            _attachedWindow = null;
        }
    }

    private void OnAttachedWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty ||
            e.Property == Window.CanMinimizeProperty ||
            e.Property == Window.CanMaximizeProperty ||
            e.Property == Window.CanResizeProperty)
        {
            SyncWindowState();
        }
    }

    private void SyncWindowState()
    {
        bool isMaximized = _attachedWindow?.WindowState == WindowState.Maximized;
        string maximizeLabel = isMaximized ? "还原" : "最大化";

        AutomationProperties.SetName(MaximizeRestoreWindowButton, maximizeLabel);
        ToolTip.SetTip(MaximizeRestoreWindowButton, maximizeLabel);
        MaximizeGlyphPath.IsVisible = !isMaximized;
        RestoreGlyphPath.IsVisible = isMaximized;

        MinimizeWindowButton.IsEnabled = _attachedWindow?.CanMinimize ?? true;
        MaximizeRestoreWindowButton.IsEnabled = _attachedWindow is null || (_attachedWindow.CanMaximize && _attachedWindow.CanResize);
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e)
    {
        if (_attachedWindow is { CanMinimize: true } window)
        {
            window.WindowState = WindowState.Minimized;
        }
    }

    private void OnMaximizeRestoreClick(object? sender, RoutedEventArgs e)
    {
        if (_attachedWindow is not null)
        {
            ToggleMaximizeRestore(_attachedWindow);
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        _attachedWindow?.Close();
    }

    private void OnPrimaryStatusToolbarPreviewPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!IsPrimaryLeftPress(e) ||
            IsInteractiveTarget(e.Source as Visual, e.GetPosition(PrimaryStatusToolbar)))
        {
            _emptySpaceClickCount = 0;
        }
    }

    private void OnPrimaryStatusToolbarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!IsPrimaryLeftPress(e))
        {
            _emptySpaceClickCount = 0;
            return;
        }

        Window? hostWindow = _attachedWindow ?? TopLevel.GetTopLevel(this) as Window;
        if (hostWindow is null)
        {
            _emptySpaceClickCount = 0;
            return;
        }

        Point toolbarPoint = e.GetPosition(PrimaryStatusToolbar);
        if (IsInteractiveTarget(e.Source as Visual, toolbarPoint))
        {
            _emptySpaceClickCount = 0;
            return;
        }

        IPlatformSettings? platformSettings = this.GetPlatformSettings();
        double doubleTapMs = (platformSettings?.GetDoubleTapTime(PointerType.Mouse) ?? TimeSpan.FromMilliseconds(500)).TotalMilliseconds;
        Size doubleTapSize = platformSettings?.GetDoubleTapSize(PointerType.Mouse) ?? new Size(4, 4);

        bool isConsecutiveEmptySpaceDoubleClick =
            _emptySpaceClickCount == 1 &&
            e.ClickCount >= 2 &&
            e.Timestamp >= _lastEmptySpaceTimestamp &&
            (e.Timestamp - _lastEmptySpaceTimestamp) <= doubleTapMs &&
            _lastEmptySpaceRect.Contains(toolbarPoint);

        if (isConsecutiveEmptySpaceDoubleClick)
        {
            _emptySpaceClickCount = 0;
            ToggleMaximizeRestore(hostWindow);
            e.Handled = true;
            return;
        }

        _emptySpaceClickCount = 1;
        _lastEmptySpaceTimestamp = e.Timestamp;
        _lastEmptySpaceRect = new Rect(toolbarPoint, default(Size)).Inflate(new Thickness(doubleTapSize.Width / 2.0, doubleTapSize.Height / 2.0));
        hostWindow.BeginMoveDrag(e);
        e.Handled = true;
    }

    private bool IsPrimaryLeftPress(PointerPressedEventArgs e) =>
        e.Pointer.IsPrimary &&
        e.GetCurrentPoint(PrimaryStatusToolbar).Properties.IsLeftButtonPressed;

    private static void ToggleMaximizeRestore(Window window)
    {
        if (window is { CanMaximize: true, CanResize: true })
        {
            window.WindowState = window.WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        }
    }

    private bool IsInteractiveTarget(Visual? source, Point toolbarPoint)
    {
        for (Visual? current = source; current is not null && !ReferenceEquals(current, PrimaryStatusToolbar); current = current.GetVisualParent())
        {
            if (IsInteractiveControl(current))
            {
                return true;
            }
        }

        foreach (Visual descendant in PrimaryStatusToolbar.GetVisualDescendants())
        {
            if (descendant is Control control &&
                IsInteractiveControl(control) &&
                IsVisibleWithinToolbar(control) &&
                IsPointInsideControl(control, toolbarPoint))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsVisibleWithinToolbar(Visual visual)
    {
        for (Visual? current = visual; current is not null; current = current.GetVisualParent())
        {
            if (!current.IsVisible)
            {
                return false;
            }

            if (ReferenceEquals(current, PrimaryStatusToolbar))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsPointInsideControl(Control control, Point toolbarPoint)
    {
        Point? origin = control.TranslatePoint(default, PrimaryStatusToolbar);
        if (origin is not { } topLeft)
        {
            return false;
        }

        return new Rect(topLeft, control.Bounds.Size).Contains(toolbarPoint);
    }

    private static bool IsInteractiveControl(Visual visual) =>
        visual is Button or TextBox or ComboBox or ToggleButton or RangeBase or SelectingItemsControl ||
        visual is InputElement { Focusable: true };
}
