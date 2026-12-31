using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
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
    private const int MaxPngResponseBytes = 20 * 1024 * 1024;
    private const int MaxErrorBodyBytes = 4096;
    private const int MaxErrorBodyChars = 512;
    private const int MaxImageDimension = 16_384;
    private const int ReadChunkSize = 8192;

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
        string rawBaseUrl = string.IsNullOrWhiteSpace(settings.LabelaryBaseUrl)
            ? new AppSettings().LabelaryBaseUrl
            : settings.LabelaryBaseUrl;

        if (!TryValidateBaseUrl(rawBaseUrl, out string normalizedBaseUrl, out string? urlError))
        {
            return new RenderOutput(false, [], "LABELARY_INVALID_URL", urlError);
        }

        ZplDimensions dims = ZplDimensionEstimator.Estimate(rawPayload, job.RenderParameters, settings.DefaultZplDpmm);
        Directory.CreateDirectory(pageOutputDir);
        DeleteExistingPageFiles(pageOutputDir);

        return await RenderPagesAsync(
            job.Id,
            normalizedBaseUrl,
            dims,
            rawPayload,
            settings.LabelaryPageTimeout,
            pageOutputDir,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<RenderOutput> RenderPagesAsync(
        Guid jobId,
        string normalizedBaseUrl,
        ZplDimensions dims,
        byte[] rawPayload,
        TimeSpan pageTimeout,
        string pageOutputDir,
        CancellationToken cancellationToken)
    {
        var renderedPages = new List<RenderedPage>();
        int totalPages = 1;

        for (int pageIndex = 0; pageIndex < totalPages; pageIndex++)
        {
            string routeUrl = BuildPageUrl(normalizedBaseUrl, dims, pageIndex);
            PageFetchResult fetchResult = await FetchPageAsync(
                routeUrl,
                rawPayload,
                pageTimeout,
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
                jobId,
                pageIndex,
                pageOutputDir,
                fetchResult.PngBytes,
                fetchResult.Width,
                fetchResult.Height,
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

    private static bool TryValidateBaseUrl(string rawBaseUrl, out string normalizedBaseUrl, out string? errorMessage)
    {
        if (!Uri.TryCreate(rawBaseUrl.Trim(), UriKind.Absolute, out Uri? baseUri)
            || string.IsNullOrWhiteSpace(baseUri.Host))
        {
            normalizedBaseUrl = string.Empty;
            errorMessage = "Labelary 服务地址必须是有效的绝对 URL。";
            return false;
        }

        bool isHttps = string.Equals(baseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        bool isLoopbackHttp = string.Equals(baseUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && baseUri.IsLoopback;

        if (!isHttps && !isLoopbackHttp)
        {
            normalizedBaseUrl = string.Empty;
            errorMessage = "Labelary 服务地址仅允许 HTTPS，或本机回环地址的 HTTP。";
            return false;
        }

        if (!string.IsNullOrEmpty(baseUri.UserInfo)
            || !string.IsNullOrEmpty(baseUri.Query)
            || !string.IsNullOrEmpty(baseUri.Fragment))
        {
            normalizedBaseUrl = string.Empty;
            errorMessage = "Labelary 服务地址不允许包含凭据、查询参数或片段。";
            return false;
        }

        normalizedBaseUrl = baseUri.AbsoluteUri.TrimEnd('/');
        errorMessage = null;
        return true;
    }

    private static async Task<RenderedPage?> TryWriteRenderedPageAsync(
        Guid jobId,
        int pageIndex,
        string pageOutputDir,
        byte[] pngBytes,
        int width,
        int height,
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

        return new RenderedPage(jobId, pageIndex, outputPath, width, height);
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
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linkedCts.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return await BuildHttpErrorResultAsync(response, linkedCts.Token).ConfigureAwait(false);
            }

            return await ReadAndValidateImageAsync(response, linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return new PageFetchResult(
                false,
                [],
                0,
                0,
                null,
                "LABELARY_TIMEOUT",
                string.Create(CultureInfo.InvariantCulture, $"Labelary 请求超时（超过 {pageTimeout.TotalSeconds:0.#} 秒）。"));
        }
        catch (HttpRequestException ex)
        {
            LogLabelaryHttpError(_logger, url, ex);
            return new PageFetchResult(false, [], 0, 0, null, "LABELARY_HTTP_ERROR", ex.Message);
        }
    }

    private static async Task<PageFetchResult> ReadAndValidateImageAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is > MaxPngResponseBytes)
        {
            return CreateResponseTooLargeResult();
        }

        Stream responseStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (responseStream.ConfigureAwait(false))
        {
            (byte[] pngBytes, bool truncated) = await ReadBoundedBytesAsync(
                responseStream,
                MaxPngResponseBytes,
                cancellationToken).ConfigureAwait(false);

            if (truncated)
            {
                return CreateResponseTooLargeResult();
            }

            SKImageInfo info = SKBitmap.DecodeBounds(pngBytes);
            if (info.Width <= 0 || info.Height <= 0 || info.Width > MaxImageDimension || info.Height > MaxImageDimension)
            {
                return new PageFetchResult(
                    false,
                    [],
                    0,
                    0,
                    null,
                    "LABELARY_INVALID_IMAGE",
                    string.Create(CultureInfo.InvariantCulture, $"Labelary 返回的图像无效或尺寸超出限制（{MaxImageDimension}px）。"));
            }

            int? totalCount = ParseTotalCount(response);
            return new PageFetchResult(true, pngBytes, info.Width, info.Height, totalCount, null, null);
        }
    }

    private static async Task<PageFetchResult> BuildHttpErrorResultAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        int statusCode = (int)response.StatusCode;
        Stream errorStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (errorStream.ConfigureAwait(false))
        {
            (byte[] bodyBytes, bool bytesTruncated) = await ReadBoundedBytesAsync(
                errorStream,
                MaxErrorBodyBytes,
                cancellationToken).ConfigureAwait(false);

            string body = Encoding.UTF8.GetString(bodyBytes).Trim();
            if (body.Length > MaxErrorBodyChars)
            {
                int cutLength = char.IsHighSurrogate(body[MaxErrorBodyChars - 1])
                    ? MaxErrorBodyChars - 1
                    : MaxErrorBodyChars;
                body = string.Concat(body.AsSpan(0, cutLength), "...");
            }
            else if (bytesTruncated && body.Length > 0)
            {
                body += "...";
            }

            string message = string.IsNullOrWhiteSpace(body)
                ? string.Create(CultureInfo.InvariantCulture, $"Labelary 服务返回 HTTP {statusCode}。")
                : string.Create(CultureInfo.InvariantCulture, $"Labelary 服务错误 (HTTP {statusCode})：{body}");
            return new PageFetchResult(
                false,
                [],
                0,
                0,
                null,
                string.Create(CultureInfo.InvariantCulture, $"LABELARY_HTTP_{statusCode}"),
                message);
        }
    }

    private static PageFetchResult CreateResponseTooLargeResult()
        => new(
            false,
            [],
            0,
            0,
            null,
            "LABELARY_RESPONSE_TOO_LARGE",
            string.Create(CultureInfo.InvariantCulture, $"Labelary 响应体超过最大限制（{MaxPngResponseBytes} 字节）。"));

    private static async Task<(byte[] Bytes, bool Truncated)> ReadBoundedBytesAsync(
        Stream stream,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        using var memory = new MemoryStream();
        byte[] buffer = new byte[Math.Min(ReadChunkSize, maxBytes)];
        int totalRead = 0;

        while (true)
        {
            int remaining = maxBytes - totalRead;
            int toRead = remaining == 0 ? 1 : Math.Min(buffer.Length, remaining);
            int bytesRead = await stream.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken).ConfigureAwait(false);
            if (bytesRead <= 0)
            {
                return (memory.ToArray(), false);
            }

            if (remaining == 0)
            {
                return (memory.ToArray(), true);
            }

            await memory.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
            totalRead += bytesRead;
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
        int Width,
        int Height,
        int? TotalCount,
        string? ErrorCode,
        string? ErrorMessage);
}
