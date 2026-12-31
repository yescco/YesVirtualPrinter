using Avalonia.Controls;
using Avalonia.Platform.Storage;
using YesVirtualPrinter.Core.Abstractions;

namespace YesVirtualPrinter.App;

/// <summary>
/// Avalonia desktop storage provider implementation of <see cref="IFileDialogService"/>.
/// </summary>
public sealed class AvaloniaFileDialogService : IFileDialogService
{
    private readonly Func<Window?> _mainWindowProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="AvaloniaFileDialogService"/> class.
    /// </summary>
    /// <param name="mainWindowProvider">Delegate returning the active main window for modal dialog ownership.</param>
    public AvaloniaFileDialogService(Func<Window?> mainWindowProvider)
    {
        ArgumentNullException.ThrowIfNull(mainWindowProvider);
        _mainWindowProvider = mainWindowProvider;
    }

    /// <inheritdoc />
    public async Task<string?> PickSaveFileAsync(
        string title,
        string suggestedFileName,
        string extensionFilterName,
        string extension,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Window? owner = _mainWindowProvider();
        if (owner?.StorageProvider is not { CanSave: true } provider)
        {
            return null;
        }

        string normalizedExt = extension.TrimStart('.');
        var options = new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedFileName,
            DefaultExtension = normalizedExt,
            FileTypeChoices =
            [
                new FilePickerFileType(extensionFilterName)
                {
                    Patterns = [$"*.{normalizedExt}"],
                },
            ],
        };

        IStorageFile? file = await provider.SaveFilePickerAsync(options).ConfigureAwait(true);
        return file?.TryGetLocalPath();
    }

    /// <inheritdoc />
    public async Task<string?> PickExecutableFileAsync(string title, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Window? owner = _mainWindowProvider();
        if (owner?.StorageProvider is not { CanOpen: true } provider)
        {
            return null;
        }

        var options = new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("可执行文件")
                {
                    Patterns = ["*.exe"],
                },
            ],
        };

        IReadOnlyList<IStorageFile> files = await provider.OpenFilePickerAsync(options).ConfigureAwait(true);
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }
}
