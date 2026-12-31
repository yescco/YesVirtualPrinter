namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Supported print stream protocols detected by the protocol sniffer.
/// </summary>
public enum DetectedProtocol
{
    /// <summary>
    /// PostScript print stream (including UEL/PJL-wrapped PostScript).
    /// </summary>
    PostScript = 0,

    /// <summary>
    /// Zebra Programming Language (ZPL).
    /// </summary>
    Zpl = 1,

    /// <summary>
    /// Epson Standard Code for Point of Sale (ESC/POS).
    /// </summary>
    EscPos = 2,

    /// <summary>
    /// Comtec Printer Control Language (CPCL).
    /// </summary>
    Cpcl = 3,

    /// <summary>
    /// Fallback plain-text payload when no structured print protocol matches.
    /// </summary>
    PlainText = 4,
}
