using System.Text;
using SkiaSharp;

namespace YesVirtualPrinter.Core.Rendering;

/// <summary>
/// Provides codepage encoding resolution (including <c>GB18030</c>) and embedded Roboto / Roboto Mono / Noto Sans SC Skia typefaces.
/// </summary>
public static class FontFallbackProvider
{
    private static readonly int EncodingProviderInitialized = InitializeCodePages();
    private static readonly Lazy<SKTypeface> RegularUiTypeface = new(static () => EmbeddedFontCatalog.LoadSkiaTypeface(EmbeddedFontCatalog.RobotoRegularResource));
    private static readonly Lazy<SKTypeface> BoldUiTypeface = new(static () => EmbeddedFontCatalog.LoadSkiaTypeface(EmbeddedFontCatalog.RobotoBoldResource));
    private static readonly Lazy<SKTypeface> RegularMonoTypeface = new(static () => EmbeddedFontCatalog.LoadSkiaTypeface(EmbeddedFontCatalog.RobotoMonoRegularResource));
    private static readonly Lazy<SKTypeface> BoldMonoTypeface = new(static () => EmbeddedFontCatalog.LoadSkiaTypeface(EmbeddedFontCatalog.RobotoMonoBoldResource));
    private static readonly Lazy<SKTypeface> RegularCjkTypeface = new(static () => EmbeddedFontCatalog.LoadSkiaTypeface(EmbeddedFontCatalog.NotoSansScRegularResource));
    private static readonly Lazy<SKTypeface> BoldCjkTypeface = new(static () => EmbeddedFontCatalog.LoadSkiaTypeface(EmbeddedFontCatalog.NotoSansScBoldResource));

    private enum GlyphSource
    {
        Primary,
        Cjk,
        System,
    }

    /// <summary>
    /// Resolves a <see cref="Encoding"/> by name (defaulting to <c>GB18030</c> or <c>UTF-8</c>).
    /// </summary>
    /// <param name="encodingName">Encoding name such as <c>GB18030</c> or <c>UTF-8</c>.</param>
    /// <returns>The resolved <see cref="Encoding"/>.</returns>
    public static Encoding ResolveEncoding(string? encodingName)
    {
        _ = EncodingProviderInitialized;

        if (string.IsNullOrWhiteSpace(encodingName))
        {
            return Encoding.UTF8;
        }

        try
        {
            return Encoding.GetEncoding(encodingName.Trim());
        }
        catch (ArgumentException)
        {
            return Encoding.UTF8;
        }
    }

    /// <summary>
    /// Gets the cached primary embedded <see cref="SKTypeface"/> (Roboto or Roboto Mono).
    /// </summary>
    /// <param name="bold">Whether a bold font style is requested.</param>
    /// <param name="monospace">Whether a monospace font family is preferred.</param>
    /// <returns>A matching embedded <see cref="SKTypeface"/>.</returns>
    public static SKTypeface GetTypeface(bool bold = false, bool monospace = false)
    {
        if (monospace)
        {
            return bold ? BoldMonoTypeface.Value : RegularMonoTypeface.Value;
        }

        return bold ? BoldUiTypeface.Value : RegularUiTypeface.Value;
    }

    /// <summary>
    /// Gets the cached embedded Simplified Chinese <see cref="SKTypeface"/> (Noto Sans SC).
    /// </summary>
    /// <param name="bold">Whether a bold font style is requested.</param>
    /// <returns>The embedded Noto Sans SC <see cref="SKTypeface"/>.</returns>
    public static SKTypeface GetCjkTypeface(bool bold = false)
        => bold ? BoldCjkTypeface.Value : RegularCjkTypeface.Value;

