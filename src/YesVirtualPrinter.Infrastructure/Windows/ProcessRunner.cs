using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Infrastructure.Windows;

/// <summary>
/// Executes external OS processes with <see cref="TimeProvider"/> timeouts, tree kill, and UAC cancellation detection.
/// </summary>
public sealed partial class ProcessRunner : IProcessRunner
{
    private const int ErrorCancelledWin32Code = 1223;

    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ProcessRunner> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProcessRunner"/> class.
    /// </summary>
    /// <param name="timeProvider">Time provider driving execution timeout.</param>
    /// <param name="logger">Logger instance.</param>
    public ProcessRunner(TimeProvider timeProvider, ILogger<ProcessRunner> logger)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.FileName))
        {
            throw new ArgumentException("Process file name cannot be blank.", nameof(request));
        }

        using var process = new Process
        {
            StartInfo = CreateStartInfo(request),
        };

        try
        {
            if (!process.Start())
            {
                return new ProcessRunResult(-1, string.Empty, string.Empty, false, false, "Failed to start process.");
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelledWin32Code)
        {
            return new ProcessRunResult(-1, string.Empty, string.Empty, false, IsElevationCancelled: true, ex.Message);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            LogProcessStartFailed(_logger, request.FileName, ex);
            return new ProcessRunResult(-1, string.Empty, string.Empty, false, false, ex.Message);
        }

        return await WaitForCompletionAsync(process, request, cancellationToken).ConfigureAwait(false);
    }

    private static ProcessStartInfo CreateStartInfo(ProcessRunRequest request)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = request.FileName,
            UseShellExecute = request.UseShellExecute,
            Verb = request.Verb ?? string.Empty,
            RedirectStandardOutput = !request.UseShellExecute,
            RedirectStandardError = !request.UseShellExecute,
            CreateNoWindow = !request.UseShellExecute,
        };

        if (request.UseShellExecute)
        {
            startInfo.Arguments = JoinShellArguments(request.Arguments);
        }
        else
        {
            foreach (string arg in request.Arguments)
            {
                startInfo.ArgumentList.Add(arg);
            }

            if (request.EnvironmentVariables is not null)
            {
                foreach (KeyValuePair<string, string> entry in request.EnvironmentVariables)
                {
                    startInfo.Environment[entry.Key] = entry.Value;
                }
            }
        }

        return startInfo;
    }

    private async Task<ProcessRunResult> WaitForCompletionAsync(
        Process process,
        ProcessRunRequest request,
        CancellationToken cancellationToken)
    {
        int? pid = TryGetProcessId(process);
        Task<string> stdoutTask = request.UseShellExecute
            ? Task.FromResult(string.Empty)
            : process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        Task<string> stderrTask = request.UseShellExecute
            ? Task.FromResult(string.Empty)
            : process.StandardError.ReadToEndAsync(CancellationToken.None);

        bool timedOut = false;
        using var timeoutCts = new CancellationTokenSource(request.Timeout, _timeProvider);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            await process.WaitForExitAsync(linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            timedOut = true;
            TryKillProcessTree(process, pid);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKillProcessTree(process, pid);
            throw;
        }

        string stdout = await stdoutTask.ConfigureAwait(false);
        string stderr = await stderrTask.ConfigureAwait(false);

        return new ProcessRunResult(
            ExitCode: timedOut ? -1 : process.ExitCode,
            StandardOutput: stdout,
            StandardError: stderr,
            TimedOut: timedOut,
            IsElevationCancelled: false,
            LaunchError: null,
            ProcessId: pid);
    }

    private void TryKillProcessTree(Process process, int? pid)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException ex)
        {
            LogProcessKillIgnored(_logger, pid ?? -1, ex);
        }
        catch (Win32Exception ex)
        {
            LogProcessKillIgnored(_logger, pid ?? -1, ex);
        }
    }

    private static int? TryGetProcessId(Process process)
    {
        try
        {
            return process.Id;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static string JoinShellArguments(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        for (int i = 0; i < args.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(' ');
            }

            sb.Append(QuoteArgument(args[i]));
        }

        return sb.ToString();
    }

    private static string QuoteArgument(string arg)
    {
        if (arg.Length > 0 && !arg.Any(static c => char.IsWhiteSpace(c) || c == '"'))
        {
            return arg;
        }

        var sb = new StringBuilder(arg.Length + 2);
        sb.Append('"');

        int pendingBackslashes = 0;
        foreach (char ch in arg)
        {
            if (ch == '\\')
            {
                pendingBackslashes++;
            }
            else if (ch == '"')
            {
                sb.Append('\\', (pendingBackslashes * 2) + 1);
                sb.Append('"');
                pendingBackslashes = 0;
            }
            else
            {
                if (pendingBackslashes > 0)
                {
                    sb.Append('\\', pendingBackslashes);
                    pendingBackslashes = 0;
                }

                sb.Append(ch);
            }
        }

        if (pendingBackslashes > 0)
        {
            sb.Append('\\', pendingBackslashes * 2);
        }

        sb.Append('"');
        return sb.ToString();
    }

    [LoggerMessage(EventId = 10, Level = LogLevel.Warning, Message = "Failed to start process {FileName}")]
    private static partial void LogProcessStartFailed(ILogger logger, string fileName, Exception exception);

    [LoggerMessage(EventId = 11, Level = LogLevel.Debug, Message = "Ignored error killing process tree {ProcessId}")]
    private static partial void LogProcessKillIgnored(ILogger logger, int processId, Exception exception);
}
