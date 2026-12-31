using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;

namespace YesVirtualPrinter.UI.ViewModels;

/// <summary>
/// View model driving preview page bitmap display, zoom, and pagination.
/// </summary>
public sealed class PreviewCanvasViewModel : ObservableObject, IDisposable
{
    private const double MinZoomPercent = 10;
    private const double MinFitZoomPercent = 5;
    private const double MaxZoomPercent = 800;
    private const double ZoomStepPercent = 25;
    private const double WheelZoomFactor = 1.15;
    private const double FitViewportPadding = 10;
    private const double PaperBorderThickness = 1;
    private const double MinVisiblePaperPixels = 40;

    private List<string> _pagePaths = [];
    private int _currentPageIndex;
    private int _totalPages;
    private string _pageDisplayText = "0 / 0";
    private double _zoomPercent = 100;
    private string _zoomText = "100%";
    private bool _isFitToWindow;
    private Bitmap? _currentPageBitmap;
    private bool _canGoPrevious;
    private bool _canGoNext;
    private double _displayWidth = double.NaN;
    private double _displayHeight = double.NaN;
    private double _paperLeft;
    private double _paperTop;
    private double _panOffsetX;
    private double _panOffsetY;
    private double _viewportWidth;
    private double _viewportHeight;

    /// <summary>
    /// Initializes a new instance of the <see cref="PreviewCanvasViewModel"/> class.
    /// </summary>
    public PreviewCanvasViewModel()
    {
        ZoomInCommand = new RelayCommand(ZoomIn);
        ZoomOutCommand = new RelayCommand(ZoomOut);
        FitToWindowCommand = new RelayCommand(FitToWindow);
        PreviousPageCommand = new RelayCommand(GoPrevious, () => CanGoPrevious);
        NextPageCommand = new RelayCommand(GoNext, () => CanGoNext);
    }

    /// <summary>Gets the current 1-based page index (or <c>0</c> when empty).</summary>
    public int CurrentPageIndex
    {
        get => _currentPageIndex;
        private set => SetProperty(ref _currentPageIndex, value);
    }

    /// <summary>Gets the total number of loaded pages.</summary>
    public int TotalPages
    {
        get => _totalPages;
        private set => SetProperty(ref _totalPages, value);
    }

    /// <summary>Gets the formatted page indicator string (e.g., <c>"1 / 3"</c>).</summary>
    public string PageDisplayText
    {
        get => _pageDisplayText;
        private set => SetProperty(ref _pageDisplayText, value);
    }

    /// <summary>Gets the current zoom percentage (<c>10..800</c>, or down to <c>5</c> when fitting oversized pages).</summary>
    public double ZoomPercent
    {
        get => _zoomPercent;
        private set => SetProperty(ref _zoomPercent, value);
    }

    /// <summary>Gets the formatted zoom percentage string (e.g., <c>"100%"</c>).</summary>
    public string ZoomText
    {
        get => _zoomText;
        private set => SetProperty(ref _zoomText, value);
    }

    /// <summary>Gets a value indicating whether fit-to-window scaling is active.</summary>
    public bool IsFitToWindow
    {
        get => _isFitToWindow;
        private set => SetProperty(ref _isFitToWindow, value);
    }

    /// <summary>Gets the currently displayed page bitmap.</summary>
    public Bitmap? CurrentPageBitmap
    {
        get => _currentPageBitmap;
        private set => SetProperty(ref _currentPageBitmap, value);
    }

    /// <summary>Gets the target display width in device-independent pixels, or <see cref="double.NaN"/> when fitting to window.</summary>
    public double DisplayWidth
    {
        get => _displayWidth;
        private set => SetProperty(ref _displayWidth, value);
    }

    /// <summary>Gets the target display height in device-independent pixels, or <see cref="double.NaN"/> when fitting to window.</summary>
    public double DisplayHeight
    {
        get => _displayHeight;
        private set => SetProperty(ref _displayHeight, value);
    }

    /// <summary>Gets the horizontal offset of the paper card within the preview canvas.</summary>
    public double PaperLeft
    {
        get => _paperLeft;
        private set => SetProperty(ref _paperLeft, value);
    }

    /// <summary>Gets the vertical offset of the paper card within the preview canvas.</summary>
    public double PaperTop
    {
        get => _paperTop;
        private set => SetProperty(ref _paperTop, value);
    }

    /// <summary>Gets the horizontal pan offset relative to the viewport center.</summary>
    public double PanOffsetX
    {
        get => _panOffsetX;
        private set => SetProperty(ref _panOffsetX, value);
    }

