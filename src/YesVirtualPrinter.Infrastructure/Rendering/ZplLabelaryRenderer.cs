using System.Globalization;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using SkiaSharp;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Protocol;

namespace YesVirtualPrinter.Infrastructure.Rendering;

/// <summary>
/// HTTP Labelary API renderer for <see cref="DetectedProtocol.Zpl"/> payloads.
/// </summary>
public sealed partial class ZplLabelaryRenderer : IPrintRenderer
{
    private const int MaxLabelaryPages = 50;

    private readonly HttpClient _httpClient;
    private readonly ISettingsStore _settingsStore;
    private readonly ILogger<ZplLabelaryRenderer> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ZplLabelaryRenderer"/> class.
    /// </summary>
    /// <param name="httpClient">HTTP client used for Labelary requests.</param>
    /// <param name="settingsStore">Application settings store.</param>
    /// <param name="logger">Logger instance.</param>
    public ZplLabelaryRenderer(
        HttpClient httpClient,
        ISettingsStore settingsStore,
        ILogger<ZplLabelaryRenderer> logger)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(logger);

        _httpClient = httpClient;
        _settingsStore = settingsStore;
        _logger = logger;
    }

    /// <inheritdoc />
    public bool CanRender(DetectedProtocol protocol)
        => protocol == DetectedProtocol.Zpl;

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
        ZplDimensions dims = ZplDimensionEstimator.Estimate(rawPayload, job.RenderParameters, settings.DefaultZplDpmm);

        string baseUrl = (string.IsNullOrWhiteSpace(settings.LabelaryBaseUrl)
            ? new AppSettings().LabelaryBaseUrl
            : settings.LabelaryBaseUrl).TrimEnd('/');

        Directory.CreateDirectory(pageOutputDir);
        DeleteExistingPageFiles(pageOutputDir);

        var renderedPages = new List<RenderedPage>();
        int totalPages = 1;

        for (int pageIndex = 0; pageIndex < totalPages; pageIndex++)
        {
            string routeUrl = BuildPageUrl(baseUrl, dims, pageIndex);
            PageFetchResult fetchResult = await FetchPageAsync(
                routeUrl,
                rawPayload,
                settings.LabelaryPageTimeout,
                cancellationToken).ConfigureAwait(false);

            if (!fetchResult.Success)
            {
                return new RenderOutput(false, [], fetchResult.ErrorCode, fetchResult.ErrorMessage);
            }

            if (pageIndex == 0 && fetchResult.TotalCount.HasValue)
            {
                totalPages = Math.Clamp(fetchResult.TotalCount.Value, 1, MaxLabelaryPages);
            }

            RenderedPage? page = await TryWriteRenderedPageAsync(
                job.Id,
                pageIndex,
                pageOutputDir,
                fetchResult.PngBytes,
                cancellationToken).ConfigureAwait(false);
            if (page is null)
            {
                return new RenderOutput(
                    false,
                    [],
                    "JOB_EVICTED",
                    "任务输出目录在渲染完成前已被移除。");
            }

            renderedPages.Add(page);
        }

        return new RenderOutput(true, renderedPages);
    }

    private static async Task<RenderedPage?> TryWriteRenderedPageAsync(
        Guid jobId,
        int pageIndex,
        string pageOutputDir,
        byte[] pngBytes,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(pageOutputDir))
        {
            return null;
        }

        string outputPath = Path.Combine(
            pageOutputDir,
            string.Create(CultureInfo.InvariantCulture, $"page_{pageIndex + 1:D4}.png"));

        try
        {
            await File.WriteAllBytesAsync(outputPath, pngBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException)
        {
            return null;
        }

        SKImageInfo info = SKBitmap.DecodeBounds(pngBytes);
        return new RenderedPage(jobId, pageIndex, outputPath, info.Width, info.Height);
    }

    private async Task<PageFetchResult> FetchPageAsync(
        string url,
        byte[] rawPayload,
        TimeSpan pageTimeout,
        CancellationToken cancellationToken)
    {
        using var timeoutCts = new CancellationTokenSource(pageTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(url, UriKind.Absolute));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("image/png"));
            request.Content = new ByteArrayContent(rawPayload);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");

            using HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, linkedCts.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                string body = await response.Content.ReadAsStringAsync(linkedCts.Token).ConfigureAwait(false);
                int statusCode = (int)response.StatusCode;
                string message = string.IsNullOrWhiteSpace(body)
                    ? string.Create(CultureInfo.InvariantCulture, $"Labelary 服务返回 HTTP {statusCode}。")
                    : string.Create(CultureInfo.InvariantCulture, $"Labelary 服务错误 (HTTP {statusCode})：{body.Trim()}");
                return new PageFetchResult(false, [], null, string.Create(CultureInfo.InvariantCulture, $"LABELARY_HTTP_{statusCode}"), message);
            }

            byte[] pngBytes = await response.Content.ReadAsByteArrayAsync(linkedCts.Token).ConfigureAwait(false);
            int? totalCount = ParseTotalCount(response);
            return new PageFetchResult(true, pngBytes, totalCount, null, null);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return new PageFetchResult(
                false,
                [],
                null,
                "LABELARY_TIMEOUT",
                string.Create(CultureInfo.InvariantCulture, $"Labelary 请求超时（超过 {pageTimeout.TotalSeconds:0.#} 秒）。"));
        }
        catch (HttpRequestException ex)
        {
            LogLabelaryHttpError(_logger, url, ex);
            return new PageFetchResult(false, [], null, "LABELARY_HTTP_ERROR", ex.Message);
        }
    }

    private static int? ParseTotalCount(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("X-Total-Count", out IEnumerable<string>? values))
        {
            string? raw = values.FirstOrDefault();
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    private static string BuildPageUrl(string baseUrl, ZplDimensions dims, int pageIndex)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"{baseUrl}/v1/printers/{dims.Dpmm}dpmm/labels/{dims.WidthInches:0.00}x{dims.HeightInches:0.00}/{pageIndex}/");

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
                LogPageCleanupFailed(_logger, file, ex);
            }
        }
    }

    [LoggerMessage(EventId = 30, Level = LogLevel.Warning, Message = "Labelary HTTP request failed for {Url}")]
    private static partial void LogLabelaryHttpError(ILogger logger, string url, Exception exception);

    [LoggerMessage(EventId = 31, Level = LogLevel.Warning, Message = "Failed to delete stale page file {FilePath}")]
    private static partial void LogPageCleanupFailed(ILogger logger, string filePath, Exception exception);

    private sealed record PageFetchResult(
        bool Success,
        byte[] PngBytes,
        int? TotalCount,
        string? ErrorCode,
        string? ErrorMessage);
}
