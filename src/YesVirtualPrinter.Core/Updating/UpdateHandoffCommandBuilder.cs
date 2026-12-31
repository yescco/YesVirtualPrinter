using System.Globalization;
using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.Updating;

/// <summary>
/// Builds unprivileged detached PowerShell handoff commands that wait for process exit,
/// run <c>msiexec</c> passive upgrade, and relaunch the application on both success and failure.
/// </summary>
public static class UpdateHandoffCommandBuilder
{
    private const string StaticHandoffScript = """
        $ErrorActionPreference = 'Stop'
        $waitPid = 0
        if (-not [int]::TryParse($env:YVP_WAIT_PID, [ref]$waitPid) -or $waitPid -le 0) {
          exit 2
        }
        $msiPath = $env:YVP_MSI_PATH
        $installDir = $env:YVP_INSTALL_DIR
        $fallbackExe = $env:YVP_FALLBACK_EXE
        $defaultInstalledExe = $env:YVP_DEFAULT_INSTALLED_EXE
        if ([string]::IsNullOrWhiteSpace($msiPath) -or -not (Test-Path -LiteralPath $msiPath -PathType Leaf)) {
          if (-not [string]::IsNullOrWhiteSpace($fallbackExe) -and (Test-Path -LiteralPath $fallbackExe -PathType Leaf)) {
            Start-Process -FilePath $fallbackExe | Out-Null
          }
          exit 3
        }
        $deadline = [DateTime]::UtcNow.AddSeconds(30)
        while ([DateTime]::UtcNow -lt $deadline) {
          $proc = Get-Process -Id $waitPid -ErrorAction SilentlyContinue
          if ($null -eq $proc) { break }
          Start-Sleep -Milliseconds 250
        }
        if ($null -ne (Get-Process -Id $waitPid -ErrorAction SilentlyContinue)) {
          exit 4
        }
        $msiArgs = @('/i', ('"' + $msiPath + '"'), '/passive', '/norestart')
        if (-not [string]::IsNullOrWhiteSpace($installDir)) {
          $msiArgs += ('INSTALLFOLDER="' + $installDir + '"')
        }
        $exitCode = 1223
        try {
          $installer = Start-Process -FilePath 'msiexec.exe' -ArgumentList $msiArgs -Wait -PassThru -ErrorAction Stop
          if ($null -ne $installer) { $exitCode = $installer.ExitCode }
        } catch {
          $exitCode = 1223
        }
        $launchExe = $null
        if ($exitCode -eq 0 -or $exitCode -eq 3010) {
          try { Remove-Item -LiteralPath $msiPath -Force -ErrorAction SilentlyContinue } catch {}
          $candidates = @()
          try {
            $regDir = (Get-ItemProperty -Path 'HKLM:\Software\YesVirtualPrinter' -Name 'InstallDir' -ErrorAction SilentlyContinue).InstallDir
            if (-not [string]::IsNullOrWhiteSpace($regDir)) {
              $candidates += (Join-Path $regDir 'YesVirtualPrinter.App.exe')
            }
          } catch {}
          if (-not [string]::IsNullOrWhiteSpace($installDir)) {
            $candidates += (Join-Path $installDir 'YesVirtualPrinter.App.exe')
          }
          if (-not [string]::IsNullOrWhiteSpace($defaultInstalledExe)) {
            $candidates += $defaultInstalledExe
          }
          if (-not [string]::IsNullOrWhiteSpace($fallbackExe)) {
            $candidates += $fallbackExe
          }
          foreach ($candidate in $candidates) {
            if (Test-Path -LiteralPath $candidate -PathType Leaf) {
              $launchExe = $candidate
              break
            }
          }
        } elseif (-not [string]::IsNullOrWhiteSpace($fallbackExe) -and (Test-Path -LiteralPath $fallbackExe -PathType Leaf)) {
          $launchExe = $fallbackExe
        }
        if (-not [string]::IsNullOrWhiteSpace($launchExe)) {
          try { Start-Process -FilePath $launchExe | Out-Null } catch {}
        }
        exit $exitCode
        """;

    /// <summary>
    /// Constructs a detached <c>powershell.exe</c> request passing all dynamic values through environment variables.
    /// </summary>
    /// <param name="currentProcessId">Process identifier of the running application instance to wait on.</param>
    /// <param name="verifiedInstallerPath">Verified absolute path to the downloaded <c>.msi</c> package.</param>
    /// <param name="preservedInstallDirectory">Optional verified installation folder passed to <c>INSTALLFOLDER</c>.</param>
    /// <param name="fallbackExecutablePath">Absolute path to the currently running executable for recovery relaunch.</param>
    /// <param name="defaultInstalledExecutablePath">Default per-machine installed executable path.</param>
    /// <returns>Detached process request ready for unprivileged execution.</returns>
    public static DetachedProcessRequest Build(
        int currentProcessId,
        string verifiedInstallerPath,
        string? preservedInstallDirectory,
        string fallbackExecutablePath,
        string defaultInstalledExecutablePath)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(currentProcessId, 0);
        ValidateSafeRootedPath(verifiedInstallerPath, nameof(verifiedInstallerPath));
        if (!verifiedInstallerPath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Verified installer path must end with .msi.", nameof(verifiedInstallerPath));
        }

        ValidateSafeRootedPath(fallbackExecutablePath, nameof(fallbackExecutablePath));
        ValidateSafeRootedPath(defaultInstalledExecutablePath, nameof(defaultInstalledExecutablePath));

        string normalizedInstallDir = string.Empty;
        if (!string.IsNullOrWhiteSpace(preservedInstallDirectory))
        {
            ValidateSafeRootedPath(preservedInstallDirectory, nameof(preservedInstallDirectory));
            normalizedInstallDir = TrimTrailingSeparators(preservedInstallDirectory);
        }

        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["YVP_WAIT_PID"] = currentProcessId.ToString(CultureInfo.InvariantCulture),
            ["YVP_MSI_PATH"] = verifiedInstallerPath,
            ["YVP_INSTALL_DIR"] = normalizedInstallDir,
            ["YVP_FALLBACK_EXE"] = fallbackExecutablePath,
            ["YVP_DEFAULT_INSTALLED_EXE"] = defaultInstalledExecutablePath,
        };

        string[] arguments =
        [
            "-NoProfile",
            "-NonInteractive",
            "-WindowStyle",
            "Hidden",
            "-Command",
            StaticHandoffScript,
        ];

        return new DetachedProcessRequest("powershell.exe", arguments, environment);
    }

    private static void ValidateSafeRootedPath(string path, string paramName)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Path cannot be empty or whitespace.", paramName);
        }

        if (!Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException("Path must be fully qualified.", paramName);
        }

        if (path.Any(static ch => ch == '"' || char.IsControl(ch)))
        {
            throw new ArgumentException("Path contains disallowed quote or control characters.", paramName);
        }
    }

    private static string TrimTrailingSeparators(string path)
    {
        string current = path;
        while (true)
        {
            string next = Path.TrimEndingDirectorySeparator(current);
            if (string.Equals(next, current, StringComparison.Ordinal))
            {
                return current;
            }

            current = next;
        }
    }
}
