using SkiaSharp;

namespace YesVirtualPrinter.Core.Rendering;

/// <summary>
/// Provides access to the bundled Google Fonts embedded within <c>YesVirtualPrinter.Core</c>.
/// </summary>
public static class EmbeddedFontCatalog
{
    /// <summary>Embedded manifest resource name for Roboto Regular.</summary>
    public const string RobotoRegularResource = "YesVirtualPrinter.Core.Assets.Fonts.Roboto-Regular.ttf";

    /// <summary>Embedded manifest resource name for Roboto Medium.</summary>
    public const string RobotoMediumResource = "YesVirtualPrinter.Core.Assets.Fonts.Roboto-Medium.ttf";

    /// <summary>Embedded manifest resource name for Roboto Bold.</summary>
    public const string RobotoBoldResource = "YesVirtualPrinter.Core.Assets.Fonts.Roboto-Bold.ttf";

    /// <summary>Embedded manifest resource name for Roboto Mono Regular.</summary>
    public const string RobotoMonoRegularResource = "YesVirtualPrinter.Core.Assets.Fonts.RobotoMono-Regular.ttf";

    /// <summary>Embedded manifest resource name for Roboto Mono Medium.</summary>
    public const string RobotoMonoMediumResource = "YesVirtualPrinter.Core.Assets.Fonts.RobotoMono-Medium.ttf";

    /// <summary>Embedded manifest resource name for Roboto Mono Bold.</summary>
    public const string RobotoMonoBoldResource = "YesVirtualPrinter.Core.Assets.Fonts.RobotoMono-Bold.ttf";

    /// <summary>Embedded manifest resource name for Noto Sans SC Regular.</summary>
    public const string NotoSansScRegularResource = "YesVirtualPrinter.Core.Assets.Fonts.NotoSansSC-Regular.otf";

    /// <summary>Embedded manifest resource name for Noto Sans SC Bold.</summary>
    public const string NotoSansScBoldResource = "YesVirtualPrinter.Core.Assets.Fonts.NotoSansSC-Bold.otf";

    /// <summary>
    /// Gets the ordered list of all embedded font manifest resource names.
    /// </summary>
    public static IReadOnlyList<string> AllResourceNames { get; } =
    [
        RobotoRegularResource,
        RobotoMediumResource,
        RobotoBoldResource,
        RobotoMonoRegularResource,
        RobotoMonoMediumResource,
        RobotoMonoBoldResource,
        NotoSansScRegularResource,
        NotoSansScBoldResource,
    ];

    /// <summary>
    /// Opens a readable stream for the specified embedded font resource.
    /// </summary>
    /// <param name="resourceName">Manifest resource name from <see cref="AllResourceNames"/>.</param>
    /// <returns>A readable stream containing the font file bytes.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the resource is not found in the Core assembly.</exception>
    public static Stream OpenFontStream(string resourceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceName);

        return typeof(EmbeddedFontCatalog).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded font resource '{resourceName}' was not found.");
    }

    /// <summary>
    /// Loads a SkiaSharp <see cref="SKTypeface"/> from the specified embedded font resource.
    /// </summary>
    /// <param name="resourceName">Manifest resource name from <see cref="AllResourceNames"/>.</param>
    /// <returns>The loaded <see cref="SKTypeface"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the font resource cannot be read or decoded.</exception>
    public static SKTypeface LoadSkiaTypeface(string resourceName)
    {
        using Stream stream = OpenFontStream(resourceName);
        using SKData data = SKData.Create(stream)
            ?? throw new InvalidOperationException($"Failed to read embedded font resource '{resourceName}'.");

        return SKTypeface.FromData(data)
            ?? throw new InvalidOperationException($"Failed to decode embedded Skia typeface '{resourceName}'.");
    }
}
