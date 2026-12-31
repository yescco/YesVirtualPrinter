using System.Reflection;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Updating;

namespace YesVirtualPrinter.Infrastructure.Updating;

/// <summary>
/// Resolves the running application <see cref="SemanticVersion"/> from assembly version metadata.
/// </summary>
public sealed class AssemblyAppVersionProvider : IAppVersionProvider
{
    private static readonly SemanticVersion FallbackVersion = new(1, 0, 0);

    /// <summary>
    /// Initializes a new instance of the <see cref="AssemblyAppVersionProvider"/> class.
    /// </summary>
    /// <param name="assembly">Application entry assembly whose version metadata should be inspected.</param>
    public AssemblyAppVersionProvider(Assembly? assembly = null)
    {
        Assembly target = assembly ?? Assembly.GetEntryAssembly() ?? typeof(AssemblyAppVersionProvider).Assembly;
        CurrentVersion = ResolveVersion(target);
    }

    /// <inheritdoc />
    public SemanticVersion CurrentVersion { get; }

    /// <inheritdoc />
    public string DisplayVersion => CurrentVersion.DisplayTag;

    private static SemanticVersion ResolveVersion(Assembly assembly)
    {
        string? infoVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        if (SemanticVersion.TryParse(infoVersion, out SemanticVersion? parsedInfo) && parsedInfo is not null)
        {
            return parsedInfo;
        }

        Version? assemblyVersion = assembly.GetName().Version;
        if (assemblyVersion is not null)
        {
            int major = Math.Max(0, assemblyVersion.Major);
            int minor = Math.Max(0, assemblyVersion.Minor);
            int patch = Math.Max(0, assemblyVersion.Build);
            return new SemanticVersion(major, minor, patch);
        }

        return FallbackVersion;
    }
}
