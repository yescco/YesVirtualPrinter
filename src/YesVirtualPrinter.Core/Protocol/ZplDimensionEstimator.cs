using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Protocol;

/// <summary>
/// Estimates physical ZPL label dimensions and density from payload commands and render parameters.
/// </summary>
public static partial class ZplDimensionEstimator
{
    private const double DefaultWidthInches = 4.00;
    private const double DefaultHeightInches = 6.00;
    private const double MinInches = 0.10;
    private const double MaxInches = 15.00;
    private const int MaxInspectBytes = 262_144;

    /// <summary>
    /// Estimates <see cref="ZplDimensions"/> from a raw ZPL payload and <see cref="RenderParameters"/>.
    /// </summary>
    /// <param name="payload">Raw ZPL bytes.</param>
    /// <param name="parameters">Requested render parameters and overrides.</param>
    /// <param name="defaultDpmm">Fallback print density in dots per millimeter.</param>
    /// <returns>Estimated <see cref="ZplDimensions"/>.</returns>
    public static ZplDimensions Estimate(
        ReadOnlySpan<byte> payload,
        RenderParameters parameters,
        int defaultDpmm = 8)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        int dpmm = MapDpiToDpmm(parameters.Dpi, defaultDpmm);
        double effectiveDpi = MapDpmmToDpi(dpmm);

        string text = DecodeInspectableText(payload);

        double widthInches = ResolveDimensionInches(
            parameters.ZplWidthInches,
            PrintWidthRegex().Match(text),
            effectiveDpi,
            DefaultWidthInches);

        double heightInches = ResolveDimensionInches(
            parameters.ZplHeightInches,
            LabelLengthRegex().Match(text),
            effectiveDpi,
            DefaultHeightInches);

        return new ZplDimensions(dpmm, widthInches, heightInches);
    }

    private static int MapDpiToDpmm(int dpi, int defaultDpmm)
    {
        if (dpi <= 0)
        {
            return defaultDpmm is 6 or 8 or 12 or 24 ? defaultDpmm : 8;
        }

        return dpi switch
        {
            <= 175 => 6,
            <= 250 => 8,
            <= 450 => 12,
            _ => 24,
        };
    }

    private static double MapDpmmToDpi(int dpmm)
        => dpmm switch
        {
            6 => 152.0,
            8 => 203.0,
            12 => 300.0,
            24 => 600.0,
            _ => 203.0,
        };

    private static string DecodeInspectableText(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty)
        {
            return string.Empty;
        }

        ReadOnlySpan<byte> slice = payload.Length > MaxInspectBytes
            ? payload[..MaxInspectBytes]
            : payload;

        return Encoding.ASCII.GetString(slice);
    }

    private static double ResolveDimensionInches(
        double? explicitOverrideInches,
        Match commandMatch,
        double effectiveDpi,
        double fallbackInches)
    {
        if (explicitOverrideInches is double overrideValue)
        {
            if (overrideValue <= 0 || double.IsNaN(overrideValue) || double.IsInfinity(overrideValue))
            {
                return fallbackInches;
            }

            return ClampAndRoundInches(overrideValue);
        }

        if (!commandMatch.Success
            || !int.TryParse(commandMatch.Groups["dots"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int dots)
            || dots <= 0)
        {
            return fallbackInches;
        }

        return ClampAndRoundInches(dots / effectiveDpi);
    }

    private static double ClampAndRoundInches(double inches)
    {
        double rounded = Math.Round(inches, 2, MidpointRounding.AwayFromZero);
        return Math.Clamp(rounded, MinInches, MaxInches);
    }

    [GeneratedRegex(@"\^PW(?<dots>\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 500)]
    private static partial Regex PrintWidthRegex();

    [GeneratedRegex(@"\^LL(?<dots>\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 500)]
    private static partial Regex LabelLengthRegex();
}
