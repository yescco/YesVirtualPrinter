using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace YesVirtualPrinter.TestSupport.Harness;

/// <summary>
/// Runtime anti-fake-green log guard wrapping <see cref="FakeLogCollector"/>.
/// Fails verification when any undeclared <see cref="LogLevel.Error"/> or <see cref="LogLevel.Critical"/>
/// log is emitted, or when any declared <see cref="ExpectError(string)"/> expectation was not triggered.
/// </summary>
public sealed class FakeLogGuard : ILoggerFactory, ILoggerProvider
{
    private readonly List<string> _expectedErrorSubstrings = [];
    private readonly Lock _sync = new();
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="FakeLogGuard"/> class.
    /// </summary>
    /// <param name="collector">Optional existing collector instance.</param>
    public FakeLogGuard(FakeLogCollector? collector = null)
    {
        Collector = collector ?? new FakeLogCollector();
    }

    /// <summary>
    /// Gets the underlying <see cref="FakeLogCollector"/> capturing all log records.
    /// </summary>
    public FakeLogCollector Collector { get; }

    /// <summary>
    /// Declares that an <see cref="LogLevel.Error"/> or <see cref="LogLevel.Critical"/> log entry
    /// containing <paramref name="substring"/> is expected during the current test scope.
    /// </summary>
    /// <param name="substring">Required substring to match in the formatted message or exception text.</param>
    public void ExpectError(string substring)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(substring);

        lock (_sync)
        {
            _expectedErrorSubstrings.Add(substring);
        }
    }

    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(categoryName);
        return new FakeLogger(Collector, categoryName);
    }

    /// <inheritdoc />
    public void AddProvider(ILoggerProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
    }

    /// <summary>
    /// Verifies that no undeclared <see cref="LogLevel.Error"/> or <see cref="LogLevel.Critical"/> logs occurred
    /// and that every declared <see cref="ExpectError(string)"/> substring matched at least one error log.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when undeclared error/critical logs exist or expected error logs were not triggered.
    /// </exception>
    public void AssertClean()
    {
        IReadOnlyList<FakeLogRecord> snapshot = Collector.GetSnapshot();
        List<string> expected;

        lock (_sync)
        {
            expected = [.. _expectedErrorSubstrings];
        }

        List<FakeLogRecord> errorRecords = [.. snapshot.Where(static r => r.Level >= LogLevel.Error)];
        List<string> undeclaredErrors = [];

        foreach (FakeLogRecord record in errorRecords)
        {
            string combined = FormatRecordText(record);
            bool isExpected = expected.Any(sub => combined.Contains(sub, StringComparison.Ordinal));
            if (!isExpected)
            {
                undeclaredErrors.Add($"[{record.Level}] ({record.Category}) {combined}");
            }
        }

        List<string> missingExpected = [];
        foreach (string expectedSub in expected)
        {
            bool matched = errorRecords.Any(record =>
                FormatRecordText(record).Contains(expectedSub, StringComparison.Ordinal));
            if (!matched)
            {
                missingExpected.Add(expectedSub);
            }
        }

        if (undeclaredErrors.Count > 0 || missingExpected.Count > 0)
        {
            List<string> reasons = [];
            if (undeclaredErrors.Count > 0)
            {
                reasons.Add($"Undeclared Error/Critical logs ({undeclaredErrors.Count}): {string.Join(" | ", undeclaredErrors)}");
            }

            if (missingExpected.Count > 0)
            {
                reasons.Add($"Expected Error logs not triggered ({missingExpected.Count}): {string.Join(", ", missingExpected)}");
            }

            throw new InvalidOperationException(string.Join("; ", reasons));
        }
    }

    /// <summary>
    /// Verifies log cleanliness on scope exit.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        AssertClean();
    }

    private static string FormatRecordText(FakeLogRecord record)
    {
        return record.Exception is null
            ? record.Message
            : $"{record.Message} {record.Exception}";
    }
}
