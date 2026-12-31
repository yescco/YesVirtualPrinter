using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using SkiaSharp;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Infrastructure.Windows;

namespace YesVirtualPrinter.IntegrationTests.Harness;

/// <summary>
/// Hybrid test <see cref="IProcessRunner"/>:
/// delegates non-elevated Ghostscript invocations to the real <see cref="ProcessRunner"/> using real OS child processes,
/// intercepts <c>UseShellExecute + runas</c> UAC prompts deterministically, and fails on Dead Stubs.
/// </summary>
public sealed class ControlledFakeProcessLauncher : IProcessRunner
{
    private readonly ProcessRunner _realProcessRunner;
    private readonly ConcurrentQueue<RecordedProcessInvocation> _invocations = new();
    private readonly List<NonElevatedExpectation> _nonElevatedExpectations = [];
    private readonly List<UacExpectation> _uacExpectations = [];
    private readonly Lock _sync = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="ControlledFakeProcessLauncher"/> class.
    /// </summary>
    /// <param name="realProcessRunner">Real <see cref="ProcessRunner"/> instance.</param>
    public ControlledFakeProcessLauncher(ProcessRunner realProcessRunner)
    {
        ArgumentNullException.ThrowIfNull(realProcessRunner);
        _realProcessRunner = realProcessRunner;
    }

    /// <summary>
    /// Gets all recorded process invocations in call order.
    /// </summary>
    public IReadOnlyList<RecordedProcessInvocation> RecordedInvocations => [.. _invocations];

    /// <summary>
    /// Expects a non-elevated Ghostscript invocation that spawns a real OS child process producing <paramref name="pageCount"/> PNG pages.
    /// </summary>
    /// <param name="pageCount">Number of PNG pages to generate.</param>
    /// <param name="minHits">Minimum expected invocation count.</param>
    public void ExpectGhostscriptPages(int pageCount, int minHits = 1)
    {
        lock (_sync)
        {
            _nonElevatedExpectations.Add(new NonElevatedExpectation(NonElevatedBehavior.ProducePages, pageCount, 0, minHits));
        }
    }

    /// <summary>
    /// Expects a non-elevated Ghostscript invocation that spawns a real OS child process returning a non-zero exit code.
    /// </summary>
    /// <param name="exitCode">Process exit code.</param>
    /// <param name="minHits">Minimum expected invocation count.</param>
    public void ExpectGhostscriptFailure(int exitCode = 1, int minHits = 1)
    {
        lock (_sync)
        {
            _nonElevatedExpectations.Add(new NonElevatedExpectation(NonElevatedBehavior.ExitWithError, 0, exitCode, minHits));
        }
    }

    /// <summary>
    /// Expects a non-elevated Ghostscript invocation that spawns a real hanging OS child process until killed by <see cref="ProcessRunner"/>.
    /// </summary>
    /// <param name="startedFlagPath">Optional file path created by the child process immediately before sleeping.</param>
    /// <param name="minHits">Minimum expected invocation count.</param>
    public void ExpectGhostscriptHangUntilKilled(string? startedFlagPath = null, int minHits = 1)
    {
        lock (_sync)
        {
            _nonElevatedExpectations.Add(new NonElevatedExpectation(NonElevatedBehavior.HangUntilKilled, 0, 0, minHits, startedFlagPath));
        }
    }

    /// <summary>
    /// Expects an elevated UAC invocation (<c>UseShellExecute = true, Verb = "runas"</c>) and intercepts it deterministically.
    /// </summary>
    /// <param name="result">Result to write to <c>--result-file</c> (when <paramref name="isElevationCancelled"/> is false).</param>
    /// <param name="isElevationCancelled">Whether to simulate user cancellation of the UAC prompt.</param>
    /// <param name="minHits">Minimum expected invocation count.</param>
    public void ExpectUacElevation(AdminTaskResult result, bool isElevationCancelled = false, int minHits = 1)
    {
        ArgumentNullException.ThrowIfNull(result);
        lock (_sync)
        {
            _uacExpectations.Add(new UacExpectation(result, isElevationCancelled, minHits));
        }
    }

