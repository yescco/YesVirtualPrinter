using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;
using Shouldly;
using Xunit;
using YesVirtualPrinter.UI.Themes;

namespace YesVirtualPrinter.UI.ComponentTests.Themes;

public sealed class EmbeddedFontsTests
{
    [AvaloniaFact]
    public void FontManager_ResolvesEmbeddedRobotoRobotoMonoAndNotoSansScWeights()
    {
        FontManager fontManager = FontManager.Current;

        AssertEmbeddedTypeface(fontManager, "fonts:YesVirtualPrinter#Roboto", FontWeight.Normal, "Roboto", 'A');
        AssertEmbeddedTypeface(fontManager, "fonts:YesVirtualPrinter#Roboto", FontWeight.Medium, "Roboto", 'A');
        AssertEmbeddedTypeface(fontManager, "fonts:YesVirtualPrinter#Roboto", FontWeight.Bold, "Roboto", 'A');

        AssertEmbeddedTypeface(fontManager, "fonts:YesVirtualPrinter#Roboto Mono", FontWeight.Normal, "Roboto Mono", 'A');
        AssertEmbeddedTypeface(fontManager, "fonts:YesVirtualPrinter#Roboto Mono", FontWeight.Medium, "Roboto Mono", 'A');
        AssertEmbeddedTypeface(fontManager, "fonts:YesVirtualPrinter#Roboto Mono", FontWeight.Bold, "Roboto Mono", 'A');

        AssertEmbeddedTypeface(fontManager, "fonts:YesVirtualPrinter#Noto Sans SC", FontWeight.Normal, "Noto Sans SC", '中');
        AssertEmbeddedTypeface(fontManager, "fonts:YesVirtualPrinter#Noto Sans SC", FontWeight.Bold, "Noto Sans SC", '中');
    }

    [AvaloniaFact]
    public void FontManager_CompositeFonts_MatchLatinAndCjkToEmbeddedFamilies()
    {
        const string sample = "ORDER 测试";
        FontManager fontManager = FontManager.Current;
        var uiFamily = FontFamily.Parse(EmbeddedAppFontCollection.UiFontFamily);
        var monoFamily = FontFamily.Parse(EmbeddedAppFontCollection.MonoFontFamily);

        using (var uiLayout = new TextLayout(sample, new Typeface(uiFamily), 14, Brushes.White))
        {
            List<ShapedTextRun> uiRuns = [.. uiLayout.TextLines.SelectMany(static l => l.TextRuns).OfType<ShapedTextRun>()];
            ShapedTextRun latinRun = uiRuns.Single(static r => r.Text.Span.Contains("ORDER", StringComparison.Ordinal));
            ShapedTextRun cjkRun = uiRuns.Single(static r => r.Text.Span.Contains("测试", StringComparison.Ordinal));

            latinRun.GlyphRun.GlyphTypeface.FamilyName.ShouldContain("Roboto");
            latinRun.GlyphRun.GlyphTypeface.FamilyName.ShouldNotContain("Mono");
            cjkRun.GlyphRun.GlyphTypeface.FamilyName.ShouldContain("Noto Sans SC");
        }

        using (var monoLayout = new TextLayout(sample, new Typeface(monoFamily), 14, Brushes.White))
        {
            List<ShapedTextRun> monoRuns = [.. monoLayout.TextLines.SelectMany(static l => l.TextRuns).OfType<ShapedTextRun>()];
            ShapedTextRun latinRun = monoRuns.Single(static r => r.Text.Span.Contains("ORDER", StringComparison.Ordinal));
            ShapedTextRun cjkRun = monoRuns.Single(static r => r.Text.Span.Contains("测试", StringComparison.Ordinal));

            latinRun.GlyphRun.GlyphTypeface.FamilyName.ShouldContain("Roboto Mono");
            cjkRun.GlyphRun.GlyphTypeface.FamilyName.ShouldContain("Noto Sans SC");
        }

        fontManager.TryMatchCharacter(
            '中',
            FontStyle.Normal,
            FontWeight.Normal,
            FontStretch.Normal,
            uiFamily,
            CultureInfo.InvariantCulture,
            out Typeface uiCjk).ShouldBeTrue();
        uiCjk.FontFamily.Name.ShouldContain("Noto Sans SC");

        fontManager.TryMatchCharacter(
            '中',
            FontStyle.Normal,
            FontWeight.Normal,
            FontStretch.Normal,
            monoFamily,
            CultureInfo.InvariantCulture,
            out Typeface monoCjk).ShouldBeTrue();
        monoCjk.FontFamily.Name.ShouldContain("Noto Sans SC");
    }

    [AvaloniaFact]
    public void WorkbenchTheme_FontResources_PointToEmbeddedFontCollection()
    {
        Application app = Application.Current.ShouldNotBeNull();

        app.TryFindResource("WbFontUi", ThemeVariant.Dark, out object? uiResource).ShouldBeTrue();
        var uiFont = uiResource.ShouldBeOfType<FontFamily>();
        uiFont.ToString().ShouldContain("fonts:YesVirtualPrinter");
        uiFont.ToString().ShouldContain("Roboto");
        uiFont.ToString().ShouldContain("Noto Sans SC");

        app.TryFindResource("WbFontMono", ThemeVariant.Dark, out object? monoResource).ShouldBeTrue();
        var monoFont = monoResource.ShouldBeOfType<FontFamily>();
        monoFont.ToString().ShouldContain("fonts:YesVirtualPrinter");
        monoFont.ToString().ShouldContain("Roboto Mono");
        monoFont.ToString().ShouldContain("Noto Sans SC");
    }

    private static void AssertEmbeddedTypeface(
        FontManager fontManager,
        string familyUri,
        FontWeight weight,
        string expectedNameFragment,
        int requiredCodepoint)
    {
        var typeface = new Typeface(FontFamily.Parse(familyUri), FontStyle.Normal, weight);
        fontManager.TryGetGlyphTypeface(typeface, out GlyphTypeface? glyphTypeface).ShouldBeTrue(
            $"Expected FontManager to resolve '{familyUri}' ({weight}).");

        glyphTypeface.ShouldNotBeNull();
        glyphTypeface.FamilyName.ShouldContain(expectedNameFragment);
        glyphTypeface.CharacterToGlyphMap.TryGetGlyph(requiredCodepoint, out ushort glyphIndex).ShouldBeTrue(
            $"Expected '{familyUri}' ({weight}) to contain codepoint U+{requiredCodepoint:X4}.");
        glyphIndex.ShouldNotBe((ushort)0);
    }
}
