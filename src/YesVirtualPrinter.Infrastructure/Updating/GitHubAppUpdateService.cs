using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Updating;

namespace YesVirtualPrinter.Infrastructure.Updating;

/// <summary>
/// Implements fail-closed GitHub Releases update checks, SHA-256 verified MSI downloads,
/// stale artifact cleanup, and unprivileged detached MSI handoff launches.
/// </summary>
public sealed partial class GitHubAppUpdateService : IAppUpdateService
{
    private const string UpdatesDirectoryName = "updates";
    private const int MaxRedirects = 5;
    private const int MaxMetadataBytes = 512 * 1024;
    private const int MaxChecksumFileBytes = 64 * 1024;
    private const int StreamBufferSize = 81_920;
    private const string RegistryInstallKeyPath = @"Software\YesVirtualPrinter";
    private const string RegistryInstallDirValueName = "InstallDir";

    private static readonly TimeSpan MetadataTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DownloadIdleReadTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DownloadOverallTimeout = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ProgressEmitInterval = TimeSpan.FromMilliseconds(100);
    private static readonly string[] CleanupPatterns = ["*.msi", "*.tmp"];

    private readonly HttpClient _httpClient;
    private readonly IAppVersionProvider _versionProvider;
    private readonly string _dataDirectory;
    private readonly string _updatesDirectory;
    private readonly Func<string> _executablePathProvider;
    private readonly IDetachedProcessStarter _detachedProcessStarter;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<GitHubAppUpdateService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="GitHubAppUpdateService"/> class.
    /// </summary>
    /// <param name="httpClient">Shared HTTP client (with auto-redirect disabled).</param>
    /// <param name="versionProvider">Running application version provider.</param>
    /// <param name="dataDirectory">User-private application persistence root directory.</param>
    /// <param name="executablePathProvider">Delegate returning the running executable path.</param>
    /// <param name="detachedProcessStarter">Launcher for unprivileged detached handoff processes.</param>
    /// <param name="timeProvider">Time provider used for timeouts and progress throttling.</param>
    /// <param name="logger">Logger instance.</param>
    public GitHubAppUpdateService(
        HttpClient httpClient,
        IAppVersionProvider versionProvider,
        string dataDirectory,
        Func<string> executablePathProvider,
        IDetachedProcessStarter detachedProcessStarter,
        TimeProvider timeProvider,
        ILogger<GitHubAppUpdateService> logger)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(versionProvider);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentNullException.ThrowIfNull(executablePathProvider);
        ArgumentNullException.ThrowIfNull(detachedProcessStarter);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _httpClient = httpClient;
        _versionProvider = versionProvider;
        _dataDirectory = Path.GetFullPath(dataDirectory);
        _updatesDirectory = Path.Combine(_dataDirectory, UpdatesDirectoryName);
        _executablePathProvider = executablePathProvider;
        _detachedProcessStarter = detachedProcessStarter;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    internal GitHubUpdateEndpointOptions EndpointOptions { get; init; } = GitHubUpdateEndpointOptions.Official;