    /// <inheritdoc />
    public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.UseShellExecute && string.Equals(request.Verb, "runas", StringComparison.OrdinalIgnoreCase))
        {
            return await HandleUacInvocationAsync(request, cancellationToken).ConfigureAwait(false);
        }

        return await HandleNonElevatedInvocationAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies that every registered expectation was hit at least its minimum required times (Dead-Stub guard).
    /// </summary>
    public void Verify()
    {
        List<string> missing = [];
        lock (_sync)
        {
            foreach (NonElevatedExpectation exp in _nonElevatedExpectations)
            {
                if (exp.Hits < exp.MinHits)
                {
                    missing.Add($"Dead Stub (NonElevated {exp.Behavior}): expected >= {exp.MinHits}, actual {exp.Hits}.");
                }
            }

            foreach (UacExpectation exp in _uacExpectations)
            {
                if (exp.Hits < exp.MinHits)
                {
                    missing.Add($"Dead Stub (UAC {exp.Result.RegistrationState}): expected >= {exp.MinHits}, actual {exp.Hits}.");
                }
            }
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" | ", missing));
        }
    }

    private async Task<ProcessRunResult> HandleNonElevatedInvocationAsync(ProcessRunRequest request, CancellationToken ct)
    {
        NonElevatedExpectation expectation;
        lock (_sync)
        {
            expectation = _nonElevatedExpectations.FirstOrDefault(e => e.Hits == 0)
                ?? _nonElevatedExpectations.LastOrDefault()
                ?? throw new InvalidOperationException($"Unexpected non-elevated process invocation: {request.FileName}");
            expectation.IncrementHits();
        }

        string script = BuildPowerShellScript(request, expectation);
        var realOsRequest = new ProcessRunRequest(
            "pwsh",
            ["-NoProfile", "-NonInteractive", "-Command", script],
            request.Timeout,
            UseShellExecute: false);

        ProcessRunResult result = await _realProcessRunner.RunAsync(realOsRequest, ct).ConfigureAwait(false);
        _invocations.Enqueue(new RecordedProcessInvocation(request, result));
        return result;
    }

    private async Task<ProcessRunResult> HandleUacInvocationAsync(ProcessRunRequest request, CancellationToken ct)
    {
        UacExpectation expectation;
        lock (_sync)
        {
            expectation = _uacExpectations.FirstOrDefault(e => e.Hits == 0)
                ?? _uacExpectations.LastOrDefault()
                ?? throw new InvalidOperationException($"Unexpected UAC elevation invocation: {request.FileName}");
            expectation.IncrementHits();
        }

        ProcessRunResult result;
        if (expectation.IsElevationCancelled)
        {
            result = new ProcessRunResult(
                ExitCode: -1,
                StandardOutput: string.Empty,
                StandardError: string.Empty,
                TimedOut: false,
                IsElevationCancelled: true,
                LaunchError: "The operation was canceled by the user.");
        }
        else
        {
            string? resultFilePath = ExtractArgValue(request.Arguments, "--result-file");
            if (!string.IsNullOrWhiteSpace(resultFilePath))
            {
                string? dir = Path.GetDirectoryName(resultFilePath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string json = JsonSerializer.Serialize(expectation.Result);
                await File.WriteAllTextAsync(resultFilePath, json, ct).ConfigureAwait(false);
            }

            result = new ProcessRunResult(
                ExitCode: expectation.Result.Success ? 0 : 1,
                StandardOutput: string.Empty,
                StandardError: string.Empty,
                TimedOut: false,
                IsElevationCancelled: false,
                LaunchError: null);
        }

        _invocations.Enqueue(new RecordedProcessInvocation(request, result));
        return result;
    }

    private static string BuildPowerShellScript(ProcessRunRequest request, NonElevatedExpectation expectation)
    {
        switch (expectation.Behavior)
        {
            case NonElevatedBehavior.ProducePages:
                string outputPattern = ExtractOutputPattern(request.Arguments);
                string pngBase64 = Convert.ToBase64String(CreateValidPngBytes());
                return BuildProducePagesScript(outputPattern, expectation.PageCount, pngBase64);

            case NonElevatedBehavior.ExitWithError:
                return $"[Console]::Error.WriteLine('Simulated Ghostscript error'); exit {expectation.ExitCode.ToString(CultureInfo.InvariantCulture)}";

            case NonElevatedBehavior.HangUntilKilled:
                string flagPart = string.IsNullOrWhiteSpace(expectation.StartedFlagPath)
                    ? string.Empty
                    : $"[System.IO.File]::WriteAllText('{EscapeSingleQuotes(expectation.StartedFlagPath)}', 'started'); ";
                return $"{flagPart}Start-Sleep -Seconds 60";

            default:
                throw new ArgumentOutOfRangeException(nameof(expectation));
        }
    }

    private static string BuildProducePagesScript(string outputPattern, int pageCount, string pngBase64)
    {
        var paths = new List<string>(pageCount);
        for (int i = 1; i <= pageCount; i++)
        {
            string formatted = outputPattern.Replace("%04d", i.ToString("0000", CultureInfo.InvariantCulture), StringComparison.Ordinal);
            paths.Add($"'{EscapeSingleQuotes(formatted)}'");
        }

        return $"$b=[Convert]::FromBase64String('{pngBase64}'); @({string.Join(",", paths)}) | ForEach-Object {{ [System.IO.File]::WriteAllBytes($_, $b) }}";
    }

    private static string ExtractOutputPattern(IReadOnlyList<string> args)
    {
        foreach (string arg in args)
        {
            if (arg.StartsWith("-sOutputFile=", StringComparison.Ordinal))
            {
                return arg["-sOutputFile=".Length..];
            }
        }

        throw new InvalidOperationException("Missing -sOutputFile= argument in Ghostscript invocation.");
    }

    private static string? ExtractArgValue(IReadOnlyList<string> args, string flag)
    {
        for (int i = 0; i < args.Count - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.Ordinal))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static string EscapeSingleQuotes(string value) => value.Replace("'", "''", StringComparison.Ordinal);

    private static byte[] CreateValidPngBytes()
    {
        using var bitmap = new SKBitmap(8, 8);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var paint = new SKPaint { Color = SKColors.Black };
        canvas.DrawRect(1, 1, 6, 6, paint);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private enum NonElevatedBehavior
    {
        ProducePages,
        ExitWithError,
        HangUntilKilled,
    }

    private sealed class NonElevatedExpectation(
        NonElevatedBehavior behavior,
        int pageCount,
        int exitCode,
        int minHits,
        string? startedFlagPath = null)
    {
        private int _hits;

        public NonElevatedBehavior Behavior { get; } = behavior;

        public int PageCount { get; } = pageCount;

        public int ExitCode { get; } = exitCode;

        public int MinHits { get; } = minHits;

        public string? StartedFlagPath { get; } = startedFlagPath;

        public int Hits => Volatile.Read(ref _hits);

        public void IncrementHits() => Interlocked.Increment(ref _hits);
    }

    private sealed class UacExpectation(AdminTaskResult result, bool isElevationCancelled, int minHits)
    {
        private int _hits;

        public AdminTaskResult Result { get; } = result;

        public bool IsElevationCancelled { get; } = isElevationCancelled;

        public int MinHits { get; } = minHits;

        public int Hits => Volatile.Read(ref _hits);

        public void IncrementHits() => Interlocked.Increment(ref _hits);
    }
}
