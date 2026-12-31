namespace YesVirtualPrinter.TestSupport.Harness;

/// <summary>
/// Creates an isolated temporary directory for a single test scope and deletes it on disposal.
/// </summary>
public sealed class TempDirectoryScope : IDisposable
{
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="TempDirectoryScope"/> class and creates the directory on disk.
    /// </summary>
    /// <param name="prefix">Optional folder name prefix.</param>
    public TempDirectoryScope(string prefix = "yvp-test")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);

        DirectoryPath = Path.Combine(
            Path.GetTempPath(),
            "yvp-tests",
            $"{prefix}-{Guid.NewGuid():N}");

        Directory.CreateDirectory(DirectoryPath);
    }

    /// <summary>
    /// Gets the absolute path of the isolated temporary directory.
    /// </summary>
    public string DirectoryPath { get; }

    /// <summary>
    /// Combines <see cref="DirectoryPath"/> with a relative path segment.
    /// </summary>
    /// <param name="relativePath">Relative file or sub-directory path.</param>
    /// <returns>The combined absolute path.</returns>
    public string GetPath(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        return Path.Combine(DirectoryPath, relativePath);
    }

    /// <summary>
    /// Deletes the temporary directory and all of its contents.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (!Directory.Exists(DirectoryPath))
        {
            return;
        }

        try
        {
            ClearReadOnlyAttributes(DirectoryPath);
            Directory.Delete(DirectoryPath, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup so a lingering file handle does not mask primary test failures.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup on Windows transient handle release.
        }
    }

    private static void ClearReadOnlyAttributes(string rootPath)
    {
        foreach (string file in Directory.EnumerateFiles(rootPath, "*", SearchOption.AllDirectories))
        {
            FileAttributes attributes = File.GetAttributes(file);
            if (attributes.HasFlag(FileAttributes.ReadOnly))
            {
                File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
            }
        }
    }
}
