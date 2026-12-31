namespace YesVirtualPrinter.Core.Abstractions;

/// <summary>
/// Abstraction over desktop file picker dialogs for exporting artifacts and selecting executables.
/// </summary>
public interface IFileDialogService
{
    /// <summary>
    /// Opens a save-file dialog to pick an export destination path.
    /// </summary>
    /// <param name="title">Dialog window title.</param>
    /// <param name="suggestedFileName">Default suggested file name.</param>
    /// <param name="extensionFilterName">Human-readable filter label.</param>
    /// <param name="extension">File extension without leading dot (e.g., <c>png</c> or <c>prn</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Selected destination file path, or <see langword="null"/> if cancelled.</returns>
    Task<string?> PickSaveFileAsync(
        string title,
        string suggestedFileName,
        string extensionFilterName,
        string extension,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens an open-file dialog to select an executable (e.g., <c>gswin64c.exe</c>).
    /// </summary>
    /// <param name="title">Dialog window title.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Selected file path, or <see langword="null"/> if cancelled.</returns>
    Task<string?> PickExecutableFileAsync(
        string title,
        CancellationToken cancellationToken = default);
}
