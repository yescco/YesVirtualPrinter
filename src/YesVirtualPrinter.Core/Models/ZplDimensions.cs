using System.Runtime.InteropServices;

namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Resolved ZPL physical dimensions and print density for Labelary rendering.
/// </summary>
/// <param name="Dpmm">Dots per millimeter (6, 8, 12, or 24).</param>
/// <param name="WidthInches">Clamped label width in inches.</param>
/// <param name="HeightInches">Clamped label height in inches.</param>
[StructLayout(LayoutKind.Auto)]
public readonly record struct ZplDimensions(
    int Dpmm,
    double WidthInches,
    double HeightInches);
