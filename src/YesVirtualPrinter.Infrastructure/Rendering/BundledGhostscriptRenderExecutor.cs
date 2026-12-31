using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Ghostscript.NET;
using Ghostscript.NET.Processor;
using YesVirtualPrinter.Core.Commands;

namespace YesVirtualPrinter.Infrastructure.Rendering;

/// <summary>
/// Executes sandboxed PostScript-to-PNG rendering via the bundled <c>Ghostscript.NativeAssets</c> library.
/// </summary>
public static partial class BundledGhostscriptRenderExecutor
{
    /// <summary>
    /// Validates <c>--render-ps</c> arguments, renders the input PostScript file via <see cref="GhostscriptProcessor"/>,
    /// and verifies that at least one PNG output file was produced.
    /// </summary>
    /// <param name="argsAfterFlag">Command-line arguments appearing after <c>--render-ps</c>.</param>
    /// <param name="standardError">Writer receiving concise diagnostic error messages.</param>
    /// <param name="bundledLibraryProbe">Optional probe returning the bundled native Ghostscript library path.</param>
    /// <returns><c>0</c> on success; <c>1</c> when validation, rendering, or output verification fails.</returns>
    public static int Execute(
        IReadOnlyList<string> argsAfterFlag,
        TextWriter standardError,
        Func<string?>? bundledLibraryProbe = null)
    {
        ArgumentNullException.ThrowIfNull(argsAfterFlag);
        ArgumentNullException.ThrowIfNull(standardError);

        if (!TryParseArguments(argsAfterFlag, standardError, out RenderPsArguments? parsed) || parsed is null)
        {
            return 1;
        }

        if (!File.Exists(parsed.InputPrnPath))
        {
            WriteErrorLine(standardError, $"Input PostScript file was not found: '{parsed.InputPrnPath}'.");
            return 1;
        }

        if (!TryResolveBundledVersionInfo(bundledLibraryProbe, standardError, out GhostscriptVersionInfo? versionInfo)
            || versionInfo is null)
        {
            return 1;
        }

        if (IsUncPath(parsed.OutputPattern))
        {
            WriteErrorLine(standardError, $"UNC output paths are not permitted: '{parsed.OutputPattern}'.");
            return 1;
        }

        string? outputDirectory = Path.GetDirectoryName(parsed.OutputPattern);
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            if (IsUncPath(outputDirectory))
            {
                WriteErrorLine(standardError, $"UNC output paths are not permitted: '{parsed.OutputPattern}'.");
                return 1;
            }

            Directory.CreateDirectory(outputDirectory);
        }

        string[] processorArgs = [.. GhostscriptCommandBuilder.BuildInProcessProcessorArguments(parsed.GhostscriptSwitches)];
        if (!TryRunProcessor(versionInfo, processorArgs, standardError))
        {
            return 1;
        }

        if (!HasRenderedOutputFiles(parsed.OutputPattern))
        {
            WriteErrorLine(standardError, "Bundled Ghostscript completed without producing any rendered PNG pages.");
            return 1;
        }

