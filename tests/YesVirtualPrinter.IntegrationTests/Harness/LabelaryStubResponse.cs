namespace YesVirtualPrinter.IntegrationTests.Harness;

/// <summary>
/// Response payload returned by a <see cref="LoopbackLabelaryServer"/> stub handler.
/// </summary>
/// <param name="StatusCode">HTTP status code.</param>
/// <param name="Body">Response body bytes.</param>
/// <param name="ContentType">Response <c>Content-Type</c> header value.</param>
/// <param name="Headers">Additional response headers (such as <c>X-Total-Count</c>).</param>
/// <param name="Delay">Optional artificial delay applied before writing the response.</param>
public sealed record LabelaryStubResponse(
    int StatusCode,
    byte[] Body,
    string ContentType = "image/png",
    IReadOnlyDictionary<string, string>? Headers = null,
    TimeSpan? Delay = null);
