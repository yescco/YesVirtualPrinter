using YesVirtualPrinter.Core.Updating;

namespace YesVirtualPrinter.Core.Abstractions;

/// <summary>
/// Provides the semantic version of the currently running application.
/// </summary>
public interface IAppVersionProvider
{
    /// <summary>Gets the parsed semantic version of the running application.</summary>
    SemanticVersion CurrentVersion { get; }

    /// <summary>Gets the display tag string (e.g. <c>v1.0.0</c>).</summary>
    string DisplayVersion { get; }
}
