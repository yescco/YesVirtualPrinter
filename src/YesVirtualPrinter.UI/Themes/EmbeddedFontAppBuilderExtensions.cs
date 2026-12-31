using Avalonia;
using Avalonia.Media;

namespace YesVirtualPrinter.UI.Themes;

/// <summary>
/// Extension methods for registering bundled application fonts with Avalonia.
/// </summary>
public static class EmbeddedFontAppBuilderExtensions
{
    private static readonly UnicodeRange CjkFallbackRange = UnicodeRange.Parse(
        "U+2E80-2EFF, U+3000-303F, U+3200-32FF, U+3400-4DBF, U+4E00-9FFF, U+F900-FAFF, U+FE30-FE4F, U+FF00-FFEF, U+20000-2A6DF");

    /// <summary>
    /// Registers bundled Roboto, Roboto Mono, and Noto Sans SC fonts as the default UI font family and CJK fallback.
    /// </summary>
    /// <param name="builder">The Avalonia <see cref="AppBuilder"/> to configure.</param>
    /// <returns>The configured <see cref="AppBuilder"/>.</returns>
    public static AppBuilder UseEmbeddedFonts(this AppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder
            .With(new FontManagerOptions
            {
                DefaultFamilyName = EmbeddedAppFontCollection.UiFontFamily,
                FontFallbacks =
                [
                    new FontFallback
                    {
                        FontFamily = new FontFamily(EmbeddedAppFontCollection.CjkFallbackFontFamily),
                        UnicodeRange = CjkFallbackRange,
                    },
                ],
            })
            .ConfigureFonts(static fontManager =>
                fontManager.AddFontCollection(new EmbeddedAppFontCollection()));
    }
}
