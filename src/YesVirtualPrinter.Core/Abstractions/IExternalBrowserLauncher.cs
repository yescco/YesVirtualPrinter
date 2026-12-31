namespace YesVirtualPrinter.Core.Abstractions;

/// <summary>
/// Opens validated official GitHub Releases pages in the system default browser.
/// </summary>
public interface IExternalBrowserLauncher
{
    /// <summary>
    /// Attempts to open <paramref name="uri"/> in the user's default browser if permitted by URL policy.
    /// </summary>
    /// <param name="uri">Target release page URI.</param>
    /// <returns><see langword="true"/> if launched; otherwise <see langword="false"/>.</returns>
    bool TryOpenReleasePage(Uri uri);
}
