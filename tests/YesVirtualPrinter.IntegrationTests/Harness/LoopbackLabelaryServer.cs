using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace YesVirtualPrinter.IntegrationTests.Harness;

/// <summary>
/// Loopback HTTP/1.1 test server emulating Labelary endpoints with explicit Dead-Stub verification.
/// </summary>
public sealed class LoopbackLabelaryServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly List<Expectation> _expectations = [];
    private readonly ConcurrentQueue<RecordedLabelaryRequest> _recordedRequests = new();
    private readonly ConcurrentQueue<string> _errors = new();
    private readonly Lock _sync = new();
    private readonly Task? _acceptLoopTask;
    private Func<RecordedLabelaryRequest, LabelaryStubResponse>? _baselineHandler;
    private bool _expectNoRequests;
    private bool _stopped;

    /// <summary>
    /// Initializes a new instance of the <see cref="LoopbackLabelaryServer"/> class and starts listening on <c>127.0.0.1:0</c>.
    /// </summary>
    public LoopbackLabelaryServer()
    {
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        BaseUrl = $"http://127.0.0.1:{Port}";
        _acceptLoopTask = Task.Run(() => AcceptLoopAsync(_shutdownCts.Token), _shutdownCts.Token);
    }

    /// <summary>
    /// Gets the bound loopback TCP port.
    /// </summary>
    public int Port { get; }

    /// <summary>
    /// Gets the base HTTP URL (<c>http://127.0.0.1:{Port}</c>).
    /// </summary>
    public string BaseUrl { get; }

    /// <summary>
    /// Gets a snapshot of all requests received by the server.
    /// </summary>
    public IReadOnlyList<RecordedLabelaryRequest> RecordedRequests => [.. _recordedRequests];

    /// <summary>
    /// Configures a baseline fallback response used when no explicit expectation matches.
    /// </summary>
    /// <param name="handler">Baseline response factory.</param>
    public void SetBaselineHandler(Func<RecordedLabelaryRequest, LabelaryStubResponse> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_sync)
        {
            _baselineHandler = handler;
        }
    }

    /// <summary>
    /// Declares that no HTTP requests may arrive during the test; any received request fails verification.
    /// </summary>
    public void ExpectNoRequests()
    {
        lock (_sync)
        {
            _expectNoRequests = true;
        }
    }

    /// <summary>
    /// Registers an explicit request expectation requiring at least <paramref name="minHits"/> invocations.
    /// </summary>
    /// <param name="path">Expected exact request path.</param>
    /// <param name="handler">Async response handler.</param>
    /// <param name="minHits">Minimum expected hits (defaults to 1 for Dead-Stub detection).</param>
    public void ExpectRequest(
        string path,
        Func<RecordedLabelaryRequest, CancellationToken, Task<LabelaryStubResponse>> handler,
        int minHits = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(handler);

        lock (_sync)
        {
            _expectations.Add(new Expectation(path, handler, minHits));
        }
    }

    /// <summary>
    /// Registers a synchronous PNG response expectation for a Labelary page route.
    /// </summary>
    /// <param name="path">Expected request path.</param>
    /// <param name="pngBytes">PNG payload bytes.</param>
    /// <param name="totalCount">Value emitted in the <c>X-Total-Count</c> header.</param>
    /// <param name="minHits">Minimum expected hits.</param>
    public void ExpectPngPage(string path, byte[] pngBytes, int totalCount = 1, int minHits = 1)
    {
        ArgumentNullException.ThrowIfNull(pngBytes);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["X-Total-Count"] = totalCount.ToString(CultureInfo.InvariantCulture),
        };

        ExpectRequest(
            path,
            (_, _) => Task.FromResult(new LabelaryStubResponse(200, pngBytes, "image/png", headers)),
            minHits);
    }

    /// <summary>
    /// Registers an HTTP error status expectation for a route.
    /// </summary>
    /// <param name="path">Expected request path.</param>
    /// <param name="statusCode">HTTP status code to return.</param>
    /// <param name="body">Diagnostic response body.</param>
    /// <param name="minHits">Minimum expected hits.</param>
    public void ExpectStatus(string path, int statusCode, string body = "", int minHits = 1)
    {
        byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
        ExpectRequest(
            path,
            (_, _) => Task.FromResult(new LabelaryStubResponse(statusCode, bodyBytes, "text/plain")),
            minHits);
    }

    /// <summary>
    /// Stops the server and throws if any Dead Stub, unregistered route, forbidden request, or handler error occurred.
    /// </summary>
    public async Task VerifyAndStopAsync()
    {
        await StopCoreAsync().ConfigureAwait(false);

        List<string> failures = [.. _errors];
        lock (_sync)
        {
            if (_expectNoRequests && !_recordedRequests.IsEmpty)
            {
                failures.Add($"Expected zero requests, but received {_recordedRequests.Count}.");
            }

            foreach (Expectation exp in _expectations)
            {
                if (exp.Hits < exp.MinHits)
                {
                    failures.Add($"Dead Stub: expected at least {exp.MinHits} hit(s) for '{exp.Path}', actual {exp.Hits}.");
                }
            }
        }

        if (failures.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" | ", failures));
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await StopCoreAsync().ConfigureAwait(false);
        _shutdownCts.Dispose();
    }

    private async Task StopCoreAsync()
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        await _shutdownCts.CancelAsync().ConfigureAwait(false);
        _listener.Stop();

        if (_acceptLoopTask is not null)
        {
            try
            {
                await _acceptLoopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected on server shutdown.
            }
            catch (ObjectDisposedException)
            {
                // Expected when listener stops concurrently.
            }
        }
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
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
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
            try
            {
                NetworkStream stream = client.GetStream();
                await using (stream.ConfigureAwait(false))
                {
                    RecordedLabelaryRequest? request = await ReadHttpRequestAsync(stream, ct).ConfigureAwait(false);
                    if (request is null)
                    {
                        return;
                    }

                    _recordedRequests.Enqueue(request);
                    LabelaryStubResponse response = await DispatchRequestAsync(request, ct).ConfigureAwait(false);
                    await WriteHttpResponseAsync(stream, response, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Connection aborted during shutdown.
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException)
            {
                _errors.Enqueue($"HTTP server error: {ex.Message}");
            }
        }
    }

    private async Task<LabelaryStubResponse> DispatchRequestAsync(RecordedLabelaryRequest request, CancellationToken ct)
    {
        Expectation? match = null;
        Func<RecordedLabelaryRequest, LabelaryStubResponse>? baseline = null;

        lock (_sync)
        {
            match = _expectations.FirstOrDefault(e => string.Equals(e.Path, request.Path, StringComparison.OrdinalIgnoreCase));
            baseline = _baselineHandler;
        }

        if (match is not null)
        {
            match.IncrementHits();
            try
            {
                LabelaryStubResponse response = await match.Handler(request, ct).ConfigureAwait(false);
                if (response.Delay is { } delay && delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                }

                return response;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _errors.Enqueue($"Handler exception for '{request.Path}': {ex.Message}");
                return new LabelaryStubResponse(500, Encoding.UTF8.GetBytes(ex.Message), "text/plain");
            }
        }

        if (baseline is not null)
        {
            return baseline(request);
        }

        _errors.Enqueue($"Unregistered Labelary route requested: {request.Method} {request.Path}");
        return new LabelaryStubResponse(404, Encoding.UTF8.GetBytes("Route not registered"), "text/plain");
    }

    private static async Task<RecordedLabelaryRequest?> ReadHttpRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        byte[] buffer = new byte[8192];
        using var memory = new MemoryStream();
        int headerEndIndex = -1;

        while (headerEndIndex < 0)
        {
            int read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0)
            {
                return null;
            }

            await memory.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            headerEndIndex = FindHeaderTerminator(memory.GetBuffer(), (int)memory.Length);
        }

        byte[] rawSoFar = memory.ToArray();
        string headerText = Encoding.ASCII.GetString(rawSoFar, 0, headerEndIndex);
        string[] lines = headerText.Split(["\r\n"], StringSplitOptions.None);
        string[] requestLine = lines[0].Split(' ', 3);
        string method = requestLine[0];
        string path = requestLine.Length > 1 ? requestLine[1] : "/";

        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0)
            {
                headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
        }

        int bodyStart = headerEndIndex + 4;
        int contentLength = headers.TryGetValue("Content-Length", out string? lenStr)
            && int.TryParse(lenStr, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : 0;

        while ((int)memory.Length - bodyStart < contentLength)
        {
            int read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            await memory.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
        }

        byte[] allBytes = memory.ToArray();
        int bodyLen = Math.Min(contentLength, Math.Max(0, allBytes.Length - bodyStart));
        string body = Encoding.UTF8.GetString(allBytes, bodyStart, bodyLen);
        return new RecordedLabelaryRequest(method, path, body, headers);
    }

    private static int FindHeaderTerminator(byte[] data, int length)
    {
        for (int i = 0; i <= length - 4; i++)
        {
            if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
            {
                return i;
            }
        }

        return -1;
    }

    private static async Task WriteHttpResponseAsync(NetworkStream stream, LabelaryStubResponse response, CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {response.StatusCode} {GetReasonPhrase(response.StatusCode)}\r\n");
        sb.Append(CultureInfo.InvariantCulture, $"Content-Type: {response.ContentType}\r\n");
        sb.Append(CultureInfo.InvariantCulture, $"Content-Length: {response.Body.Length}\r\n");
        sb.Append("Connection: close\r\n");

        if (response.Headers is not null)
        {
            foreach (KeyValuePair<string, string> header in response.Headers)
            {
                sb.Append(CultureInfo.InvariantCulture, $"{header.Key}: {header.Value}\r\n");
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

    private static string GetReasonPhrase(int statusCode) => statusCode switch
    {
        200 => "OK",
        400 => "Bad Request",
        404 => "Not Found",
        429 => "Too Many Requests",
        500 => "Internal Server Error",
        _ => "Status",
    };

    private sealed class Expectation(
        string path,
        Func<RecordedLabelaryRequest, CancellationToken, Task<LabelaryStubResponse>> handler,
        int minHits)
    {
        private int _hits;

        public string Path { get; } = path;

        public Func<RecordedLabelaryRequest, CancellationToken, Task<LabelaryStubResponse>> Handler { get; } = handler;

        public int MinHits { get; } = minHits;

        public int Hits => Volatile.Read(ref _hits);

        public void IncrementHits() => Interlocked.Increment(ref _hits);
    }
}
