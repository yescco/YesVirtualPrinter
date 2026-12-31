namespace YesVirtualPrinter.TestSupport.TestData;

/// <summary>
/// Deterministic baseline timestamps shared across test suites without depending on <c>Harness</c>.
/// </summary>
public static class TestTimeBaseline
{
    /// <summary>
    /// Fixed UTC baseline timestamp used to initialize fake clocks and deterministic job fixtures.
    /// </summary>
    public static readonly DateTimeOffset DefaultUtcNow = new(2026, 1, 15, 9, 30, 0, TimeSpan.Zero);
}