    /// <summary>Gets the vertical pan offset relative to the viewport center.</summary>
    public double PanOffsetY
    {
        get => _panOffsetY;
        private set => SetProperty(ref _panOffsetY, value);
    }

    /// <summary>Gets a value indicating whether navigating to a previous page is possible.</summary>
    public bool CanGoPrevious
    {
        get => _canGoPrevious;
        private set
        {
            if (SetProperty(ref _canGoPrevious, value))
            {
                PreviousPageCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets a value indicating whether navigating to a next page is possible.</summary>
    public bool CanGoNext
    {
        get => _canGoNext;
        private set
        {
            if (SetProperty(ref _canGoNext, value))
            {
                NextPageCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets the zoom-in command.</summary>
    public IRelayCommand ZoomInCommand { get; }

    /// <summary>Gets the zoom-out command.</summary>
    public IRelayCommand ZoomOutCommand { get; }

    /// <summary>Gets the idempotent fit-to-window command.</summary>
    public IRelayCommand FitToWindowCommand { get; }

    /// <summary>Gets the previous-page command.</summary>
    public IRelayCommand PreviousPageCommand { get; }

    /// <summary>Gets the next-page command.</summary>
    public IRelayCommand NextPageCommand { get; }

    /// <summary>
    /// Loads a sequence of rendered PNG page paths for display.
    /// </summary>
    /// <param name="pageImagePaths">Ordered PNG image file paths.</param>
    public void LoadPages(IReadOnlyList<string> pageImagePaths)
    {
        ArgumentNullException.ThrowIfNull(pageImagePaths);

        _pagePaths = [.. pageImagePaths.Where(static path => !string.IsNullOrWhiteSpace(path) && File.Exists(path))];
        if (_pagePaths.Count == 0)
        {
            Clear();
            return;
        }

        TotalPages = _pagePaths.Count;
        IsFitToWindow = true;
        LoadPageAt(1);
    }

    /// <summary>
    /// Updates the available preview viewport size in device-independent pixels.
    /// </summary>
    /// <param name="width">Viewport width.</param>
    /// <param name="height">Viewport height.</param>
    public void UpdateViewportSize(double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
        {
            return;
        }

        if (Math.Abs(width - _viewportWidth) < 1e-9 && Math.Abs(height - _viewportHeight) < 1e-9)
        {
            return;
        }

        _viewportWidth = width;
        _viewportHeight = height;

        if (CurrentPageBitmap is null)
        {
            return;
        }

        if (IsFitToWindow)
        {
            ApplyFitToViewport();
        }
        else
        {
            ApplyCurrentTransform();
        }
    }

    /// <summary>
    /// Zooms the preview multiplicatively around a viewport-space anchor point.
    /// </summary>
    /// <param name="wheelDeltaY">Mouse wheel vertical delta in notches.</param>
    /// <param name="anchorX">Anchor X coordinate relative to the preview canvas.</param>
    /// <param name="anchorY">Anchor Y coordinate relative to the preview canvas.</param>
    public void ZoomAtViewportPoint(double wheelDeltaY, double anchorX, double anchorY)
    {
        if (CurrentPageBitmap is null || !double.IsFinite(wheelDeltaY) || Math.Abs(wheelDeltaY) < 1e-9)
        {
            return;
        }

        double nextZoom = ClampZoomPercent(ZoomPercent * Math.Pow(WheelZoomFactor, wheelDeltaY));
        IsFitToWindow = false;
        ApplyZoomAroundAnchor(nextZoom, anchorX, anchorY);
    }

    /// <summary>
    /// Pans the preview paper card by the specified delta in device-independent pixels.
    /// </summary>
    /// <param name="deltaX">Horizontal pan delta.</param>
    /// <param name="deltaY">Vertical pan delta.</param>
    public void PanBy(double deltaX, double deltaY)
    {
        if (CurrentPageBitmap is null
            || !double.IsFinite(deltaX)
            || !double.IsFinite(deltaY)
            || (Math.Abs(deltaX) < 1e-9 && Math.Abs(deltaY) < 1e-9))
        {
            return;
        }

        IsFitToWindow = false;
        PanOffsetX += deltaX;
        PanOffsetY += deltaY;
        ApplyCurrentTransform();
    }

    /// <summary>
    /// Clears all loaded pages and resets the preview bitmap.
    /// </summary>
    public void Clear()
    {
        _pagePaths.Clear();
        TotalPages = 0;
        CurrentPageIndex = 0;
        PageDisplayText = "0 / 0";
        CanGoPrevious = false;
        CanGoNext = false;
        IsFitToWindow = false;
        ZoomPercent = 100;
        ZoomText = "100%";
        PanOffsetX = 0;
        PanOffsetY = 0;
        PaperLeft = 0;
        PaperTop = 0;
        SwapBitmap(null);
        DisplayWidth = double.NaN;
        DisplayHeight = double.NaN;
    }

    /// <summary>
    /// Disposes the active page bitmap.
    /// </summary>
    public void Dispose()
    {
        SwapBitmap(null);
    }

    [SuppressMessage("Design", "MA0045:Use 'ReadAllBytesAsync' instead of 'ReadAllBytes' and make method async", Justification = "Synchronous LoadPages and IRelayCommand pagination must load bitmap before returning.")]
    private void LoadPageAt(int oneBasedIndex)
    {
        if (oneBasedIndex < 1 || oneBasedIndex > _pagePaths.Count)
        {
            return;
        }

        string path = _pagePaths[oneBasedIndex - 1];
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            Clear();
            return;
        }

        Bitmap bitmap = DecodeBitmap(bytes);

        CurrentPageIndex = oneBasedIndex;
        PageDisplayText = string.Create(CultureInfo.InvariantCulture, $"{oneBasedIndex} / {TotalPages}");
        CanGoPrevious = oneBasedIndex > 1;
        CanGoNext = oneBasedIndex < TotalPages;
        SwapBitmap(bitmap);
        PanOffsetX = 0;
        PanOffsetY = 0;
        if (IsFitToWindow)
        {
            ApplyFitToViewport();
        }
        else
        {
            double clamped = ClampZoomPercent(ZoomPercent);
            ZoomPercent = clamped;
            ZoomText = FormatZoomText(clamped);
            ApplyCurrentTransform();
        }
    }

    private static WriteableBitmap DecodeBitmap(byte[] pngBytes)
    {
        using SKBitmap? decoded = SKBitmap.Decode(pngBytes)
            ?? throw new InvalidDataException("Unable to decode PNG page bitmap.");

        SKBitmap? converted = null;
        try
        {
            SKBitmap source = decoded;
            if (decoded.ColorType != SKColorType.Bgra8888 || decoded.AlphaType != SKAlphaType.Premul)
            {
                converted = new SKBitmap(decoded.Width, decoded.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                using var canvas = new SKCanvas(converted);
                canvas.DrawBitmap(decoded, 0, 0);
                source = converted;
            }

            var writeable = new WriteableBitmap(
                new PixelSize(source.Width, source.Height),
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Premul);

            using ILockedFramebuffer frameBuffer = writeable.Lock();
            IntPtr srcPtr = source.GetPixels();
            int bytesPerRow = Math.Min(source.RowBytes, frameBuffer.RowBytes);

            if (source.RowBytes == frameBuffer.RowBytes)
            {
                byte[] buffer = new byte[bytesPerRow * source.Height];
                Marshal.Copy(srcPtr, buffer, 0, buffer.Length);
                Marshal.Copy(buffer, 0, frameBuffer.Address, buffer.Length);
            }
            else
            {
                byte[] rowBuffer = new byte[bytesPerRow];
                for (int y = 0; y < source.Height; y++)
                {
                    Marshal.Copy(srcPtr + (y * source.RowBytes), rowBuffer, 0, bytesPerRow);
                    Marshal.Copy(rowBuffer, 0, frameBuffer.Address + (y * frameBuffer.RowBytes), bytesPerRow);
                }
            }

            return writeable;
        }
        finally
        {
            converted?.Dispose();
        }
    }

    private void SwapBitmap(Bitmap? nextBitmap)
    {
        Bitmap? previous = CurrentPageBitmap;
        CurrentPageBitmap = nextBitmap;
        previous?.Dispose();
    }

    private void GoPrevious()
    {
        if (CanGoPrevious)
        {
            LoadPageAt(CurrentPageIndex - 1);
        }
    }

    private void GoNext()
    {
        if (CanGoNext)
        {
            LoadPageAt(CurrentPageIndex + 1);
        }
    }

    private void ZoomIn()
    {
        StepZoom(ZoomStepPercent);
    }

    private void ZoomOut()
    {
        StepZoom(-ZoomStepPercent);
    }

    private void StepZoom(double deltaPercent)
    {
        if (CurrentPageBitmap is null)
        {
            return;
        }

        IsFitToWindow = false;
        double nextZoom = ClampZoomPercent(ZoomPercent + deltaPercent);
        ApplyZoomAroundAnchor(nextZoom, _viewportWidth / 2.0, _viewportHeight / 2.0);
    }

    private void FitToWindow()
    {
        IsFitToWindow = true;
        ApplyFitToViewport();
    }

    private double ClampZoomPercent(double nextZoom)
    {
        double minZoom = Math.Min(MinZoomPercent, ComputeFitZoomPercent());
        return Math.Clamp(nextZoom, minZoom, MaxZoomPercent);
    }

    private void ApplyFitToViewport()
    {
        if (CurrentPageBitmap is null)
        {
            return;
        }

        PanOffsetX = 0;
        PanOffsetY = 0;
        double fitZoom = ComputeFitZoomPercent();
        ZoomPercent = fitZoom;
        ZoomText = FormatZoomText(fitZoom);
        ApplyCurrentTransform();
    }

    private void ApplyZoomAroundAnchor(double nextZoom, double anchorX, double anchorY)
    {
        if (CurrentPageBitmap is null || Math.Abs(nextZoom - ZoomPercent) < 1e-9)
        {
            return;
        }

        double oldScale = ZoomPercent / 100.0;
        double newScale = nextZoom / 100.0;
        double sourceX = (anchorX - PaperLeft - PaperBorderThickness) / oldScale;
        double sourceY = (anchorY - PaperTop - PaperBorderThickness) / oldScale;

        ZoomPercent = nextZoom;
        ZoomText = FormatZoomText(nextZoom);

        double imageWidth = CurrentPageBitmap.PixelSize.Width * newScale;
        double imageHeight = CurrentPageBitmap.PixelSize.Height * newScale;
        DisplayWidth = imageWidth;
        DisplayHeight = imageHeight;

        if (_viewportWidth > 0 && _viewportHeight > 0)
        {
            double cardWidth = imageWidth + (PaperBorderThickness * 2.0);
            double cardHeight = imageHeight + (PaperBorderThickness * 2.0);
            double desiredLeft = anchorX - (sourceX * newScale) - PaperBorderThickness;
            double desiredTop = anchorY - (sourceY * newScale) - PaperBorderThickness;
            SetClampedPaperPosition(desiredLeft, desiredTop, cardWidth, cardHeight);
        }
    }

    private void ApplyCurrentTransform()
    {
        if (CurrentPageBitmap is null)
        {
            return;
        }

        double scale = ZoomPercent / 100.0;
        double imageWidth = CurrentPageBitmap.PixelSize.Width * scale;
        double imageHeight = CurrentPageBitmap.PixelSize.Height * scale;
        DisplayWidth = imageWidth;
        DisplayHeight = imageHeight;

        if (_viewportWidth > 0 && _viewportHeight > 0)
        {
            double cardWidth = imageWidth + (PaperBorderThickness * 2.0);
            double cardHeight = imageHeight + (PaperBorderThickness * 2.0);
            double centerLeft = (_viewportWidth - cardWidth) / 2.0;
            double centerTop = (_viewportHeight - cardHeight) / 2.0;
            SetClampedPaperPosition(centerLeft + PanOffsetX, centerTop + PanOffsetY, cardWidth, cardHeight);
        }
    }

    private void SetClampedPaperPosition(double desiredLeft, double desiredTop, double cardWidth, double cardHeight)
    {
        double clampedLeft = ClampAxis(desiredLeft, cardWidth, _viewportWidth);
        double clampedTop = ClampAxis(desiredTop, cardHeight, _viewportHeight);
        PaperLeft = clampedLeft;
        PaperTop = clampedTop;
        PanOffsetX = clampedLeft - ((_viewportWidth - cardWidth) / 2.0);
        PanOffsetY = clampedTop - ((_viewportHeight - cardHeight) / 2.0);
    }

    private static double ClampAxis(double desiredStart, double cardLength, double viewportLength)
    {
        double minVisible = Math.Min(MinVisiblePaperPixels, Math.Min(cardLength, viewportLength));
        double minStart = minVisible - cardLength;
        double maxStart = viewportLength - minVisible;
        return Math.Clamp(desiredStart, minStart, maxStart);
    }

    private double ComputeFitZoomPercent()
    {
        if (CurrentPageBitmap is null || _viewportWidth <= 0 || _viewportHeight <= 0)
        {
            return 100;
        }

        double chrome = (FitViewportPadding + PaperBorderThickness) * 2.0;
        double availableWidth = Math.Max(1.0, _viewportWidth - chrome);
        double availableHeight = Math.Max(1.0, _viewportHeight - chrome);
        double scaleX = availableWidth / CurrentPageBitmap.PixelSize.Width;
        double scaleY = availableHeight / CurrentPageBitmap.PixelSize.Height;
        double fitScale = Math.Min(1.0, Math.Min(scaleX, scaleY));
        return Math.Clamp(fitScale * 100.0, MinFitZoomPercent, MaxZoomPercent);
    }

    private static string FormatZoomText(double zoomPercent)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Round(zoomPercent)}%");
    }
}
