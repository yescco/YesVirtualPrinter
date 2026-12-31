using Shouldly;
using SkiaSharp;
using Xunit;
using YesVirtualPrinter.Core.Rendering;

namespace YesVirtualPrinter.Core.UnitTests.Rendering;

public sealed class EmbeddedFontProviderTests
{
    [Fact]
    public void EmbeddedFontCatalog_LoadsAllEightBundledFonts()
    {
        EmbeddedFontCatalog.AllResourceNames.Count.ShouldBe(8);

        foreach (string resourceName in EmbeddedFontCatalog.AllResourceNames)
        {
            using Stream stream = EmbeddedFontCatalog.OpenFontStream(resourceName);
            stream.Length.ShouldBeGreaterThan(102_400, $"Expected embedded font '{resourceName}' to exceed 100 KB.");

            using SKTypeface typeface = EmbeddedFontCatalog.LoadSkiaTypeface(resourceName);
            typeface.GlyphCount.ShouldBeGreaterThan(100);
        }
    }

    [Fact]
    public void FontFallbackProvider_ResolvesEmbeddedRobotoRobotoMonoAndNotoSansSc()
    {
        SKTypeface uiRegular = FontFallbackProvider.GetTypeface(bold: false, monospace: false);
        SKTypeface uiBold = FontFallbackProvider.GetTypeface(bold: true, monospace: false);
        SKTypeface monoRegular = FontFallbackProvider.GetTypeface(bold: false, monospace: true);
        SKTypeface monoBold = FontFallbackProvider.GetTypeface(bold: true, monospace: true);
        SKTypeface cjkRegular = FontFallbackProvider.GetCjkTypeface(bold: false);
        SKTypeface cjkBold = FontFallbackProvider.GetCjkTypeface(bold: true);

        uiRegular.FamilyName.ShouldContain("Roboto");
        uiBold.FamilyName.ShouldContain("Roboto");
        uiBold.FontWeight.ShouldBeGreaterThanOrEqualTo(600);

        monoRegular.FamilyName.ShouldContain("Roboto Mono");
        monoBold.FamilyName.ShouldContain("Roboto Mono");
        monoBold.FontWeight.ShouldBeGreaterThanOrEqualTo(600);

        cjkRegular.FamilyName.ShouldContain("Noto Sans SC");
        cjkRegular.ContainsGlyph('中').ShouldBeTrue();
        cjkBold.FamilyName.ShouldContain("Noto Sans SC");
        cjkBold.ContainsGlyph('中').ShouldBeTrue();
        cjkBold.FontWeight.ShouldBeGreaterThanOrEqualTo(600);
    }

    [Fact]
    public void FontFallbackProvider_AfterGarbageCollection_MeasuresAndRendersMixedCjkAndLatinText()
    {
        // Force GC intentionally to verify cached Skia typefaces do not depend on collected managed streams/data.
#pragma warning disable S1215
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
#pragma warning restore S1215

        const string sample = "测试小票 ORDER #104";

        float uiWidth = FontFallbackProvider.MeasureTextWidth(sample, 20f, bold: false, monospace: false);
        float monoWidth = FontFallbackProvider.MeasureTextWidth(sample, 20f, bold: true, monospace: true);
        uiWidth.ShouldBeGreaterThan(80f);
        monoWidth.ShouldBeGreaterThan(80f);

        using var bitmap = new SKBitmap(500, 80, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);

        FontFallbackProvider.DrawText(canvas, sample, 12f, 36f, 22f, SKColors.Black, bold: false, monospace: false);
        FontFallbackProvider.DrawText(canvas, sample, 12f, 68f, 22f, SKColors.Black, bold: true, monospace: true);

        int nonWhitePixels = 0;
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                SKColor color = bitmap.GetPixel(x, y);
                if (color.Red < 245 || color.Green < 245 || color.Blue < 245)
                {
                    nonWhitePixels++;
                }
            }
        }

        nonWhitePixels.ShouldBeGreaterThan(200);
    }
}
