namespace YesVirtualPrinter.Core.Commands;

/// <summary>
/// Validated and normalized arguments for bundled Ghostscript <c>--render-ps</c> execution.
/// </summary>
/// <param name="InputPrnPath">Normalized full path to the input PostScript <c>.prn</c> file.</param>
/// <param name="OutputPattern">Validated output PNG file path pattern.</param>
/// <param name="GhostscriptSwitches">Normalized Ghostscript switches including mandatory safety flags and input file path.</param>
public sealed record RenderPsArguments(
    string InputPrnPath,
    string OutputPattern,
    IReadOnlyList<string> GhostscriptSwitches);
