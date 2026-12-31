using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Abstractions;

/// <summary>
/// Loads and atomically saves <see cref="AppSettings"/>.
/// </summary>
public interface ISettingsStore
{
    /// <summary>
    /// Loads persisted settings or returns defaults when none exist.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The loaded <see cref="AppSettings"/>.</returns>
    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves <paramref name="settings"/> atomically to disk.
    /// </summary>
    /// <param name="settings">Settings to persist.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
}
