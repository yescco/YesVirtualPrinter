using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.UI.Controls;
using YesVirtualPrinter.UI.ViewModels;

namespace YesVirtualPrinter.UI.ComponentTests.Controls.PrinterStatusBarViewTests;

public sealed class BundledGhostscriptStatusTests
{
    [AvaloniaFact]
    public async Task MainWindowViewModel_WhenBundledGhostscriptDllResolved_MarksAvailableAndCollapsesGuidancePanel()
    {
        const string bundledDllPath = @"C:\Program Files\Yes Virtual Printer\gsdll64.dll";
        CancellationToken ct = TestContext.Current.CancellationToken;

        var vm = new MainWindowViewModel(
            new StubJobRepository(),
            new StubSettingsStore(),
            new StubPipeline(),
            new StubListener(),
            new BundledGhostscriptLocatorStub(bundledDllPath),
            new StubWindowsPrinterManager(),
            new StubFileDialogService(),
            NullLogger<MainWindowViewModel>.Instance);

        var view = new PrinterStatusBarView { DataContext = vm.PrinterStatus };
        var window = new Window { Width = 1000, Height = 200, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            await vm.InitializeAsync(ct);
            Dispatcher.UIThread.RunJobs();

            StackPanel guidancePanel = view.FindControl<StackPanel>("GhostscriptGuidancePanel").ShouldNotBeNull();

            vm.PrinterStatus.IsGhostscriptAvailable.ShouldBeTrue();
            vm.PrinterStatus.GhostscriptStatusText.ShouldContain("gsdll64.dll");
            guidancePanel.IsVisible.ShouldBeFalse();
        }
        finally
        {
            window.Close();
            await vm.DisposeAsync();
        }
    }

    private sealed class BundledGhostscriptLocatorStub(string bundledPath) : IGhostscriptPathLocator
    {
        public string? ResolvePath(string? configuredPath)
            => string.IsNullOrWhiteSpace(configuredPath) ? bundledPath : configuredPath;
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
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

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

        public Task<PrintJob?> GetJobAsync(Guid jobId, CancellationToken cancellationToken = default)
            => Task.FromResult<PrintJob?>(null);

        public Task<IReadOnlyList<PrintJob>> ListJobsAsync(int limit = 100, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<PrintJob>>([]);

        public Task<byte[]> ReadRawPayloadAsync(Guid jobId, CancellationToken cancellationToken = default)
            => Task.FromResult(Array.Empty<byte>());

        public Task<int> EnforceFifoLimitAsync(int maxHistoryJobs, CancellationToken cancellationToken = default)
            => Task.FromResult(0);
    }

    private sealed class StubSettingsStore : ISettingsStore
    {
        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new AppSettings { GhostscriptPath = null });

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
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

        public Task<PrintJob> ReplayAsync(Guid jobId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public void NotifyFrameRejected(FrameRejectedEventArgs args)
        {
            _ = args;
        }

        public Task<bool> WaitForIdleAsync(TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubListener : IRawTcpPrintListener
    {
        public bool IsListening => true;

        public int BoundPort => 9100;

        public string? LastError => null;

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
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ListenerStartResult(true, null, null, port));

        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task UpdateFramingAsync(
            int idleFrameTimeoutMs,
            long maxPayloadBytes,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubWindowsPrinterManager : IWindowsPrinterManager
    {
        public Task<AdminTaskResult> GetStatusAsync(
            string printerName,
            int port,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new AdminTaskResult(true, null, "Not Registered", PrinterRegistrationState.NotRegistered));

        public Task<AdminTaskResult> RegisterPrinterAsync(
            string printerName,
            int port,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new AdminTaskResult(true, null, "Registered", PrinterRegistrationState.Registered));

        public Task<AdminTaskResult> UnregisterPrinterAsync(
            string printerName,
            int port,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new AdminTaskResult(true, null, "Not Registered", PrinterRegistrationState.NotRegistered));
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
