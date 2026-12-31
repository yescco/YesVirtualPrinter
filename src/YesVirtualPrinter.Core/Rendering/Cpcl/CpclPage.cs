namespace YesVirtualPrinter.Core.Rendering.Cpcl;

/// <summary>
/// Represents a single parsed CPCL label page.
/// </summary>
/// <param name="WidthDots">Page width in dots.</param>
/// <param name="HeightDots">Page height in dots.</param>
/// <param name="Commands">Ordered drawing commands belonging to this page.</param>
public sealed record CpclPage(
    int WidthDots,
    int HeightDots,
    IReadOnlyList<CpclCommand> Commands);