        return 0;
    }

    private static bool TryParseArguments(
        IReadOnlyList<string> argsAfterFlag,
        TextWriter standardError,
        out RenderPsArguments? parsed)
    {
        try
        {
            parsed = GhostscriptCommandBuilder.ValidateAndNormalizeRenderPsArguments(argsAfterFlag);
            return true;
        }
        catch (ArgumentException ex)
        {
            WriteErrorLine(standardError, $"Invalid --render-ps arguments: {ex.Message}");
            parsed = null;
            return false;
        }
    }

    private static bool TryResolveBundledVersionInfo(
        Func<string?>? bundledLibraryProbe,
        TextWriter standardError,
        out GhostscriptVersionInfo? versionInfo)
    {
        try
        {
            if (bundledLibraryProbe is not null)
            {
                string? probedPath = bundledLibraryProbe();
                if (string.IsNullOrWhiteSpace(probedPath) || !File.Exists(probedPath))
                {
                    WriteErrorLine(standardError, "Bundled Ghostscript native library was not found.");
                    versionInfo = null;
                    return false;
                }

                versionInfo = new GhostscriptVersionInfo(Path.GetFullPath(probedPath));
                return true;
            }

            if (GhostscriptVersionInfo.TryGetBundledVersion(out GhostscriptVersionInfo? bundled)
                && bundled is not null
                && !string.IsNullOrWhiteSpace(bundled.DllPath)
                && File.Exists(bundled.DllPath))
            {
                versionInfo = bundled;
                return true;
            }

            string? fallbackDll = GhostscriptPathLocator.ProbeBundledGhostscriptLibrary();
            if (!string.IsNullOrWhiteSpace(fallbackDll) && File.Exists(fallbackDll))
            {
                versionInfo = new GhostscriptVersionInfo(fallbackDll);
                return true;
            }

            WriteErrorLine(standardError, "Bundled Ghostscript native library was not found.");
            versionInfo = null;
            return false;
        }
        catch (Exception ex) when (ex is GhostscriptAPICallException or FileNotFoundException or BadImageFormatException or InvalidOperationException)
        {
            WriteErrorLine(standardError, $"Failed to load bundled Ghostscript library: {ex.Message}");
            versionInfo = null;
            return false;
        }
    }

    private static bool TryRunProcessor(
        GhostscriptVersionInfo versionInfo,
        string[] processorArgs,
        TextWriter standardError)
    {
        try
        {
            var stdIo = new ForwardingGhostscriptStdIo(standardError);
            using var processor = new GhostscriptProcessor(versionInfo, fromMemory: false);
            processor.StartProcessing(processorArgs, stdIo);
            return true;
        }
        catch (Exception ex) when (ex is GhostscriptAPICallException or IOException or UnauthorizedAccessException or InvalidOperationException or BadImageFormatException)
        {
            WriteErrorLine(standardError, $"Bundled Ghostscript rendering failed: {ex.Message}");
            return false;
        }
    }

    [SuppressMessage("Meziantou.Analyzer", "MA0045:Use async overload", Justification = "Synchronous CLI executor contract returning int exit code.")]
    private static void WriteErrorLine(TextWriter standardError, string message)
        => standardError.WriteLine(message);

    private static bool HasRenderedOutputFiles(string outputPattern)
    {
        string? directory = Path.GetDirectoryName(outputPattern);
        string searchDirectory = string.IsNullOrWhiteSpace(directory)
            ? Environment.CurrentDirectory
            : Path.GetFullPath(directory);

        if (!Directory.Exists(searchDirectory))
        {
            return false;
        }

        string fileNamePattern = Path.GetFileName(outputPattern);
        if (string.IsNullOrWhiteSpace(fileNamePattern))
        {
            return false;
        }

        if (!PrintfDigitsRegex().IsMatch(fileNamePattern))
        {
            return File.Exists(Path.Combine(searchDirectory, fileNamePattern));
        }

        string wildcardPattern = PrintfDigitsRegex().Replace(fileNamePattern, "*");
        return Directory.EnumerateFiles(searchDirectory, wildcardPattern, SearchOption.TopDirectoryOnly).Any();
    }

    private static bool IsUncPath(string path)
        => path.StartsWith(@"\\", StringComparison.Ordinal)
           || path.StartsWith("//", StringComparison.Ordinal);

    [GeneratedRegex(@"%\d*d", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex PrintfDigitsRegex();

    private sealed class ForwardingGhostscriptStdIo(TextWriter standardError)
        : GhostscriptStdIO(handleStdIn: false, handleStdOut: true, handleStdErr: true)
    {
        private readonly TextWriter _standardError = standardError;

        public override void StdIn(out string input, int count)
            => input = string.Empty;

        public override void StdOut(string output)
        {
            // Intentionally suppress stdout so child-process output stays clean.
        }

        public override void StdError(string error)
        {
            if (!string.IsNullOrEmpty(error))
            {
                _standardError.Write(error);
            }
        }
    }
}