    /// <inheritdoc />
    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        bool includePrereleases,
        string? skippedVersion,
        bool ignoreSkippedVersion,
        CancellationToken cancellationToken = default)
    {
        SemanticVersion currentVersion = _versionProvider.CurrentVersion;
        bool useReleaseList = includePrereleases || currentVersion.IsPrerelease;
        Uri requestUri = useReleaseList ? EndpointOptions.ReleasesListApiUri : EndpointOptions.LatestReleaseApiUri;

        if (!EndpointOptions.ApiUriValidator(requestUri))
        {
            return CreateCheckFailure(currentVersion, "UPDATE_INVALID_URL", "更新接口地址未通过安全校验。");
        }

        try
        {
            return await ExecuteCheckRequestAsync(
                requestUri,
                useReleaseList,
                currentVersion,
                includePrereleases,
                skippedVersion,
                ignoreSkippedVersion,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            LogCheckWarning(_logger, requestUri, "Request timed out");
            return CreateCheckFailure(currentVersion, "UPDATE_TIMEOUT", "检查更新超时，请稍后重试。");
        }
        catch (HttpRequestException ex)
        {
            LogCheckException(_logger, requestUri, ex);
            return CreateCheckFailure(currentVersion, "UPDATE_NETWORK_ERROR", $"无法连接 GitHub 检查更新：{ex.Message}");
        }
        catch (InvalidOperationException ex)
        {
            LogCheckException(_logger, requestUri, ex);
            return CreateCheckFailure(currentVersion, "UPDATE_CHECK_FAILED", ex.Message);
        }
    }

    /// <inheritdoc />
    public async Task<UpdateDownloadResult> DownloadAndVerifyAsync(
        AppUpdateInfo update,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        if (!ValidateUpdateAssetMetadata(update, out string? metadataError))
        {
            return new UpdateDownloadResult(false, ErrorCode: "UPDATE_INVALID_ASSET", ErrorMessage: metadataError);
        }

        if (!EnsureSafeUpdatesDirectory(out string? dirError))
        {
            return new UpdateDownloadResult(false, ErrorCode: "UPDATE_UNSAFE_DIR", ErrorMessage: dirError);
        }

        string tempPath = Path.Combine(_updatesDirectory, $"{update.InstallerFileName}.{Guid.NewGuid():N}.tmp");
        string finalPath = Path.Combine(_updatesDirectory, update.InstallerFileName);

        try
        {
            progress?.Report(new UpdateDownloadProgress(0, null, UpdateDownloadStage.DownloadingChecksum));
            (bool checksumOk, string? expectedSha256, string? checksumCode, string? checksumError) =
                await DownloadAndParseChecksumAsync(update, cancellationToken).ConfigureAwait(false);
            if (!checksumOk || expectedSha256 is null)
            {
                return new UpdateDownloadResult(false, ErrorCode: checksumCode, ErrorMessage: checksumError);
            }

            return await DownloadVerifyAndCommitInstallerAsync(
                update,
                expectedSha256,
                tempPath,
                finalPath,
                progress,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryDeleteFile(tempPath);
            return new UpdateDownloadResult(false, ErrorCode: "UPDATE_CANCELLED", ErrorMessage: "已取消下载。", IsCancelled: true);
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(tempPath);
            return new UpdateDownloadResult(false, ErrorCode: "UPDATE_TIMEOUT", ErrorMessage: "下载更新包超时，请稍后重试。");
        }
        catch (HttpRequestException ex)
        {
            TryDeleteFile(tempPath);
            LogDownloadException(_logger, update.InstallerDownloadUri, ex);
            return new UpdateDownloadResult(false, ErrorCode: "UPDATE_DOWNLOAD_ERROR", ErrorMessage: $"下载更新包失败：{ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDeleteFile(tempPath);
            LogDownloadException(_logger, update.InstallerDownloadUri, ex);
            return new UpdateDownloadResult(false, ErrorCode: "UPDATE_IO_ERROR", ErrorMessage: $"写入更新包失败：{ex.Message}");
        }
    }

    /// <inheritdoc />
    public Task<UpdateLaunchResult> LaunchInstallerAndHandoffAsync(
        string verifiedInstallerPath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!ValidateVerifiedInstallerPath(verifiedInstallerPath, out string? fullInstallerPath, out string? validationError))
        {
            return Task.FromResult(new UpdateLaunchResult(false, "UPDATE_INVALID_INSTALLER", validationError));
        }

        string fallbackExecutablePath;
        try
        {
            fallbackExecutablePath = Path.GetFullPath(_executablePathProvider());
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return Task.FromResult(new UpdateLaunchResult(false, "UPDATE_HANDOFF_FAILED", ex.Message));
        }

        string defaultInstalledExePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Yes Virtual Printer",
            "YesVirtualPrinter.App.exe");

        string? preservedInstallDir = ResolvePreservedInstallDirectory(fallbackExecutablePath, defaultInstalledExePath);

        DetachedProcessRequest request;
        try
        {
            request = UpdateHandoffCommandBuilder.Build(
                Environment.ProcessId,
                fullInstallerPath!,
                preservedInstallDir,
                fallbackExecutablePath,
                defaultInstalledExePath);
        }
        catch (ArgumentException ex)
        {
            return Task.FromResult(new UpdateLaunchResult(false, "UPDATE_HANDOFF_FAILED", ex.Message));
        }

        bool started = _detachedProcessStarter.TryStartDetached(request, out string? launchError);
        if (!started)
        {
            LogHandoffWarning(_logger, launchError ?? "Detached process start returned false.");
            return Task.FromResult(new UpdateLaunchResult(
                false,
                "UPDATE_HANDOFF_FAILED",
                string.IsNullOrWhiteSpace(launchError) ? "无法启动升级交接进程。" : $"无法启动升级交接进程：{launchError}"));
        }

        return Task.FromResult(new UpdateLaunchResult(true));
    }

    /// <inheritdoc />
    public void CleanupStaleUpdateFiles()
    {
        if (!Directory.Exists(_updatesDirectory)
            || HasReparsePoint(_dataDirectory)
            || HasReparsePoint(_updatesDirectory))
        {
            return;
        }

        foreach (string pattern in CleanupPatterns)
        {
            try
            {
                foreach (string file in Directory
                    .EnumerateFiles(_updatesDirectory, pattern, SearchOption.TopDirectoryOnly)
                    .Where(static file => !HasReparsePoint(file)))
                {
                    TryDeleteFile(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogCleanupWarning(_logger, _updatesDirectory, ex);
            }
        }
    }

    private async Task<UpdateCheckResult> ExecuteCheckRequestAsync(
        Uri requestUri,
        bool isReleaseList,
        SemanticVersion currentVersion,
        bool includePrereleases,
        string? skippedVersion,
        bool ignoreSkippedVersion,
        CancellationToken cancellationToken)
    {
        using var timeoutCts = new CancellationTokenSource(MetadataTimeout, _timeProvider);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        using HttpResponseMessage response = await SendWithValidatedRedirectsAsync(
            requestUri,
            isApiRequest: true,
            acceptMediaType: "application/vnd.github+json",
            EndpointOptions.ApiUriValidator,
            linkedCts.Token).ConfigureAwait(false);

        if (!isReleaseList && response.StatusCode == HttpStatusCode.NotFound)
        {
            return new UpdateCheckResult(UpdateCheckStatus.UpToDate, currentVersion, ReleasesPageUri: EndpointOptions.ReleasesPageUri);
        }

        if (IsRateLimited(response))
        {
            LogCheckWarning(_logger, requestUri, $"Rate limited (HTTP {(int)response.StatusCode})");
            return CreateCheckFailure(currentVersion, "UPDATE_RATE_LIMITED", "GitHub API 请求频率已达上限，请稍后再试或打开浏览器查看。");
        }

        if (!response.IsSuccessStatusCode)
        {
            LogCheckWarning(_logger, requestUri, $"HTTP {(int)response.StatusCode}");
            return CreateCheckFailure(
                currentVersion,
                string.Create(CultureInfo.InvariantCulture, $"UPDATE_HTTP_{(int)response.StatusCode}"),
                string.Create(CultureInfo.InvariantCulture, $"检查更新失败（HTTP {(int)response.StatusCode}）。"));
        }

        (byte[] payloadBytes, bool truncated) = await ReadBoundedBytesAsync(response, MaxMetadataBytes, linkedCts.Token).ConfigureAwait(false);
        if (truncated)
        {
            return CreateCheckFailure(currentVersion, "UPDATE_RESPONSE_TOO_LARGE", "GitHub 更新元数据超出大小限制。");
        }

        string json = Encoding.UTF8.GetString(payloadBytes);
        GitHubReleaseParseResult parseResult = GitHubReleaseParser.ParseReleaseResponse(
            json,
            isReleaseList,
            currentVersion,
            includePrereleases,
            EndpointOptions.InitialDownloadUriValidator,
            EndpointOptions.ReleasePageUriValidator);

        return MapParseResult(parseResult, currentVersion, skippedVersion, ignoreSkippedVersion);
    }

    private UpdateCheckResult MapParseResult(
        GitHubReleaseParseResult parseResult,
        SemanticVersion currentVersion,
        string? skippedVersion,
        bool ignoreSkippedVersion)
    {
        if (parseResult.ErrorCode is not null)
        {
            return CreateCheckFailure(currentVersion, parseResult.ErrorCode, parseResult.ErrorMessage ?? "解析更新响应失败。");
        }

        if (parseResult.BestUpdate is not { } bestUpdate)
        {
            if (!string.IsNullOrWhiteSpace(parseResult.IncompleteNewerVersionTag))
            {
                return CreateCheckFailure(
                    currentVersion,
                    "UPDATE_ASSETS_INCOMPLETE",
                    $"检测到新版本 {parseResult.IncompleteNewerVersionTag}，但缺少 MSI 安装包或 SHA256SUMS.txt 校验文件。");
            }

            return new UpdateCheckResult(UpdateCheckStatus.UpToDate, currentVersion, ReleasesPageUri: EndpointOptions.ReleasesPageUri);
        }

        if (!ignoreSkippedVersion
            && SemanticVersion.TryParse(skippedVersion, out SemanticVersion? parsedSkipped)
            && parsedSkipped is not null
            && bestUpdate.Version == parsedSkipped)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.Skipped,
                currentVersion,
                AvailableUpdate: bestUpdate,
                ReleasesPageUri: bestUpdate.ReleasePageUri);
        }

        return new UpdateCheckResult(
            UpdateCheckStatus.UpdateAvailable,
            currentVersion,
            AvailableUpdate: bestUpdate,
            ReleasesPageUri: bestUpdate.ReleasePageUri);
    }

    private async Task<(bool Success, string? ExpectedSha256, string? ErrorCode, string? ErrorMessage)> DownloadAndParseChecksumAsync(
        AppUpdateInfo update,
        CancellationToken cancellationToken)
    {
        using var timeoutCts = new CancellationTokenSource(MetadataTimeout, _timeProvider);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        using HttpResponseMessage response = await SendWithValidatedRedirectsAsync(
            update.ChecksumDownloadUri,
            isApiRequest: false,
            acceptMediaType: "text/plain",
            EndpointOptions.RedirectDownloadUriValidator,
            linkedCts.Token).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            return (
                false,
                null,
                "UPDATE_CHECKSUM_MISSING",
                string.Create(CultureInfo.InvariantCulture, $"无法下载 SHA256SUMS.txt 校验文件（HTTP {(int)response.StatusCode}），已拒绝安装。"));
        }

        (byte[] checksumBytes, bool truncated) = await ReadBoundedBytesAsync(response, MaxChecksumFileBytes, linkedCts.Token).ConfigureAwait(false);
        if (truncated)
        {
            return (false, null, "UPDATE_CHECKSUM_INVALID", "SHA256SUMS.txt 文件超过大小限制，已拒绝安装。");
        }

        string checksumText = Encoding.UTF8.GetString(checksumBytes);
        if (!UpdateChecksumVerifier.TryParseExpectedSha256(checksumText, update.InstallerFileName, out string? expectedHex, out string? parseError))
        {
            return (false, null, "UPDATE_CHECKSUM_INVALID", parseError ?? "SHA256SUMS.txt 校验失败，已拒绝安装。");
        }

        return (true, expectedHex, null, null);
    }

    private async Task<UpdateDownloadResult> DownloadVerifyAndCommitInstallerAsync(
        AppUpdateInfo update,
        string expectedSha256,
        string tempPath,
        string finalPath,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var overallTimeoutCts = new CancellationTokenSource(DownloadOverallTimeout, _timeProvider);
        using var overallLinkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, overallTimeoutCts.Token);

        using HttpResponseMessage response = await SendWithValidatedRedirectsAsync(
            update.InstallerDownloadUri,
            isApiRequest: false,
            acceptMediaType: "application/octet-stream",
            EndpointOptions.RedirectDownloadUriValidator,
            overallLinkedCts.Token).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            return new UpdateDownloadResult(
                false,
                ErrorCode: string.Create(CultureInfo.InvariantCulture, $"UPDATE_DOWNLOAD_HTTP_{(int)response.StatusCode}"),
                ErrorMessage: string.Create(CultureInfo.InvariantCulture, $"下载更新包失败（HTTP {(int)response.StatusCode}）。"));
        }

        if (response.Content.Headers.ContentLength is { } contentLength && contentLength > EndpointOptions.MaxInstallerBytes)
        {
            return new UpdateDownloadResult(false, ErrorCode: "UPDATE_INSTALLER_TOO_LARGE", ErrorMessage: "更新包超出允许的最大体积限制。");
        }

        long? totalBytes = response.Content.Headers.ContentLength ?? update.InstallerSizeBytes;
        byte[] computedHash = await StreamToTempAndHashAsync(response, tempPath, totalBytes, progress, overallLinkedCts.Token).ConfigureAwait(false);

        progress?.Report(new UpdateDownloadProgress(totalBytes ?? 0, totalBytes, UpdateDownloadStage.VerifyingChecksum));
        if (!UpdateChecksumVerifier.VerifyHashMatches(expectedSha256, computedHash))
        {
            TryDeleteFile(tempPath);
            LogChecksumMismatch(_logger, update.InstallerFileName);
            return new UpdateDownloadResult(
                false,
                ErrorCode: "UPDATE_CHECKSUM_MISMATCH",
                ErrorMessage: "安装包 SHA-256 校验不匹配，已删除文件并中止安装。");
        }

        File.Move(tempPath, finalPath, overwrite: true);
        return new UpdateDownloadResult(true, finalPath, expectedSha256);
    }

    private async Task<byte[]> StreamToTempAndHashAsync(
        HttpResponseMessage response,
        string tempPath,
        long? totalBytes,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[StreamBufferSize];
        long totalRead = 0;
        DateTimeOffset lastProgressReport = _timeProvider.GetUtcNow();

        progress?.Report(new UpdateDownloadProgress(0, totalBytes, UpdateDownloadStage.DownloadingInstaller));

        Stream networkStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (networkStream.ConfigureAwait(false))
        {
            var fileStream = new FileStream(
                tempPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                StreamBufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using (fileStream.ConfigureAwait(false))
            {
                while (true)
                {
                    using var readTimeoutCts = new CancellationTokenSource(DownloadIdleReadTimeout, _timeProvider);
                    using var readLinkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, readTimeoutCts.Token);

                    int bytesRead = await networkStream.ReadAsync(buffer, readLinkedCts.Token).ConfigureAwait(false);
                    if (bytesRead <= 0)
                    {
                        break;
                    }

                    totalRead += bytesRead;
                    if (totalRead > EndpointOptions.MaxInstallerBytes)
                    {
                        throw new InvalidDataException("Installer download exceeded maximum allowed size.");
                    }

                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                    hasher.AppendData(buffer, 0, bytesRead);

                    DateTimeOffset now = _timeProvider.GetUtcNow();
                    if (progress is not null && now - lastProgressReport >= ProgressEmitInterval)
                    {
                        lastProgressReport = now;
                        progress.Report(new UpdateDownloadProgress(totalRead, totalBytes, UpdateDownloadStage.DownloadingInstaller));
                    }
                }

                await fileStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        progress?.Report(new UpdateDownloadProgress(totalRead, totalBytes ?? totalRead, UpdateDownloadStage.DownloadingInstaller));
        return hasher.GetHashAndReset();
    }

    private async Task<HttpResponseMessage> SendWithValidatedRedirectsAsync(
        Uri initialUri,
        bool isApiRequest,
        string acceptMediaType,
        Func<Uri, bool> redirectUriValidator,
        CancellationToken cancellationToken)
    {
        Uri currentUri = initialUri;
        bool sendApiHeaders = isApiRequest;

        for (int hop = 0; hop <= MaxRedirects; hop++)
        {
            using var request = CreateRequest(currentUri, sendApiHeaders, acceptMediaType);
            HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!IsRedirectStatus(response.StatusCode))
            {
                return response;
            }

            Uri? location = response.Headers.Location;
            response.Dispose();

            if (hop == MaxRedirects)
            {
                throw new HttpRequestException("Too many redirects while contacting GitHub.");
            }

            if (location is null)
            {
                throw new HttpRequestException("GitHub redirect response did not include a Location header.");
            }

            Uri nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
            if (!redirectUriValidator(nextUri))
            {
                throw new HttpRequestException($"Blocked disallowed redirect target host: {nextUri.Host}");
            }

            currentUri = nextUri;
            sendApiHeaders = false;
        }

        throw new HttpRequestException("Exceeded maximum redirect count.");
    }

    private HttpRequestMessage CreateRequest(Uri uri, bool isApiRequest, string acceptMediaType)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.Clear();
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("YesVirtualPrinter", _versionProvider.CurrentVersion.NormalizedVersion));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(acceptMediaType));
        if (isApiRequest)
        {
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        }

        return request;
    }

    private bool ValidateUpdateAssetMetadata(AppUpdateInfo update, out string? errorMessage)
    {
        if (!UpdateChecksumVerifier.IsSafePlainFileName(update.InstallerFileName)
            || !update.InstallerFileName.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = "安装包文件名未通过安全校验。";
            return false;
        }

        if (!EndpointOptions.InitialDownloadUriValidator(update.InstallerDownloadUri)
            || !EndpointOptions.InitialDownloadUriValidator(update.ChecksumDownloadUri))
        {
            errorMessage = "安装包或校验文件下载地址不在官方 GitHub 白名单内。";
            return false;
        }

        errorMessage = null;
        return true;
    }

    private bool EnsureSafeUpdatesDirectory(out string? errorMessage)
    {
        try
        {
            if (HasReparsePoint(_dataDirectory))
            {
                errorMessage = "应用数据目录包含符号链接/联接点，已中止更新下载。";
                return false;
            }

            Directory.CreateDirectory(_updatesDirectory);
            if (HasReparsePoint(_updatesDirectory))
            {
                errorMessage = "更新缓存目录包含符号链接/联接点，已中止更新下载。";
                return false;
            }

            errorMessage = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errorMessage = $"无法创建更新缓存目录：{ex.Message}";
            return false;
        }
    }

    private bool ValidateVerifiedInstallerPath(string verifiedInstallerPath, out string? fullPath, out string? errorMessage)
    {
        fullPath = null;
        if (string.IsNullOrWhiteSpace(verifiedInstallerPath)
            || !verifiedInstallerPath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = "无效的安装包路径。";
            return false;
        }

        try
        {
            string candidateFull = Path.GetFullPath(verifiedInstallerPath);
            string updatesPrefix = EnsureTrailingSeparator(Path.GetFullPath(_updatesDirectory));
            if (!candidateFull.StartsWith(updatesPrefix, StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = "安装包不在受信任的更新缓存目录内。";
                return false;
            }

            if (HasReparsePoint(_dataDirectory) || HasReparsePoint(_updatesDirectory) || HasReparsePoint(candidateFull))
            {
                errorMessage = "安装包路径包含符号链接/联接点，已拒绝启动安装。";
                return false;
            }

            if (!File.Exists(candidateFull))
            {
                errorMessage = "未找到已校验的安装包文件，请重新下载。";
                return false;
            }

            fullPath = candidateFull;
            errorMessage = null;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            errorMessage = "安装包路径格式无效。";
            return false;
        }
    }

    private static string? ResolvePreservedInstallDirectory(string currentExecutablePath, string defaultInstalledExecutablePath)
    {
        string? runningDir = Path.GetDirectoryName(currentExecutablePath);
        if (string.IsNullOrWhiteSpace(runningDir))
        {
            return null;
        }

        string normalizedRunningDir = TrimTrailingSeparators(Path.GetFullPath(runningDir));

        string? defaultDir = Path.GetDirectoryName(defaultInstalledExecutablePath);
        if (!string.IsNullOrWhiteSpace(defaultDir)
            && string.Equals(normalizedRunningDir, TrimTrailingSeparators(Path.GetFullPath(defaultDir)), StringComparison.OrdinalIgnoreCase))
        {
            return normalizedRunningDir;
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                using RegistryKey? key = Registry.LocalMachine.OpenSubKey(RegistryInstallKeyPath, writable: false);
                if (key?.GetValue(RegistryInstallDirValueName) is string registeredDir
                    && !string.IsNullOrWhiteSpace(registeredDir))
                {
                    string normalizedRegisteredDir = TrimTrailingSeparators(Path.GetFullPath(registeredDir));
                    if (string.Equals(normalizedRunningDir, normalizedRegisteredDir, StringComparison.OrdinalIgnoreCase))
                    {
                        return normalizedRunningDir;
                    }
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or ArgumentException)
            {
                // Ignore registry read failure; installer falls back to MSI default/RegistrySearch.
            }
        }

        return null;
    }

    private UpdateCheckResult CreateCheckFailure(SemanticVersion currentVersion, string errorCode, string message)
        => new(UpdateCheckStatus.Failed, currentVersion, ErrorCode: errorCode, ErrorMessage: message, ReleasesPageUri: EndpointOptions.ReleasesPageUri);

    private static bool IsRedirectStatus(HttpStatusCode statusCode)
        => statusCode is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    private static bool IsRateLimited(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            return true;
        }

        return response.StatusCode == HttpStatusCode.Forbidden
               && response.Headers.TryGetValues("X-RateLimit-Remaining", out IEnumerable<string>? values)
               && string.Equals(values.FirstOrDefault()?.Trim(), "0", StringComparison.Ordinal);
    }

    private static async Task<(byte[] Bytes, bool Truncated)> ReadBoundedBytesAsync(
        HttpResponseMessage response,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is { } contentLength && contentLength > maxBytes)
        {
            return ([], true);
        }

        Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var memory = new MemoryStream();
            byte[] buffer = new byte[Math.Min(8192, maxBytes)];
            int totalRead = 0;

            while (true)
            {
                int remaining = maxBytes - totalRead;
                int toRead = remaining == 0 ? 1 : Math.Min(buffer.Length, remaining);
                int read = await stream.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken).ConfigureAwait(false);
                if (read <= 0)
                {
                    return (memory.ToArray(), false);
                }

                if (remaining == 0)
                {
                    return (memory.ToArray(), true);
                }

                await memory.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                totalRead += read;
            }
        }
    }

    private static bool HasReparsePoint(string path)
    {
        try
        {
            FileAttributes attributes = File.GetAttributes(path);
            return (attributes & FileAttributes.ReparsePoint) != FileAttributes.None;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return true;
        }
    }

    private static string EnsureTrailingSeparator(string path)
        => path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;

    private static string TrimTrailingSeparators(string path)
    {
        string current = path;
        while (true)
        {
            string next = Path.TrimEndingDirectorySeparator(current);
            if (string.Equals(next, current, StringComparison.Ordinal))
            {
                return current;
            }

            current = next;
        }
    }

    private void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogCleanupWarning(_logger, path, ex);
        }
    }

    [LoggerMessage(EventId = 90, Level = LogLevel.Warning, Message = "Update check warning for {Url}: {Reason}")]
    private static partial void LogCheckWarning(ILogger logger, Uri url, string reason);

    [LoggerMessage(EventId = 91, Level = LogLevel.Warning, Message = "Update check failed for {Url}")]
    private static partial void LogCheckException(ILogger logger, Uri url, Exception exception);

    [LoggerMessage(EventId = 92, Level = LogLevel.Warning, Message = "Update download failed for {Url}")]
    private static partial void LogDownloadException(ILogger logger, Uri url, Exception exception);

    [LoggerMessage(EventId = 93, Level = LogLevel.Warning, Message = "Update installer SHA-256 checksum mismatch for {FileName}")]
    private static partial void LogChecksumMismatch(ILogger logger, string fileName);

    [LoggerMessage(EventId = 94, Level = LogLevel.Warning, Message = "Failed to start update handoff process: {Reason}")]
    private static partial void LogHandoffWarning(ILogger logger, string reason);

    [LoggerMessage(EventId = 95, Level = LogLevel.Warning, Message = "Failed to clean up update file or directory {Path}")]
    private static partial void LogCleanupWarning(ILogger logger, string path, Exception exception);
}