    /// <summary>
    /// Draws a line of text using embedded Roboto / Roboto Mono, falling back to embedded Noto Sans SC and then system fonts.
    /// </summary>
    /// <param name="canvas">Target Skia canvas.</param>
    /// <param name="text">Text string to draw.</param>
    /// <param name="x">Start X coordinate.</param>
    /// <param name="baselineY">Baseline Y coordinate.</param>
    /// <param name="fontSize">Font size in pixels.</param>
    /// <param name="color">Foreground text color.</param>
    /// <param name="bold">Whether bold styling is enabled.</param>
    /// <param name="monospace">Whether monospace styling is preferred.</param>
    public static void DrawText(
        SKCanvas canvas,
        string text,
        float x,
        float baselineY,
        float fontSize,
        SKColor color,
        bool bold = false,
        bool monospace = false)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        SKTypeface primaryTypeface = GetTypeface(bold, monospace);
        using var primaryFont = new SKFont(primaryTypeface, fontSize);
        using var paint = new SKPaint
        {
            Color = color,
            IsAntialias = true,
        };

        if (!ContainsUnsupportedGlyphs(primaryFont, text))
        {
            canvas.DrawText(text, x, baselineY, SKTextAlign.Left, primaryFont, paint);
            return;
        }

        using var cjkFont = new SKFont(GetCjkTypeface(bold), fontSize);
        DrawWithRunFallback(canvas, text, x, baselineY, fontSize, paint, bold, primaryFont, cjkFont);
    }

    /// <summary>
    /// Measures the rendered pixel width of <paramref name="text"/> using the same run-grouped fallback chain as <see cref="DrawText"/>.
    /// </summary>
    /// <param name="text">Text to measure.</param>
    /// <param name="fontSize">Font size in pixels.</param>
    /// <param name="bold">Whether bold styling is enabled.</param>
    /// <param name="monospace">Whether monospace styling is preferred.</param>
    /// <returns>Measured width in pixels.</returns>
    public static float MeasureTextWidth(
        string text,
        float fontSize,
        bool bold = false,
        bool monospace = false)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0f;
        }

        SKTypeface primaryTypeface = GetTypeface(bold, monospace);
        using var primaryFont = new SKFont(primaryTypeface, fontSize);
        if (!ContainsUnsupportedGlyphs(primaryFont, text))
        {
            return primaryFont.MeasureText(text);
        }

        using var cjkFont = new SKFont(GetCjkTypeface(bold), fontSize);
        return MeasureWithRunFallback(text, fontSize, bold, primaryFont, cjkFont);
    }

    private static int InitializeCodePages()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return 1;
    }

    private static bool ContainsUnsupportedGlyphs(SKFont font, string text)
        => text.EnumerateRunes().Any(rune =>
            !char.IsControl((char)Math.Min(rune.Value, char.MaxValue))
            && !font.ContainsGlyph(rune.Value));

    private static GlyphSource ResolveGlyphSource(Rune rune, SKFont primaryFont, SKFont cjkFont)
    {
        if (char.IsControl((char)Math.Min(rune.Value, char.MaxValue)) || primaryFont.ContainsGlyph(rune.Value))
        {
            return GlyphSource.Primary;
        }

        if (cjkFont.ContainsGlyph(rune.Value))
        {
            return GlyphSource.Cjk;
        }

        return GlyphSource.System;
    }

    private static void DrawWithRunFallback(
        SKCanvas canvas,
        string text,
        float x,
        float baselineY,
        float fontSize,
        SKPaint paint,
        bool bold,
        SKFont primaryFont,
        SKFont cjkFont)
    {
        SKFontStyle style = bold ? SKFontStyle.Bold : SKFontStyle.Normal;
        float cursorX = x;
        var runBuffer = new StringBuilder();
        GlyphSource currentSource = GlyphSource.Primary;

        foreach (Rune rune in text.EnumerateRunes())
        {
            GlyphSource source = ResolveGlyphSource(rune, primaryFont, cjkFont);
            if (source == GlyphSource.System)
            {
                cursorX += FlushDrawRun(canvas, runBuffer, currentSource, cursorX, baselineY, paint, primaryFont, cjkFont);
                cursorX += DrawSystemFallbackRune(canvas, rune, cursorX, baselineY, fontSize, style, paint, primaryFont);
                continue;
            }

            if (runBuffer.Length > 0 && source != currentSource)
            {
                cursorX += FlushDrawRun(canvas, runBuffer, currentSource, cursorX, baselineY, paint, primaryFont, cjkFont);
            }

            currentSource = source;
            runBuffer.Append(rune.ToString());
        }

        _ = FlushDrawRun(canvas, runBuffer, currentSource, cursorX, baselineY, paint, primaryFont, cjkFont);
    }

    private static float FlushDrawRun(
        SKCanvas canvas,
        StringBuilder runBuffer,
        GlyphSource source,
        float cursorX,
        float baselineY,
        SKPaint paint,
        SKFont primaryFont,
        SKFont cjkFont)
    {
        if (runBuffer.Length == 0)
        {
            return 0f;
        }

        string segment = runBuffer.ToString();
        runBuffer.Clear();
        SKFont font = source == GlyphSource.Cjk ? cjkFont : primaryFont;
        canvas.DrawText(segment, cursorX, baselineY, SKTextAlign.Left, font, paint);
        return font.MeasureText(segment);
    }

    private static float DrawSystemFallbackRune(
        SKCanvas canvas,
        Rune rune,
        float cursorX,
        float baselineY,
        float fontSize,
        SKFontStyle style,
        SKPaint paint,
        SKFont primaryFont)
    {
        string segment = rune.ToString();
        using SKTypeface? matched = SKFontManager.Default.MatchCharacter(null, style, null, rune.Value);
        if (matched is not null)
        {
            using var fallbackFont = new SKFont(matched, fontSize);
            canvas.DrawText(segment, cursorX, baselineY, SKTextAlign.Left, fallbackFont, paint);
            return fallbackFont.MeasureText(segment);
        }

        canvas.DrawText(segment, cursorX, baselineY, SKTextAlign.Left, primaryFont, paint);
        return primaryFont.MeasureText(segment);
    }

    private static float MeasureWithRunFallback(
        string text,
        float fontSize,
        bool bold,
        SKFont primaryFont,
        SKFont cjkFont)
    {
        SKFontStyle style = bold ? SKFontStyle.Bold : SKFontStyle.Normal;
        float totalWidth = 0f;
        var runBuffer = new StringBuilder();
        GlyphSource currentSource = GlyphSource.Primary;

        foreach (Rune rune in text.EnumerateRunes())
        {
            GlyphSource source = ResolveGlyphSource(rune, primaryFont, cjkFont);
            if (source == GlyphSource.System)
            {
                totalWidth += FlushMeasureRun(runBuffer, currentSource, primaryFont, cjkFont);
                totalWidth += MeasureSystemFallbackRune(rune, fontSize, style, primaryFont);
                continue;
            }

            if (runBuffer.Length > 0 && source != currentSource)
            {
                totalWidth += FlushMeasureRun(runBuffer, currentSource, primaryFont, cjkFont);
            }

            currentSource = source;
            runBuffer.Append(rune.ToString());
        }

        totalWidth += FlushMeasureRun(runBuffer, currentSource, primaryFont, cjkFont);
        return totalWidth;
    }

    private static float FlushMeasureRun(
        StringBuilder runBuffer,
        GlyphSource source,
        SKFont primaryFont,
        SKFont cjkFont)
    {
        if (runBuffer.Length == 0)
        {
            return 0f;
        }

        string segment = runBuffer.ToString();
        runBuffer.Clear();
        SKFont font = source == GlyphSource.Cjk ? cjkFont : primaryFont;
        return font.MeasureText(segment);
    }

    private static float MeasureSystemFallbackRune(
        Rune rune,
        float fontSize,
        SKFontStyle style,
        SKFont primaryFont)
    {
        string segment = rune.ToString();
        using SKTypeface? matched = SKFontManager.Default.MatchCharacter(null, style, null, rune.Value);
        if (matched is not null)
        {
            using var fallbackFont = new SKFont(matched, fontSize);
            return fallbackFont.MeasureText(segment);
        }

        return primaryFont.MeasureText(segment);
    }
}
