using Avalonia.Media;
using Avalonia.Media.Fonts;
using YesVirtualPrinter.Core.Rendering;

namespace YesVirtualPrinter.UI.Themes;

/// <summary>
/// Avalonia font collection exposing the bundled Roboto, Roboto Mono, and Noto Sans SC fonts
/// embedded inside <c>YesVirtualPrinter.Core</c>.
/// </summary>
public sealed class EmbeddedAppFontCollection : FontCollectionBase
{
    /// <summary>Font collection URI prefix used by Avalonia font references.</summary>
    public static readonly Uri CollectionUri = new("fonts:YesVirtualPrinter");

    /// <summary>Composite UI font family string binding embedded Roboto with embedded Noto Sans SC fallback.</summary>
    public const string UiFontFamily = "fonts:YesVirtualPrinter#Roboto, fonts:YesVirtualPrinter#Noto Sans SC";

    /// <summary>Composite monospace font family string binding embedded Roboto Mono with embedded Noto Sans SC fallback.</summary>
    public const string MonoFontFamily = "fonts:YesVirtualPrinter#Roboto Mono, fonts:YesVirtualPrinter#Noto Sans SC";

    /// <summary>Embedded Simplified Chinese fallback font family string.</summary>
    public const string CjkFallbackFontFamily = "fonts:YesVirtualPrinter#Noto Sans SC";

    /// <summary>
    /// Initializes a new instance of the <see cref="EmbeddedAppFontCollection"/> class and registers all bundled weights.
    /// </summary>
    public EmbeddedAppFontCollection()
    {
        foreach (string resourceName in EmbeddedFontCatalog.AllResourceNames)
        {
            using Stream stream = EmbeddedFontCatalog.OpenFontStream(resourceName);
            if (!TryAddGlyphTypeface(stream, out GlyphTypeface? glyphTypeface) || glyphTypeface is null)
            {
                throw new InvalidOperationException($"Failed to register embedded font resource '{resourceName}' in Avalonia FontCollection.");
            }
        }
    }

    /// <inheritdoc />
    public override Uri Key => CollectionUri;
}
