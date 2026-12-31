using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Updating;
using YesVirtualPrinter.Infrastructure.Pipeline;
using YesVirtualPrinter.Infrastructure.Storage;
using YesVirtualPrinter.Infrastructure.Updating;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;

namespace YesVirtualPrinter.IntegrationTests.Updating;

public sealed class AppUpdateServiceIntegrationTests
{
    [Fact]
    public async Task CheckAndDownload_ViaValidatedRedirect_StripsApiHeadersAndVerifiesSha256()
    {
        using var tempDir = new TempDirectoryScope("update-download-ok");
        using var logGuard = new FakeLogGuard();
        await using var server = new LoopbackUpdateServer();
        CancellationToken ct = TestContext.Current.CancellationToken;

        byte[] msiBytes = Encoding.UTF8.GetBytes("FAKE-MSI-CONTENT-1.2.0-" + new string('X', 2048));
        string sha256Hex = Convert.ToHexStringLower(SHA256.HashData(msiBytes));
        string checksumText = $"{sha256Hex}  YesVirtualPrinter-1.2.0-win-x64.msi\n";

        string latestJson = BuildLatestReleaseJson(server.BaseUrl, msiBytes.Length, checksumText);
        ConfigureHappyPathRoutes(server, latestJson, checksumText, msiBytes);

        using var httpClient = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
        var starter = new RecordingDetachedProcessStarter();
        GitHubAppUpdateService service = CreateService(httpClient, server, tempDir.DirectoryPath, starter, logGuard);

        UpdateCheckResult check = await service.CheckForUpdatesAsync(false, null, false, ct);
        check.Status.ShouldBe(UpdateCheckStatus.UpdateAvailable);
        check.AvailableUpdate.ShouldNotBeNull();

        List<UpdateDownloadProgress> progressEvents = [];
        UpdateDownloadResult download = await service.DownloadAndVerifyAsync(check.AvailableUpdate, new SyncProgress(progressEvents.Add), ct);
        download.Success.ShouldBeTrue();
        download.VerifiedSha256.ShouldBe(sha256Hex);
        download.InstallerFilePath.ShouldNotBeNull();
        File.Exists(download.InstallerFilePath).ShouldBeTrue();
        (await File.ReadAllBytesAsync(download.InstallerFilePath, ct)).ShouldBe(msiBytes);
        progressEvents.ShouldContain(static p => p.Stage == UpdateDownloadStage.DownloadingChecksum);
        progressEvents.ShouldContain(static p => p.Stage == UpdateDownloadStage.DownloadingInstaller);
        progressEvents.ShouldContain(static p => p.Stage == UpdateDownloadStage.VerifyingChecksum);

        AssertApiAndRedirectHeaders(server);

        UpdateLaunchResult launch = await service.LaunchInstallerAndHandoffAsync(download.InstallerFilePath, ct);
        launch.Success.ShouldBeTrue();
        starter.Requests.Count.ShouldBe(1);
        starter.Requests[0].EnvironmentVariables!["YVP_MSI_PATH"].ShouldBe(download.InstallerFilePath);

        logGuard.AssertClean();
    }

    private static string BuildLatestReleaseJson(string baseUrl, int msiSize, string checksumText)
        => $$"""
            {
              "tag_name": "v1.2.0",
              "name": "Yes Virtual Printer v1.2.0",
              "draft": false,
              "prerelease": false,
              "html_url": "{{baseUrl}}/yescco/YesVirtualPrinter/releases/tag/v1.2.0",
              "body": "- Feature A",
              "assets": [
                { "name": "YesVirtualPrinter-1.2.0-win-x64.msi", "size": {{msiSize}}, "browser_download_url": "{{baseUrl}}/download/v1.2.0/YesVirtualPrinter-1.2.0-win-x64.msi" },
                { "name": "SHA256SUMS.txt", "size": {{Encoding.UTF8.GetByteCount(checksumText)}}, "browser_download_url": "{{baseUrl}}/download/v1.2.0/SHA256SUMS.txt" }
              ]
            }
            """;

