using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Configurable rendering parameters attached to a <see cref="PrintJob"/>.
/// </summary>
public sealed record RenderParameters
{
    /// <summary>
    /// Gets the target dots-per-inch resolution.
    /// </summary>
    public int Dpi { get; init; } = 203;

    /// <summary>
    /// Gets the optional ZPL label width override in inches.
    /// </summary>
    public double? ZplWidthInches { get; init; }

    /// <summary>
    /// Gets the optional ZPL label height override in inches.
    /// </summary>
    public double? ZplHeightInches { get; init; }

    /// <summary>
    /// Gets the ESC/POS receipt paper width in millimeters (<c>80</c> or <c>58</c>).
    /// </summary>
    public int EscPosPaperWidthMm { get; init; } = 80;

    /// <summary>
    /// Gets the text encoding name used for receipt/text rendering (e.g., <c>GB18030</c> or <c>UTF-8</c>).
    /// </summary>
    public string TextEncodingName { get; init; } = "GB18030";

    /// <summary>
    /// Gets the optional CPCL canvas width override in dots.
    /// </summary>
    public int? CpclWidthDotsOverride { get; init; }

    /// <summary>
    /// Creates default <see cref="RenderParameters"/> for the specified protocol and settings.
    /// </summary>
    /// <param name="protocol">The detected print protocol.</param>
    /// <param name="settings">The application settings providing protocol defaults.</param>
    /// <returns>A configured <see cref="RenderParameters"/> instance.</returns>
    public static RenderParameters ForProtocolDefaults(DetectedProtocol protocol, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        int dpi = protocol switch
        {
            DetectedProtocol.PostScript => Math.Clamp(settings.DefaultPostScriptDpi, 72, 600),
            DetectedProtocol.Zpl => settings.DefaultZplDpmm switch
            {
                6 => 152,
                8 => 203,
                12 => 300,
                24 => 600,
                _ => 203,
            },
            _ => 203,
        };

        int paperWidthMm = settings.DefaultEscPosPaperWidthMm == 58 ? 58 : 80;
        string encodingName = string.IsNullOrWhiteSpace(settings.DefaultTextEncodingName)
            ? "GB18030"
            : settings.DefaultTextEncodingName;

        return new RenderParameters
        {
            Dpi = dpi,
            EscPosPaperWidthMm = paperWidthMm,
            TextEncodingName = encodingName,
        };
    }
}
