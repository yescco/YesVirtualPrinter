using Avalonia.Controls;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.UI.Views;

/// <summary>
/// Main desktop workbench window for Yes Virtual Printer.
/// </summary>
public partial class MainWindow : Window
{
    private const double SplitterThickness = 4.0;
    private const double LeftPaneMinWidth = 210.0;
    private const double LeftPaneMaxWidth = 380.0;
    private const double PreviewPaneMinWidth = 340.0;
    private const double RightPaneMinWidth = 300.0;
    private const double RightPaneMaxWidth = 500.0;
    private const double ReRenderPaneMinHeight = 120.0;
    private const double RawPayloadPaneMinHeight = 160.0;

    /// <summary>
    /// Initializes a new instance of the <see cref="MainWindow"/> class.
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();
        WorkbenchBodyGrid.SizeChanged += OnWorkbenchBodyGridSizeChanged;
        RightInspectorGrid.SizeChanged += OnRightInspectorGridSizeChanged;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MainWindow"/> class with its view model.
    /// </summary>
    /// <param name="viewModel">Main workbench view model.</param>
    public MainWindow(MainWindowViewModel viewModel)
        : this()
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        DataContext = viewModel;
    }

    private void OnWorkbenchBodyGridSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        ClampWorkbenchColumns(e.NewSize.Width);
    }

    private void OnRightInspectorGridSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        ClampInspectorRows(e.NewSize.Height);
    }

    private void ClampWorkbenchColumns(double availableWidth)
    {
        if (availableWidth <= 0 || WorkbenchBodyGrid.ColumnDefinitions.Count < 5)
        {
            return;
        }

        ColumnDefinition leftCol = WorkbenchBodyGrid.ColumnDefinitions[0];
        ColumnDefinition rightCol = WorkbenchBodyGrid.ColumnDefinitions[4];

        if (!leftCol.Width.IsAbsolute && !rightCol.Width.IsAbsolute)
        {
            return;
        }

        double maxSideWidth = Math.Max(
            LeftPaneMinWidth + RightPaneMinWidth,
            availableWidth - (2.0 * SplitterThickness) - PreviewPaneMinWidth);

        double leftWidth = leftCol.Width.IsAbsolute
            ? Math.Clamp(leftCol.Width.Value, LeftPaneMinWidth, LeftPaneMaxWidth)
            : LeftPaneMinWidth;
        double rightWidth = rightCol.Width.IsAbsolute
            ? Math.Clamp(rightCol.Width.Value, RightPaneMinWidth, RightPaneMaxWidth)
            : RightPaneMinWidth;

        double totalSide = leftWidth + rightWidth;
        if (totalSide <= maxSideWidth)
        {
            return;
        }

        double excess = totalSide - maxSideWidth;
        double reducibleLeft = leftCol.Width.IsAbsolute ? Math.Max(0.0, leftWidth - LeftPaneMinWidth) : 0.0;
        double reducibleRight = rightCol.Width.IsAbsolute ? Math.Max(0.0, rightWidth - RightPaneMinWidth) : 0.0;
        double totalReducible = reducibleLeft + reducibleRight;
        if (totalReducible <= 0.0)
        {
            return;
        }

        double take = Math.Min(excess, totalReducible);
        double takeLeft = take * (reducibleLeft / totalReducible);
        double takeRight = take - takeLeft;

        if (leftCol.Width.IsAbsolute && takeLeft > 0.0)
        {
            double clampedLeft = Math.Max(LeftPaneMinWidth, Math.Floor(leftWidth - takeLeft));
            leftCol.Width = new GridLength(clampedLeft, GridUnitType.Pixel);
        }

        if (rightCol.Width.IsAbsolute && takeRight > 0.0)
        {
            double clampedRight = Math.Max(RightPaneMinWidth, Math.Floor(rightWidth - takeRight));
            rightCol.Width = new GridLength(clampedRight, GridUnitType.Pixel);
        }
    }

    private void ClampInspectorRows(double availableHeight)
    {
        if (availableHeight <= 0 || RightInspectorGrid.RowDefinitions.Count < 3)
        {
            return;
        }

        RowDefinition topRow = RightInspectorGrid.RowDefinitions[0];
        if (!topRow.Height.IsAbsolute)
        {
            return;
        }

        double maxTopHeight = Math.Max(
            ReRenderPaneMinHeight,
            Math.Floor(availableHeight - SplitterThickness - RawPayloadPaneMinHeight));

        if (topRow.Height.Value > maxTopHeight)
        {
            topRow.Height = new GridLength(maxTopHeight, GridUnitType.Pixel);
        }
    }
}
