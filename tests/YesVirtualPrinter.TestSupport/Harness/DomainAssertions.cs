using Shouldly;

namespace YesVirtualPrinter.TestSupport.Harness;

/// <summary>
/// Reusable domain-focused assertion helpers annotated with <see cref="AssertionMethodAttribute"/>.
/// </summary>
public static class DomainAssertions
{
    /// <summary>
    /// Asserts that <paramref name="value"/> is neither null nor whitespace.
    /// </summary>
    /// <param name="value">The string value to inspect.</param>
    /// <param name="customMessage">Optional failure message.</param>
    [AssertionMethod]
    public static void ShouldNotBeBlank(this string? value, string? customMessage = null)
    {
        value.ShouldNotBeNullOrWhiteSpace(customMessage);
    }

    /// <summary>
    /// Asserts that <paramref name="collection"/> is non-null and contains at least one item.
    /// </summary>
    /// <typeparam name="T">Element type.</typeparam>
    /// <param name="collection">The sequence to inspect.</param>
    /// <param name="customMessage">Optional failure message.</param>
    [AssertionMethod]
    public static void ShouldBeNonEmpty<T>(this IEnumerable<T>? collection, string? customMessage = null)
    {
        collection.ShouldNotBeNull(customMessage);
        collection.ShouldNotBeEmpty(customMessage);
    }

    /// <summary>
    /// Asserts that a file exists at <paramref name="filePath"/> and is non-empty.
    /// </summary>
    /// <param name="filePath">Full path to the file.</param>
    [AssertionMethod]
    public static void ShouldExistAsNonEmptyFile(this string filePath)
    {
        File.Exists(filePath).ShouldBeTrue($"Expected file '{filePath}' to exist.");
        new FileInfo(filePath).Length.ShouldBeGreaterThan(0, $"Expected file '{filePath}' to be non-empty.");
    }
}
