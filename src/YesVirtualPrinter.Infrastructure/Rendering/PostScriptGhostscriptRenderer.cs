using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SkiaSharp;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Commands;
using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Infrastructure.Rendering;

/// <summary>
/// Out-of-process Ghostscript renderer for <see cref="DetectedProtocol.PostScript"/> payloads.
/// </summary>
public sealed partial class PostScriptGhostscriptRenderer : IPrintRenderer
{
    private readonly IGhostscriptPathLocator _pathLocator;
    private readonly IProcessRunner _processRunner;
    private readonly ISettingsStore _settingsStore;
    private readonly ILogger<PostScriptGhostscriptRenderer> _logger;
    private readonly Func<string> _executablePathProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="PostScriptGhostscriptRenderer"/> class.
    /// </summary>
    /// <param name="pathLocator">Ghostscript executable locator.</param>
    /// <param name="processRunner">External process runner.</param>
    /// <param name="settingsStore">Application settings store.</param>
    /// <param name="logger">Logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public PostScriptGhostscriptRenderer(
        IGhostscriptPathLocator pathLocator,
        IProcessRunner processRunner,
        ISettingsStore settingsStore,
        ILogger<PostScriptGhostscriptRenderer> logger)
        : this(pathLocator, processRunner, settingsStore, logger, executablePathProvider: null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PostScriptGhostscriptRenderer"/> class with a custom host executable provider.
    /// </summary>
    /// <param name="pathLocator">Ghostscript executable locator.</param>
    /// <param name="processRunner">External process runner.</param>
    /// <param name="settingsStore">Application settings store.</param>
    /// <param name="logger">Logger instance.</param>
    /// <param name="executablePathProvider">Optional delegate returning the host executable path used for <c>--render-ps</c> child execution.</param>
    public PostScriptGhostscriptRenderer(
        IGhostscriptPathLocator pathLocator,
        IProcessRunner processRunner,
        ISettingsStore settingsStore,
        ILogger<PostScriptGhostscriptRenderer> logger,
        Func<string>? executablePathProvider)
    {
        ArgumentNullException.ThrowIfNull(pathLocator);
        ArgumentNullException.ThrowIfNull(processRunner);
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(logger);

        _pathLocator = pathLocator;
        _processRunner = processRunner;
        _settingsStore = settingsStore;
        _logger = logger;
        _executablePathProvider = executablePathProvider ?? InfrastructureServiceCollectionExtensions.ResolveDefaultExecutablePath;
    }

    /// <inheritdoc />
    public bool CanRender(DetectedProtocol protocol)
        => protocol == DetectedProtocol.PostScript;

    /// <inheritdoc />
    public async Task<RenderOutput> RenderAsync(
        PrintJob job,
        byte[] rawPayload,
        string pageOutputDir,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(rawPayload);
        ArgumentException.ThrowIfNullOrWhiteSpace(pageOutputDir);

        AppSettings settings = await _settingsStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        string? gsPath = !string.IsNullOrWhiteSpace(settings.GhostscriptPath) && File.Exists(settings.GhostscriptPath)
            ? Path.GetFullPath(settings.GhostscriptPath)
            : _pathLocator.ResolvePath(settings.GhostscriptPath);
        if (string.IsNullOrWhiteSpace(gsPath))
        {
            return new RenderOutput(
                Success: false,
                Pages: [],
                ErrorCode: "GS_NOT_FOUND",
                ErrorMessage: "未找到 Ghostscript 可执行文件 (gswin64c.exe)。请通过 winget 或 scoop 安装，或手动选择其路径。");
        }

        Directory.CreateDirectory(pageOutputDir);
        DeleteExistingPageFiles(pageOutputDir);

        (string inputPath, string? tempInputDir) = await EnsureInputPrnFileAsync(job, rawPayload, cancellationToken).ConfigureAwait(false);
        try
        {
            string outputPattern = Path.Combine(pageOutputDir, "page_%04d.png");
            bool isBundledLibrary = string.Equals(Path.GetExtension(gsPath), ".dll", StringComparison.OrdinalIgnoreCase);

            ProcessRunRequest request = isBundledLibrary
                ? new ProcessRunRequest(
                    _executablePathProvider(),
                    GhostscriptCommandBuilder.BuildBundledProcessArguments(inputPath, outputPattern, job.RenderParameters.Dpi),
                    settings.PostScriptTimeout)
                : new ProcessRunRequest(
                    gsPath,
                    GhostscriptCommandBuilder.BuildArguments(inputPath, outputPattern, job.RenderParameters.Dpi),
                    settings.PostScriptTimeout);

            ProcessRunResult runResult = await _processRunner
                .RunAsync(request, cancellationToken)
                .ConfigureAwait(false);

            return EvaluateProcessResult(job.Id, pageOutputDir, settings.PostScriptTimeout, runResult);
        }
        finally
        {
            CleanupTempInputDirectory(tempInputDir);
        }
    }

    private static RenderOutput EvaluateProcessResult(
        Guid jobId,
        string pageOutputDir,
        TimeSpan timeout,
        ProcessRunResult runResult)
    {
        if (runResult.TimedOut)
        {
            return new RenderOutput(
                Success: false,
                Pages: [],
                ErrorCode: "GS_TIMEOUT",
                ErrorMessage: string.Create(CultureInfo.InvariantCulture, $"Ghostscript 渲染超时（超过 {timeout.TotalSeconds:0.#} 秒）。"));
        }

        if (!string.IsNullOrWhiteSpace(runResult.LaunchError) || runResult.ExitCode != 0)
        {
            string detail = !string.IsNullOrWhiteSpace(runResult.StandardError)
                ? runResult.StandardError.Trim()
                : runResult.LaunchError ?? string.Create(CultureInfo.InvariantCulture, $"Ghostscript 异常退出（退出码 {runResult.ExitCode}）。");

            return new RenderOutput(false, [], "GS_FAILED", detail);
        }

        IReadOnlyList<string> sortedFiles = GhostscriptCommandBuilder.SortOutputPageFiles(
            Directory.EnumerateFiles(pageOutputDir, "page_*.png"));

        if (sortedFiles.Count == 0)
        {
            return new RenderOutput(false, [], "GS_NO_PAGES", "Ghostscript 执行完成，但未生成任何 PNG 页面。");
        }

        var pages = new List<RenderedPage>(sortedFiles.Count);
        for (int i = 0; i < sortedFiles.Count; i++)
        {
            string filePath = sortedFiles[i];
            SKImageInfo info = SKBitmap.DecodeBounds(filePath);
            pages.Add(new RenderedPage(jobId, i, filePath, info.Width, info.Height));
        }

        return new RenderOutput(true, pages);
    }

    private static async Task<(string InputPath, string? TempDir)> EnsureInputPrnFileAsync(
        PrintJob job,
        byte[] rawPayload,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(job.RawPayloadPath) && File.Exists(job.RawPayloadPath))
        {
            return (job.RawPayloadPath, null);
        }

        string tempDir = Path.Combine(Path.GetTempPath(), $"yvp-gs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string tempPrn = Path.Combine(tempDir, "raw.prn");
        await File.WriteAllBytesAsync(tempPrn, rawPayload, cancellationToken).ConfigureAwait(false);
        return (tempPrn, tempDir);
    }

    private void DeleteExistingPageFiles(string pageOutputDir)
    {
        foreach (string file in Directory.EnumerateFiles(pageOutputDir, "page_*.png"))
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException ex)
            {
                LogFileCleanupFailed(_logger, file, ex);
            }
        }
    }

    private void CleanupTempInputDirectory(string? tempDir)
    {
        if (string.IsNullOrWhiteSpace(tempDir) || !Directory.Exists(tempDir))
        {
            return;
        }

        try
        {
            Directory.Delete(tempDir, recursive: true);
        }
        catch (IOException ex)
        {
            LogFileCleanupFailed(_logger, tempDir, ex);
        }
    }

    [LoggerMessage(EventId = 20, Level = LogLevel.Warning, Message = "Failed to clean up temporary Ghostscript path {Path}")]
    private static partial void LogFileCleanupFailed(ILogger logger, string path, Exception exception);
}
