using System.Globalization;
using System.Text.RegularExpressions;

namespace YesVirtualPrinter.Core.Commands;

/// <summary>
/// Builds safe Ghostscript command-line arguments and orders multi-page PNG output files.
/// </summary>
public static partial class GhostscriptCommandBuilder
{
    private const int MinDpi = 72;
    private const int MaxDpi = 600;
    private const string OutputFilePrefix = "-sOutputFile=";
    private const string RequiredDeviceSwitch = "-sDEVICE=png16m";
    private const string DummyProgramToken = "-gs";

    /// <summary>
    /// Builds safe sandboxed Ghostscript argument list for PNG rendering.
    /// </summary>
    /// <param name="inputPrnPath">Path to the input PostScript <c>.prn</c> file.</param>
    /// <param name="outputPattern">Output PNG pattern (e.g., <c>page_%04d.png</c>).</param>
    /// <param name="dpi">Target rendering DPI (clamped to valid bounds).</param>
    /// <returns>Ordered argument list suitable for <c>ProcessStartInfo.ArgumentList</c>.</returns>
    public static IReadOnlyList<string> BuildArguments(string inputPrnPath, string outputPattern, int dpi)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPrnPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPattern);

        int clampedDpi = Math.Clamp(dpi, MinDpi, MaxDpi);
        string dpiArg = string.Create(CultureInfo.InvariantCulture, $"-r{clampedDpi}");

        return
        [
            "-dSAFER",
            "-dBATCH",
            "-dNOPAUSE",
            "-dQUIET",
            RequiredDeviceSwitch,
            dpiArg,
            $"{OutputFilePrefix}{outputPattern}",
            inputPrnPath,
        ];
    }

    /// <summary>
    /// Builds child-process CLI arguments for bundled <c>YesVirtualPrinter.App.exe --render-ps</c> execution.
    /// </summary>
    /// <param name="inputPrnPath">Path to the input PostScript <c>.prn</c> file.</param>
    /// <param name="outputPattern">Output PNG pattern (e.g., <c>page_%04d.png</c>).</param>
    /// <param name="dpi">Target rendering DPI (clamped to valid bounds).</param>
    /// <returns>Ordered argument list beginning with <c>--render-ps</c>.</returns>
    public static IReadOnlyList<string> BuildBundledProcessArguments(string inputPrnPath, string outputPattern, int dpi)
        => ["--render-ps", .. BuildArguments(inputPrnPath, outputPattern, dpi)];

    /// <summary>
    /// Validates and normalizes arguments passed after <c>--render-ps</c>.
    /// </summary>
    /// <param name="argsAfterFlag">Arguments appearing after <c>--render-ps</c>.</param>
    /// <returns>Validated <see cref="RenderPsArguments"/> with mandatory sandbox switches and normalized input path.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="argsAfterFlag"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when unsafe switches are present or required output/input arguments are missing.</exception>
    public static RenderPsArguments ValidateAndNormalizeRenderPsArguments(IReadOnlyList<string> argsAfterFlag)
    {
        ArgumentNullException.ThrowIfNull(argsAfterFlag);

        bool includeQuiet = false;
        int? dpi = null;
        string? outputPattern = null;
        string? rawInputPath = null;

        foreach (string arg in argsAfterFlag)
        {
            ParseSingleRenderPsArgument(arg, ref includeQuiet, ref dpi, ref outputPattern, ref rawInputPath);
        }

        if (string.IsNullOrWhiteSpace(outputPattern))
        {
            throw new ArgumentException("Missing required -sOutputFile= argument.", nameof(argsAfterFlag));
        }

        if (string.IsNullOrWhiteSpace(rawInputPath))
        {
            throw new ArgumentException("Missing required input PostScript file path.", nameof(argsAfterFlag));
        }

        string normalizedInputPath = Path.GetFullPath(rawInputPath);
        List<string> normalizedSwitches =
        [
            "-dSAFER",
            "-dBATCH",
            "-dNOPAUSE",
        ];

        if (includeQuiet)
        {
            normalizedSwitches.Add("-dQUIET");
        }

        normalizedSwitches.Add(RequiredDeviceSwitch);

        if (dpi.HasValue)
        {
            normalizedSwitches.Add(string.Create(CultureInfo.InvariantCulture, $"-r{dpi.Value}"));
        }

        normalizedSwitches.Add($"{OutputFilePrefix}{outputPattern}");
        normalizedSwitches.Add(normalizedInputPath);

        return new RenderPsArguments(normalizedInputPath, outputPattern, normalizedSwitches);
    }

    /// <summary>
    /// Prepends a dummy program name token (<c>-gs</c>) as <c>argv[0]</c> for Ghostscript.NET native <c>gsapi_init_with_args</c>.
    /// </summary>
    /// <param name="validatedGsSwitches">Validated Ghostscript switches produced by <see cref="ValidateAndNormalizeRenderPsArguments"/>.</param>
    /// <returns>Argument array suitable for <c>GhostscriptProcessor.StartProcessing</c>.</returns>
    public static IReadOnlyList<string> BuildInProcessProcessorArguments(IReadOnlyList<string> validatedGsSwitches)
    {
        ArgumentNullException.ThrowIfNull(validatedGsSwitches);

        if (validatedGsSwitches.Count == 0)
        {
            throw new ArgumentException("Validated Ghostscript switches cannot be empty.", nameof(validatedGsSwitches));
        }

        return [DummyProgramToken, .. validatedGsSwitches];
    }

    private static void ParseSingleRenderPsArgument(
        string arg,
        ref bool includeQuiet,
        ref int? dpi,
        ref string? outputPattern,
        ref string? rawInputPath)
    {
        if (string.IsNullOrWhiteSpace(arg))
        {
            throw new ArgumentException("Render-ps arguments cannot contain null or whitespace entries.", nameof(arg));
        }

        if (arg.StartsWith(OutputFilePrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (outputPattern is not null)
            {
                throw new ArgumentException("Multiple -sOutputFile= arguments are not supported.", nameof(arg));
            }

            outputPattern = ExtractAndValidateOutputPattern(arg);
            return;
        }

        if (arg.StartsWith('-'))
        {
            CollectAllowedSwitch(arg, ref includeQuiet, ref dpi);
            return;
        }

        if (rawInputPath is not null)
        {
            throw new ArgumentException("Multiple input PostScript file paths are not supported.", nameof(arg));
        }

        rawInputPath = ValidateInputPath(arg);
    }

    private static string ExtractAndValidateOutputPattern(string arg)
    {
        string value = arg[OutputFilePrefix.Length..];
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Ghostscript -sOutputFile= pattern cannot be empty.", nameof(arg));
        }

        if (value.Any(char.IsControl))
        {
            throw new ArgumentException("Ghostscript -sOutputFile= pattern cannot contain control characters.", nameof(arg));
        }

        if (value.StartsWith(@"\\", StringComparison.Ordinal) || value.StartsWith("//", StringComparison.Ordinal))
        {
            throw new ArgumentException("UNC Ghostscript -sOutputFile= paths are not permitted.", nameof(arg));
        }

        if (value.StartsWith('%')
            || value.Contains("%pipe%", StringComparison.OrdinalIgnoreCase)
            || value.Contains("%stdout%", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Unsafe Ghostscript -sOutputFile= target '{value}' is not permitted.", nameof(arg));
        }

        if (HasParentTraversalSegment(value))
        {
            throw new ArgumentException("Parent directory traversal is not permitted in -sOutputFile=.", nameof(arg));
        }

        string fileName = Path.GetFileName(value);
        if (string.IsNullOrWhiteSpace(fileName) || !SafeOutputFileNameRegex().IsMatch(fileName))
        {
            throw new ArgumentException($"Ghostscript -sOutputFile= file name '{fileName}' is not a valid PNG pattern.", nameof(arg));
        }

        return value;
    }

    private static string ValidateInputPath(string rawArg)
    {
        if (rawArg.Any(char.IsControl))
        {
            throw new ArgumentException("Input PostScript file path cannot contain control characters.", nameof(rawArg));
        }

        string trimmed = rawArg.Trim();
        if (trimmed.StartsWith('%'))
        {
            throw new ArgumentException($"Unsafe input PostScript path '{trimmed}' is not permitted.", nameof(rawArg));
        }

        return trimmed;
    }

    private static bool HasParentTraversalSegment(string path)
        => path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries)
            .Any(static segment => string.Equals(segment, "..", StringComparison.Ordinal));

    private static void CollectAllowedSwitch(string arg, ref bool includeQuiet, ref int? dpi)
    {
        if (string.Equals(arg, "-dSAFER", StringComparison.OrdinalIgnoreCase)
            || string.Equals(arg, "-dBATCH", StringComparison.OrdinalIgnoreCase)
            || string.Equals(arg, "-dNOPAUSE", StringComparison.OrdinalIgnoreCase)
            || string.Equals(arg, RequiredDeviceSwitch, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (string.Equals(arg, "-dQUIET", StringComparison.OrdinalIgnoreCase))
        {
            includeQuiet = true;
            return;
        }

        if (arg.StartsWith("-r", StringComparison.OrdinalIgnoreCase))
        {
            if (dpi.HasValue)
            {
                throw new ArgumentException("Multiple -r DPI switches are not supported.", nameof(arg));
            }

            ReadOnlySpan<char> dpiSpan = arg.AsSpan(2);
            if (!int.TryParse(dpiSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedDpi)
                || parsedDpi is < MinDpi or > MaxDpi)
            {
                throw new ArgumentException($"Ghostscript DPI switch '{arg}' must be an integer in [{MinDpi}, {MaxDpi}].", nameof(arg));
            }

            dpi = parsedDpi;
            return;
        }

        throw new ArgumentException($"Ghostscript switch '{arg}' is not permitted.", nameof(arg));
    }

    /// <summary>
    /// Sorts generated Ghostscript page file paths in numeric page order.
    /// </summary>
    /// <param name="filePaths">Generated output PNG file paths.</param>
    /// <returns>Numerically ordered file paths.</returns>
    public static IReadOnlyList<string> SortOutputPageFiles(IEnumerable<string> filePaths)
    {
        ArgumentNullException.ThrowIfNull(filePaths);

        return filePaths
            .Select(static path => (Path: path, PageNumber: ExtractPageNumber(path)))
            .OrderBy(static item => item.PageNumber.HasValue ? 0 : 1)
            .ThenBy(static item => item.PageNumber ?? int.MaxValue)
            .ThenBy(static item => item.Path, StringComparer.OrdinalIgnoreCase)
            .Select(static item => item.Path)
            .ToArray();
    }

    private static int? ExtractPageNumber(string filePath)
    {
        string nameWithoutExtension = Path.GetFileNameWithoutExtension(filePath);
        Match match = TrailingDigitsRegex().Match(nameWithoutExtension);
        if (match.Success && int.TryParse(match.Groups["page"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int pageNumber))
        {
            return pageNumber;
        }

        return null;
    }

    [GeneratedRegex(@"(?<page>\d+)$", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 500)]
    private static partial Regex TrailingDigitsRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_.-]+(?:%\d*d[A-Za-z0-9_.-]*)?\.png$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 500)]
    private static partial Regex SafeOutputFileNameRegex();
}