    private static void ConfigureHappyPathRoutes(LoopbackUpdateServer server, string latestJson, string checksumText, byte[] msiBytes)
    {
        server.Map("/api/latest", _ => new StubHttpResponse(200, "application/json", Encoding.UTF8.GetBytes(latestJson)));
        server.Map("/download/v1.2.0/SHA256SUMS.txt", _ => new StubHttpResponse(200, "text/plain", Encoding.UTF8.GetBytes(checksumText)));
        server.Map("/download/v1.2.0/YesVirtualPrinter-1.2.0-win-x64.msi", _ => new StubHttpResponse(
            302,
            "text/plain",
            [],
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Location"] = $"{server.BaseUrl}/cdn/YesVirtualPrinter-1.2.0-win-x64.msi",
            }));
        server.Map("/cdn/YesVirtualPrinter-1.2.0-win-x64.msi", _ => new StubHttpResponse(200, "application/octet-stream", msiBytes));
    }

    private static void AssertApiAndRedirectHeaders(LoopbackUpdateServer server)
    {
        RecordedRequest apiReq = server.Requests.First(static r => string.Equals(r.Path, "/api/latest", StringComparison.Ordinal));
        apiReq.Headers["User-Agent"].ShouldContain("YesVirtualPrinter/1.0.0");
        apiReq.Headers["X-GitHub-Api-Version"].ShouldBe("2022-11-28");

        RecordedRequest cdnReq = server.Requests.First(static r => string.Equals(r.Path, "/cdn/YesVirtualPrinter-1.2.0-win-x64.msi", StringComparison.Ordinal));
        cdnReq.Headers.ContainsKey("X-GitHub-Api-Version").ShouldBeFalse();
    }

    [Fact]
    public async Task CheckForUpdates_Handles404AsUpToDateRateLimitAndPrereleaseList()
    {
        using var tempDir = new TempDirectoryScope("update-check-codes");
        using var logGuard = new FakeLogGuard();
        await using var server = new LoopbackUpdateServer();
        CancellationToken ct = TestContext.Current.CancellationToken;

        server.Map("/api/latest", _ => new StubHttpResponse(404, "application/json", "{}"u8.ToArray()));
        server.Map("/api/list", _ => new StubHttpResponse(
            403,
            "application/json",
            "{}"u8.ToArray(),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["X-RateLimit-Remaining"] = "0" }));

        using var httpClient = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
        GitHubAppUpdateService service = CreateService(httpClient, server, tempDir.DirectoryPath, new RecordingDetachedProcessStarter(), logGuard);

        UpdateCheckResult notFound = await service.CheckForUpdatesAsync(false, null, false, ct);
        notFound.Status.ShouldBe(UpdateCheckStatus.UpToDate);

        UpdateCheckResult rateLimited = await service.CheckForUpdatesAsync(true, null, false, ct);
        rateLimited.Status.ShouldBe(UpdateCheckStatus.Failed);
        rateLimited.ErrorCode.ShouldBe("UPDATE_RATE_LIMITED");

        logGuard.AssertClean();
    }

    [Fact]
    public async Task DownloadAndVerify_FailsClosedOnChecksumMismatchMissingChecksumBlockedRedirectAndSizeCap()
    {
        using var tempDir = new TempDirectoryScope("update-fail-closed");
        using var logGuard = new FakeLogGuard();
        await using var server = new LoopbackUpdateServer();
        CancellationToken ct = TestContext.Current.CancellationToken;

        byte[] msiBytes = Encoding.UTF8.GetBytes("MSI-PAYLOAD");
        string wrongHash = new('0', 64);
        string validHash = Convert.ToHexStringLower(SHA256.HashData(msiBytes));

        server.Map("/sums-wrong.txt", _ => new StubHttpResponse(200, "text/plain", Encoding.UTF8.GetBytes($"{wrongHash}  YesVirtualPrinter-1.2.0-win-x64.msi\n")));
        server.Map("/sums-valid.txt", _ => new StubHttpResponse(200, "text/plain", Encoding.UTF8.GetBytes($"{validHash}  YesVirtualPrinter-1.2.0-win-x64.msi\n")));
        server.Map("/sums-404.txt", _ => new StubHttpResponse(404, "text/plain", []));
        server.Map("/app.msi", _ => new StubHttpResponse(200, "application/octet-stream", msiBytes));
        server.Map("/redirect-evil.msi", _ => new StubHttpResponse(
            302,
            "text/plain",
            [],
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Location"] = "https://evil.example.com/app.msi" }));
        server.Map("/redirect-loop.msi", _ => new StubHttpResponse(
            302,
            "text/plain",
            [],
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Location"] = $"{server.BaseUrl}/redirect-loop.msi" }));

        using var httpClient = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
        GitHubAppUpdateService service = CreateService(httpClient, server, tempDir.DirectoryPath, new RecordingDetachedProcessStarter(), logGuard, maxInstallerBytes: 512);

        UpdateDownloadResult mismatch = await service.DownloadAndVerifyAsync(CreateUpdate(server, "/app.msi", "/sums-wrong.txt"), null, ct);
        mismatch.Success.ShouldBeFalse();
        mismatch.ErrorCode.ShouldBe("UPDATE_CHECKSUM_MISMATCH");

        UpdateDownloadResult missingSums = await service.DownloadAndVerifyAsync(CreateUpdate(server, "/app.msi", "/sums-404.txt"), null, ct);
        missingSums.Success.ShouldBeFalse();
        missingSums.ErrorCode.ShouldBe("UPDATE_CHECKSUM_MISSING");

        UpdateDownloadResult blockedRedirect = await service.DownloadAndVerifyAsync(CreateUpdate(server, "/redirect-evil.msi", "/sums-valid.txt"), null, ct);
        blockedRedirect.Success.ShouldBeFalse();
        blockedRedirect.ErrorCode.ShouldBe("UPDATE_DOWNLOAD_ERROR");

        UpdateDownloadResult redirectLoop = await service.DownloadAndVerifyAsync(CreateUpdate(server, "/redirect-loop.msi", "/sums-valid.txt"), null, ct);
        redirectLoop.Success.ShouldBeFalse();
        redirectLoop.ErrorCode.ShouldBe("UPDATE_DOWNLOAD_ERROR");

        // Ensure oversized download is rejected.
        GitHubAppUpdateService smallCapService = CreateService(httpClient, server, tempDir.DirectoryPath, new RecordingDetachedProcessStarter(), logGuard, maxInstallerBytes: 4);
        UpdateDownloadResult tooLarge = await smallCapService.DownloadAndVerifyAsync(CreateUpdate(server, "/app.msi", "/sums-valid.txt"), null, ct);
        tooLarge.Success.ShouldBeFalse();
        tooLarge.ErrorCode.ShouldBe("UPDATE_INSTALLER_TOO_LARGE");

        // No leftover .tmp or .msi files in updates directory.
        string updatesDir = Path.Combine(tempDir.DirectoryPath, "updates");
        Directory.EnumerateFiles(updatesDir, "*").ShouldBeEmpty();

        logGuard.AssertClean();
    }

    [Fact]
    public async Task CleanupAndLaunchContainment_DeletesStaleFilesAndRejectsOutsidePaths()
    {
        using var tempDir = new TempDirectoryScope("update-cleanup-contain");
        using var logGuard = new FakeLogGuard();
        await using var server = new LoopbackUpdateServer();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string updatesDir = Path.Combine(tempDir.DirectoryPath, "updates");
        Directory.CreateDirectory(updatesDir);
        string staleMsi = Path.Combine(updatesDir, "old.msi");
        string staleTmp = Path.Combine(updatesDir, "partial.tmp");
        string outsideMsi = tempDir.GetPath("outside.msi");
        await File.WriteAllBytesAsync(staleMsi, [1, 2, 3], ct);
        await File.WriteAllBytesAsync(staleTmp, [4, 5, 6], ct);
        await File.WriteAllBytesAsync(outsideMsi, [7, 8, 9], ct);

        using var httpClient = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
        GitHubAppUpdateService service = CreateService(httpClient, server, tempDir.DirectoryPath, new RecordingDetachedProcessStarter(), logGuard);

        UpdateLaunchResult outsideLaunch = await service.LaunchInstallerAndHandoffAsync(outsideMsi, ct);
        outsideLaunch.Success.ShouldBeFalse();
        outsideLaunch.ErrorCode.ShouldBe("UPDATE_INVALID_INSTALLER");

        service.CleanupStaleUpdateFiles();
        File.Exists(staleMsi).ShouldBeFalse();
        File.Exists(staleTmp).ShouldBeFalse();
        File.Exists(outsideMsi).ShouldBeTrue();
        logGuard.AssertClean();
    }

    [Fact]
    public async Task PrintJobPipeline_WaitForIdleAsync_WaitsForActiveRenderAndReturnsFalseOnTimeout()
    {
        using var tempDir = new TempDirectoryScope("pipeline-wait-idle");
        using var logGuard = new FakeLogGuard();
        var timeProvider = new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow);
        CancellationToken ct = TestContext.Current.CancellationToken;

        var repository = new SqliteJobRepository(tempDir.DirectoryPath, timeProvider, logGuard.CreateLogger<SqliteJobRepository>());
        var settingsStore = new JsonSettingsStore(tempDir.DirectoryPath);
        var renderStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowRenderFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var renderer = new BlockingPlainTextRenderer(renderStarted, allowRenderFinish);

        await using var pipeline = new PrintJobPipeline(repository, settingsStore, [renderer], timeProvider, logGuard.CreateLogger<PrintJobPipeline>());
        try
        {
            await pipeline.InitializeAsync(ct);
            _ = await pipeline.EnqueueRawAsync(PrintPayloadSamples.CreatePlainTextSample(), cancellationToken: ct);
            await renderStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

            Task<bool> waitTask = pipeline.WaitForIdleAsync(TimeSpan.FromSeconds(2), ct);
            timeProvider.Advance(TimeSpan.FromSeconds(3));
            bool timedOutResult = await waitTask;
            timedOutResult.ShouldBeFalse();

            allowRenderFinish.TrySetResult();
            bool drainedResult = await pipeline.WaitForIdleAsync(TimeSpan.FromSeconds(5), ct);
            drainedResult.ShouldBeTrue();
            logGuard.AssertClean();
        }
        finally
        {
            allowRenderFinish.TrySetResult();
            SqliteConnection.ClearAllPools();
        }
    }

    private static GitHubAppUpdateService CreateService(
        HttpClient httpClient,
        LoopbackUpdateServer server,
        string dataDir,
        IDetachedProcessStarter starter,
        FakeLogGuard logGuard,
        long maxInstallerBytes = GitHubUpdateEndpointOptions.DefaultMaxInstallerBytes)
    {
        var baseUri = new Uri(server.BaseUrl);
        return new GitHubAppUpdateService(
            httpClient,
            new FixedVersionProvider("1.0.0"),
            dataDir,
            () => Path.Combine(dataDir, "YesVirtualPrinter.App.exe"),
            starter,
            TimeProvider.System,
            logGuard.CreateLogger<GitHubAppUpdateService>())
        {
            EndpointOptions = new GitHubUpdateEndpointOptions
            {
                LatestReleaseApiUri = new Uri($"{server.BaseUrl}/api/latest"),
                ReleasesListApiUri = new Uri($"{server.BaseUrl}/api/list"),
                ReleasesPageUri = new Uri($"{server.BaseUrl}/yescco/YesVirtualPrinter/releases"),
                ApiUriValidator = uri => IsSameLoopbackOrigin(uri, baseUri),
                InitialDownloadUriValidator = uri => IsSameLoopbackOrigin(uri, baseUri),
                RedirectDownloadUriValidator = uri => IsSameLoopbackOrigin(uri, baseUri),
                ReleasePageUriValidator = uri => IsSameLoopbackOrigin(uri, baseUri),
                MaxInstallerBytes = maxInstallerBytes,
            },
        };
    }

    private static AppUpdateInfo CreateUpdate(LoopbackUpdateServer server, string installerPath, string checksumPath)
        => new(
            SemanticVersion.Parse("1.2.0"),
            "v1.2.0",
            "Yes Virtual Printer v1.2.0",
            "Notes",
            new Uri($"{server.BaseUrl}/yescco/YesVirtualPrinter/releases/tag/v1.2.0"),
            "YesVirtualPrinter-1.2.0-win-x64.msi",
            new Uri($"{server.BaseUrl}{installerPath}"),
            null,
            new Uri($"{server.BaseUrl}{checksumPath}"),
            null,
            false);

    private static bool IsSameLoopbackOrigin(Uri candidate, Uri expectedOrigin)
        => candidate.IsAbsoluteUri
           && string.Equals(candidate.Scheme, expectedOrigin.Scheme, StringComparison.OrdinalIgnoreCase)
           && string.Equals(candidate.Host, expectedOrigin.Host, StringComparison.OrdinalIgnoreCase)
           && candidate.Port == expectedOrigin.Port;

    private sealed class FixedVersionProvider(string version) : IAppVersionProvider
    {
        public SemanticVersion CurrentVersion { get; } = SemanticVersion.Parse(version);
        public string DisplayVersion => CurrentVersion.DisplayTag;
    }

    private sealed class RecordingDetachedProcessStarter : IDetachedProcessStarter
    {
        public List<DetachedProcessRequest> Requests { get; } = [];

        public bool TryStartDetached(DetachedProcessRequest request, out string? errorMessage)
        {
            Requests.Add(request);
            errorMessage = null;
            return true;
        }
    }

    private sealed class SyncProgress(Action<UpdateDownloadProgress> handler) : IProgress<UpdateDownloadProgress>
    {
        public void Report(UpdateDownloadProgress value) => handler(value);
    }

    private sealed class BlockingPlainTextRenderer(TaskCompletionSource started, TaskCompletionSource release) : IPrintRenderer
    {
        public bool CanRender(DetectedProtocol protocol) => protocol == DetectedProtocol.PlainText;

        public async Task<RenderOutput> RenderAsync(
            PrintJob job,
            byte[] rawPayload,
            string pageOutputDir,
            CancellationToken cancellationToken = default)
        {
            started.TrySetResult();
            await release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new RenderOutput(true, []);
        }
    }

    private sealed record RecordedRequest(string Path, IReadOnlyDictionary<string, string> Headers);

    private sealed record StubHttpResponse(
        int StatusCode,
        string ContentType,
        byte[] Body,
        IReadOnlyDictionary<string, string>? Headers = null);

    private sealed class LoopbackUpdateServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cts = new();
        private readonly Dictionary<string, Func<RecordedRequest, StubHttpResponse>> _routes = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentQueue<RecordedRequest> _requests = new();
        private readonly Task _acceptTask;

        public LoopbackUpdateServer()
        {
            _listener.Start();
            int port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            BaseUrl = string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{port}");
            _acceptTask = Task.Run(() => AcceptLoopAsync(_cts.Token), _cts.Token);
        }

        public string BaseUrl { get; }
        public IReadOnlyList<RecordedRequest> Requests => [.. _requests];

        public void Map(string path, Func<RecordedRequest, StubHttpResponse> handler) => _routes[path] = handler;

        public async ValueTask DisposeAsync()
        {
            await _cts.CancelAsync().ConfigureAwait(false);
            _listener.Stop();
            try
            {
                await _acceptTask.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                // Expected during shutdown.
            }

            _cts.Dispose();
        }

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
                {
                    break;
                }

                _ = Task.Run(() => HandleClientAsync(client, ct), CancellationToken.None);
            }
        }

        private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
        {
            using (client)
            {
                NetworkStream stream = client.GetStream();
                await using (stream.ConfigureAwait(false))
                {
                    RecordedRequest? request = await ReadRequestAsync(stream, ct).ConfigureAwait(false);
                    if (request is null)
                    {
                        return;
                    }

                    _requests.Enqueue(request);
                    StubHttpResponse response = _routes.TryGetValue(request.Path, out Func<RecordedRequest, StubHttpResponse>? handler)
                        ? handler(request)
                        : new StubHttpResponse(404, "text/plain", "Not Found"u8.ToArray());

                    var sb = new StringBuilder();
                    sb.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {response.StatusCode} Status\r\n");
                    sb.Append(CultureInfo.InvariantCulture, $"Content-Type: {response.ContentType}\r\n");
                    sb.Append(CultureInfo.InvariantCulture, $"Content-Length: {response.Body.Length}\r\n");
                    sb.Append("Connection: close\r\n");
                    if (response.Headers is not null)
                    {
                        foreach (KeyValuePair<string, string> h in response.Headers)
                        {
                            sb.Append(CultureInfo.InvariantCulture, $"{h.Key}: {h.Value}\r\n");
                        }
                    }

                    sb.Append("\r\n");
                    byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
                    await stream.WriteAsync(headerBytes, ct).ConfigureAwait(false);
                    if (response.Body.Length > 0)
                    {
                        await stream.WriteAsync(response.Body, ct).ConfigureAwait(false);
                    }

                    await stream.FlushAsync(ct).ConfigureAwait(false);
                }
            }
        }

        private static async Task<RecordedRequest?> ReadRequestAsync(NetworkStream stream, CancellationToken ct)
        {
            byte[] buffer = new byte[4096];
            using var memory = new MemoryStream();
            int headerEnd = -1;
            while (headerEnd < 0)
            {
                int read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (read == 0)
                {
                    return null;
                }

                await memory.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                headerEnd = FindHeaderEnd(memory.GetBuffer(), (int)memory.Length);
            }

            string text = Encoding.ASCII.GetString(memory.GetBuffer(), 0, headerEnd);
            string[] lines = text.Split("\r\n", StringSplitOptions.None);
            string path = lines[0].Split(' ')[1];
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in lines.Skip(1))
            {
                int colon = line.IndexOf(':', StringComparison.Ordinal);
                if (colon > 0)
                {
                    headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
                }
            }

            return new RecordedRequest(path, headers);
        }

        private static int FindHeaderEnd(byte[] bytes, int length)
        {
            for (int i = 0; i <= length - 4; i++)
            {
                if (bytes[i] == '\r' && bytes[i + 1] == '\n' && bytes[i + 2] == '\r' && bytes[i + 3] == '\n')
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
