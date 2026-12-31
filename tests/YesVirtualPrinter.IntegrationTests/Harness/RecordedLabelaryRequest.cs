namespace YesVirtualPrinter.IntegrationTests.Harness;

/// <summary>
/// Recorded HTTP request received by <see cref="LoopbackLabelaryServer"/>.
/// </summary>
/// <param name="Method">HTTP request method.</param>
/// <param name="Path">Request target path.</param>
/// <param name="Body">Raw UTF-8 request body.</param>
/// <param name="Headers">Case-insensitive request header dictionary.</param>
public sealed record RecordedLabelaryRequest(
    string Method,
    string Path,
    string Body,
    IReadOnlyDictionary<string, string> Headers);
