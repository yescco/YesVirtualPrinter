using System.Collections.Concurrent;
using YesVirtualPrinter.Core.Abstractions;

namespace YesVirtualPrinter.IntegrationTests.Harness;

/// <summary>
/// Scriptable <see cref="IFileDialogService"/> test double for headless workbench integration tests.
/// </summary>
public sealed class FakeFileDialogService : IFileDialogService
{
    private readonly ConcurrentQueue<string?> _saveResponses = new();
    private readonly ConcurrentQueue<string?> _executableResponses = new();
    private readonly ConcurrentQueue<string> _recordedCalls = new();

    /// <summary>
    /// Gets the ordered list of dialog prompt titles observed during the test.
    /// </summary>
    public IReadOnlyList<string> RecordedCalls => [.. _recordedCalls];

    /// <summary>
    /// Enqueues the path returned by the next <see cref="PickSaveFileAsync"/> call.
    /// </summary>
    /// <param name="filePath">Path to return, or <see langword="null"/> to simulate cancellation.</param>
    public void EnqueueSavePath(string? filePath) => _saveResponses.Enqueue(filePath);

    /// <summary>
    /// Enqueues the path returned by the next <see cref="PickExecutableFileAsync"/> call.
    /// </summary>
    /// <param name="filePath">Path to return, or <see langword="null"/> to simulate cancellation.</param>
    public void EnqueueExecutablePath(string? filePath) => _executableResponses.Enqueue(filePath);

    /// <inheritdoc />
    public Task<string?> PickSaveFileAsync(
        string title,
        string suggestedFileName,
        string extensionFilterName,
        string extension,
        CancellationToken cancellationToken = default)
    {
        _recordedCalls.Enqueue($"Save:{title}:{suggestedFileName}:{extension}");
        return Task.FromResult(_saveResponses.TryDequeue(out string? result) ? result : null);
    }

    /// <inheritdoc />
    public Task<string?> PickExecutableFileAsync(string title, CancellationToken cancellationToken = default)
    {
        _recordedCalls.Enqueue($"OpenExe:{title}");
        return Task.FromResult(_executableResponses.TryDequeue(out string? result) ? result : null);
    }
}
