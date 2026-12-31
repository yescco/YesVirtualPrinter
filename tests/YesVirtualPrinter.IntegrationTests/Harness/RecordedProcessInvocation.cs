using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.IntegrationTests.Harness;

/// <summary>
/// Recorded process invocation observed by <see cref="ControlledFakeProcessLauncher"/>.
/// </summary>
/// <param name="Request">Original <see cref="ProcessRunRequest"/> submitted by production code.</param>
/// <param name="Result">Result returned to the caller.</param>
public sealed record RecordedProcessInvocation(
    ProcessRunRequest Request,
    ProcessRunResult Result);
