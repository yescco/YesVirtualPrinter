using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.UI.ComponentTests.Views.MainWindowTests;

public sealed class WorkbenchThemeAndAlertTests
{
    [AvaloniaFact]
    public async Task DismissAlertCommand_WhenAlertIsActive_ClearsHasAlertAndAlertMessage()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var vm = CreateViewModel(
            new StubListener(new ListenerStartResult(false, "PORT_IN_USE", "Port 9100 is already in use.")));

        await vm.InitializeAsync(ct);

        vm.HasAlert.ShouldBeTrue();
        vm.AlertMessage.ShouldBe("Port 9100 is already in use.");
        vm.DismissAlertCommand.ShouldNotBeNull();
        vm.DismissAlertCommand.CanExecute(null).ShouldBeTrue();

        vm.DismissAlertCommand.Execute(null);

        vm.HasAlert.ShouldBeFalse();
        vm.AlertMessage.ShouldBeNull();
    }

    [AvaloniaFact]
    public void Application_WorkbenchTheme_IsLoadedAndResolvesDarkTokens()
    {
        Application app = Application.Current.ShouldNotBeNull();
        app.RequestedThemeVariant.ShouldBe(ThemeVariant.Dark);

        bool hasWorkbenchTheme = app.Styles.Any(static style =>
            string.Equals(style.GetType().FullName, "YesVirtualPrinter.UI.Themes.WorkbenchTheme", StringComparison.Ordinal));
        hasWorkbenchTheme.ShouldBeTrue("Expected YesVirtualPrinter.UI.Themes.WorkbenchTheme to be loaded in Application.Current.Styles.");

        string[] requiredTokens =
        [
            "WbBgBase",
            "WbBgSurface",
            "WbBgHeader",
            "WbBgWell",
            "WbAccentPrimary",
            "WbTextPrimary",
        ];

        foreach (string token in requiredTokens)
        {
            bool found = app.TryFindResource(token, ThemeVariant.Dark, out object? resource);
            found.ShouldBeTrue($"Expected workbench theme resource '{token}' to resolve under Dark theme.");
            resource.ShouldNotBeNull($"Expected workbench theme resource '{token}' to have a non-null value.");
        }
    }

    private static MainWindowViewModel CreateViewModel(IRawTcpPrintListener listener)
    {
        return new MainWindowViewModel(
            new StubJobRepository(),
            new StubSettingsStore(),
            new StubPipeline(),
            listener,
            new StubGhostscriptLocator(),
            new StubWindowsPrinterManager(),
            new StubFileDialogService(),
            NullLogger<MainWindowViewModel>.Instance);
    }

    private sealed class StubJobRepository : IJobRepository
    {
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<PrintJob> CreateQueuedJobAsync(
            Guid jobId,
            DateTimeOffset receivedAtUtc,
            DetectedProtocol protocol,
            byte[] rawPayload,
            RenderParameters renderParameters,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task UpdateJobRenderingAsync(
            Guid jobId,
            RenderParameters renderParameters,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task UpdateJobResultAsync(
            Guid jobId,
            PrintJobStatus status,
            IReadOnlyList<RenderedPage> pages,
            string? errorCode,
            string? errorMessage,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<PrintJob?> GetJobAsync(Guid jobId, CancellationToken cancellationToken = default) =>
            Task.FromResult<PrintJob?>(null);

        public Task<IReadOnlyList<PrintJob>> ListJobsAsync(int limit = 100, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PrintJob>>([]);

        public Task<byte[]> ReadRawPayloadAsync(Guid jobId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Array.Empty<byte>());

        public Task<int> EnforceFifoLimitAsync(int maxHistoryJobs, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);
    }

    private sealed class StubSettingsStore : ISettingsStore
    {
        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new AppSettings());

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class StubPipeline : IPrintJobPipeline
    {
        public event EventHandler<PrintJobChangedEventArgs>? JobChanged
        {
            add { _ = value; }
            remove { _ = value; }
        }

        public event EventHandler<FrameRejectedEventArgs>? FrameRejected
        {
            add { _ = value; }
            remove { _ = value; }
        }

        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<PrintJob> EnqueueRawAsync(
            byte[] rawPayload,
            RenderParameters? overrideParameters = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PrintJob> ReRenderAsync(
            Guid jobId,
            RenderParameters newParameters,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PrintJob> ReplayAsync(Guid jobId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public void NotifyFrameRejected(FrameRejectedEventArgs args)
        {
            _ = args;
        }

        public Task<bool> WaitForIdleAsync(TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubListener(ListenerStartResult startResult) : IRawTcpPrintListener
    {
        public bool IsListening => false;

        public int BoundPort => 0;

        public string? LastError => startResult.Success ? null : startResult.ErrorMessage;

        public long BufferedChunkCount => 0;

        public event EventHandler? StateChanged
        {
            add { _ = value; }
            remove { _ = value; }
        }

        public event EventHandler? ChunkBuffered
        {
            add { _ = value; }
            remove { _ = value; }
        }

        public event EventHandler<FrameRejectedEventArgs>? FrameRejected
        {
            add { _ = value; }
            remove { _ = value; }
        }

        public Task<ListenerStartResult> StartAsync(
            int port,
            int idleFrameTimeoutMs,
            long maxPayloadBytes,
            CancellationToken cancellationToken = default) => Task.FromResult(startResult);

        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task UpdateFramingAsync(
            int idleFrameTimeoutMs,
            long maxPayloadBytes,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubGhostscriptLocator : IGhostscriptPathLocator
    {
        public string? ResolvePath(string? configuredPath) => null;
    }

    private sealed class StubWindowsPrinterManager : IWindowsPrinterManager
    {
        public Task<AdminTaskResult> GetStatusAsync(
            string printerName,
            int port,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminTaskResult(true, null, "Not Registered", PrinterRegistrationState.NotRegistered));

        public Task<AdminTaskResult> RegisterPrinterAsync(
            string printerName,
            int port,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminTaskResult(true, null, "Registered", PrinterRegistrationState.Registered));

        public Task<AdminTaskResult> UnregisterPrinterAsync(
            string printerName,
            int port,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminTaskResult(true, null, "Not Registered", PrinterRegistrationState.NotRegistered));
    }

    private sealed class StubFileDialogService : IFileDialogService
    {
        public Task<string?> PickSaveFileAsync(
            string title,
            string suggestedFileName,
            string extensionFilterName,
            string extension,
            CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public Task<string?> PickExecutableFileAsync(
            string title,
            CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
