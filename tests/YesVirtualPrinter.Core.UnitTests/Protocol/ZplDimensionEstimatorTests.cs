using System.Globalization;
using System.Text;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Protocol;

namespace YesVirtualPrinter.Core.UnitTests.Protocol;

public sealed class ZplDimensionEstimatorTests
{
    public static TheoryData<string, string, int, double?, double?, ZplDimensions> DimensionCases => new()
    {
        {
            "MOD_CORE_003_1: Parses ^PW and ^LL at 203 DPI (8 dpmm)",
            "^XA^PW609^LL1015^XZ",
            203,
            null,
            null,
            new ZplDimensions(8, 3.00, 5.00)
        },
        {
            "MOD_CORE_003_2: Maps 300 DPI to 12 dpmm and divides by 300",
            "^XA^PW900^LL1500^XZ",
            300,
            null,
            null,
            new ZplDimensions(12, 3.00, 5.00)
        },
        {
            "MOD_CORE_003_3: Missing ^PW and ^LL falls back to 4.00 x 6.00 inches",
            "^XA^FO50,50^FDNoDimensions^FS^XZ",
            203,
            null,
            null,
            new ZplDimensions(8, 4.00, 6.00)
        },
        {
            "MOD_CORE_003_4: Explicit RenderParameters overrides take precedence over ZPL commands",
            "^XA^PW812^LL1218^XZ",
            203,
            2.50,
            3.25,
            new ZplDimensions(8, 2.50, 3.25)
        },
        {
            "MOD_CORE_003_5_Clamp: Positive out-of-range dimensions clamp to [0.10, 15.00]",
            "^XA^PW10^LL9000^XZ",
            203,
            null,
            null,
            new ZplDimensions(8, 0.10, 15.00)
        },
        {
            "MOD_CORE_003_5_ZeroFallback: Non-positive ^PW0 and ^LL0 fall back to 4.00 x 6.00",
            "^XA^PW0^LL0^XZ",
            203,
            null,
            null,
            new ZplDimensions(8, 4.00, 6.00)
        },
    };

    [Theory]
    [MemberData(nameof(DimensionCases))]
    public void MOD_CORE_003_Estimate_EquivalenceClasses_ReturnsExpectedDimensions(
        string scenario,
        string zplText,
        int dpi,
        double? widthOverride,
        double? heightOverride,
        ZplDimensions expected)
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            byte[] payload = Encoding.ASCII.GetBytes(zplText);
            var parameters = new RenderParameters
            {
                Dpi = dpi,
                ZplWidthInches = widthOverride,
                ZplHeightInches = heightOverride,
            };

            ZplDimensions actual = ZplDimensionEstimator.Estimate(payload, parameters);

            actual.Dpmm.ShouldBe(expected.Dpmm, scenario);
            actual.WidthInches.ShouldBe(expected.WidthInches, 0.001, scenario);
            actual.HeightInches.ShouldBe(expected.HeightInches, 0.001, scenario);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }
}
