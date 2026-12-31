using Ghostscript.NET;
using Microsoft.Extensions.DependencyInjection;
using YesVirtualPrinter.Core.Abstractions;

namespace YesVirtualPrinter.Infrastructure.Rendering;

/// <summary>
/// Probes explicit configuration, bundled <c>Ghostscript.NativeAssets</c>, <c>PATH</c>, Program Files, and Scoop for Ghostscript.
/// </summary>
public sealed class GhostscriptPathLocator : IGhostscriptPathLocator
{
    private static readonly string[] ExecutableNames = ["gswin64c.exe", "gswin32c.exe"];

    private readonly Func<string?> _bundledLibraryProbe;
    private readonly Func<string?> _pathEnvironmentProvider;
    private readonly Func<IReadOnlyList<string>> _programFilesRootsProvider;
    private readonly Func<string?> _userProfileProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="GhostscriptPathLocator"/> class with optional injectable probe delegates.
    /// </summary>
    /// <param name="bundledLibraryProbe">Optional probe returning the bundled native Ghostscript library path.</param>
    /// <param name="pathEnvironmentProvider">Optional provider returning the <c>PATH</c> environment variable value.</param>
    /// <param name="programFilesRootsProvider">Optional provider returning Program Files root directories.</param>
    /// <param name="userProfileProvider">Optional provider returning the current user profile directory.</param>
    [ActivatorUtilitiesConstructor]
    public GhostscriptPathLocator(
        Func<string?>? bundledLibraryProbe = null,
        Func<string?>? pathEnvironmentProvider = null,
        Func<IReadOnlyList<string>>? programFilesRootsProvider = null,
        Func<string?>? userProfileProvider = null)
    {
        _bundledLibraryProbe = bundledLibraryProbe ?? ProbeBundledGhostscriptLibrary;
        _pathEnvironmentProvider = pathEnvironmentProvider ?? GetDefaultPathEnvironment;
        _programFilesRootsProvider = programFilesRootsProvider ?? GetDefaultProgramFilesRoots;
        _userProfileProvider = userProfileProvider ?? GetDefaultUserProfile;
    }

    /// <inheritdoc />
    public string? ResolvePath(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
        {
            return Path.GetFullPath(configuredPath);
        }

        string? bundledPath = _bundledLibraryProbe();
        if (!string.IsNullOrWhiteSpace(bundledPath) && File.Exists(bundledPath))
        {
            return Path.GetFullPath(bundledPath);
        }

        string? fromPath = ProbePathEnvironment();
        if (fromPath is not null)
        {
            return fromPath;
        }

        string? fromProgramFiles = ProbeProgramFiles();
        if (fromProgramFiles is not null)
        {
            return fromProgramFiles;
        }

        return ProbeScoop();
    }

    /// <summary>
    /// Probes the bundled <c>Ghostscript.NativeAssets</c> native library (<c>gsdll64.dll</c> / <c>gsdll32.dll</c>).
    /// </summary>
    /// <returns>Full path to the bundled native Ghostscript library when found; otherwise <see langword="null"/>.</returns>
    public static string? ProbeBundledGhostscriptLibrary()
    {
        if (GhostscriptVersionInfo.TryGetBundledVersion(out GhostscriptVersionInfo? bundled)
            && bundled is not null
            && !string.IsNullOrWhiteSpace(bundled.DllPath)
            && File.Exists(bundled.DllPath))
        {
            return Path.GetFullPath(bundled.DllPath);
        }

        string dllName = Environment.Is64BitProcess ? "gsdll64.dll" : "gsdll32.dll";
        string ridFolder = Environment.Is64BitProcess ? "win-x64" : "win-x86";

        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, dllName),
            Path.Combine(AppContext.BaseDirectory, "runtimes", ridFolder, "native", dllName),
        ];

        string? found = candidates.FirstOrDefault(File.Exists);
        return found is null ? null : Path.GetFullPath(found);
    }

    private string? ProbePathEnvironment()
    {
        string? pathEnv = _pathEnvironmentProvider();
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return null;
        }

        foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (string exe in ExecutableNames)
            {
                string candidate = Path.Combine(dir, exe);
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
        }

        return null;
    }

    private string? ProbeProgramFiles()
    {
        IReadOnlyList<string> roots = _programFilesRootsProvider();
        if (roots.Count == 0)
        {
            return null;
        }

        foreach (string root in roots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            string gsRoot = Path.Combine(root, "gs");
            if (!Directory.Exists(gsRoot))
            {
                continue;
            }

            foreach (string versionDir in Directory.EnumerateDirectories(gsRoot).OrderDescending(StringComparer.OrdinalIgnoreCase))
            {
                foreach (string exe in ExecutableNames)
                {
                    string candidate = Path.Combine(versionDir, "bin", exe);
                    if (File.Exists(candidate))
                    {
                        return Path.GetFullPath(candidate);
                    }
                }
            }
        }

        return null;
    }

    private string? ProbeScoop()
    {
        string? userProfile = _userProfileProvider();
        if (string.IsNullOrWhiteSpace(userProfile))
        {
            return null;
        }

        foreach (string exe in ExecutableNames)
        {
            string candidate = Path.Combine(userProfile, "scoop", "apps", "ghostscript", "current", "bin", exe);
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }

    private static string? GetDefaultPathEnvironment()
        => Environment.GetEnvironmentVariable("PATH");

    private static IReadOnlyList<string> GetDefaultProgramFilesRoots()
        =>
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        ];

    private static string? GetDefaultUserProfile()
        => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}
