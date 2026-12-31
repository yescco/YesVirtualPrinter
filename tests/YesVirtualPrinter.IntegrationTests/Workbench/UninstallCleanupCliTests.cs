using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Xunit;
using YesVirtualPrinter.App;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Infrastructure.Storage;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;

namespace YesVirtualPrinter.IntegrationTests.Workbench;

public sealed class UninstallCleanupCliTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public async Task RunAdminTaskAsync_CleanupUninstallWithDataDir_UnregistersTargetsDeletesDirectoryAndWritesResultFile()
    {
        using var tempDir = new TempDirectoryScope("cli-cleanup-ok");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string dataDir = tempDir.GetPath("UserData");
        string resultFile = tempDir.GetPath(Path.Combine("ipc", "cleanup-result.json"));

        var settingsStore = new JsonSettingsStore(dataDir);
        await settingsStore.SaveAsync(new AppSettings { PrinterName = "Custom Printer", ListenPort = 19100 }, ct);

        var repository = new SqliteJobRepository(
            dataDir,
            new FakeTimeProvider(TestTimeBaseline.DefaultUtcNow),
            logGuard.CreateLogger<SqliteJobRepository>());
        await repository.InitializeAsync(ct);
        await repository.CreateQueuedJobAsync(
            Guid.NewGuid(),
            TestTimeBaseline.DefaultUtcNow,
            DetectedProtocol.PlainText,
            PrintPayloadSamples.CreatePlainTextSample(),
            new RenderParameters(),
            ct);
        repository.Dispose();

        var pooledConn = new SqliteConnection($"Data Source={Path.Combine(dataDir, "jobs.db")};Pooling=True");
        await using (pooledConn)
        {
            await pooledConn.OpenAsync(ct);
        }

        var spoolerAdmin = new StubWindowsSpoolerAdminService();
        int exitCode = await Program.RunAdminTaskAsync(
            ["--admin-task", "cleanup-uninstall", "--data-dir", dataDir, "--result-file", resultFile],
            spoolerAdmin);

        exitCode.ShouldBe(0);
        Directory.Exists(dataDir).ShouldBeFalse();
        spoolerAdmin.UnregisterCalls.ShouldContain(("Custom Printer", 19100));
        spoolerAdmin.UnregisterCalls.ShouldContain(("Yes Virtual Printer", 9100));

        File.Exists(resultFile).ShouldBeTrue();
        string json = await File.ReadAllTextAsync(resultFile, ct);
        AdminTaskResult? parsed = JsonSerializer.Deserialize<AdminTaskResult>(json, JsonOptions);
        parsed.ShouldNotBeNull();
        parsed.Success.ShouldBeTrue();
        logGuard.AssertClean();
    }

    [Fact]
    public async Task RunAdminTaskAsync_CleanupUninstallWithoutDataDir_FailsClosedAndDoesNotDeleteLocalAppData()
    {
        using var tempDir = new TempDirectoryScope("cli-cleanup-missing-dir");
        CancellationToken ct = TestContext.Current.CancellationToken;

        string resultFile = tempDir.GetPath("cleanup-missing-dir-result.json");
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string hostDefaultDataDir = Path.Combine(localAppData, "YesVirtualPrinter");
        bool hostDefaultExistedBefore = Directory.Exists(hostDefaultDataDir);

        var spoolerAdmin = new StubWindowsSpoolerAdminService();
        int exitCode = await Program.RunAdminTaskAsync(
            ["--admin-task", "cleanup-uninstall", "--result-file", resultFile],
            spoolerAdmin);

        exitCode.ShouldNotBe(0);
        Directory.Exists(localAppData).ShouldBeTrue();
        if (hostDefaultExistedBefore)
        {
            Directory.Exists(hostDefaultDataDir).ShouldBeTrue();
        }

        File.Exists(resultFile).ShouldBeTrue();
        string json = await File.ReadAllTextAsync(resultFile, ct);
        AdminTaskResult? parsed = JsonSerializer.Deserialize<AdminTaskResult>(json, JsonOptions);
        parsed.ShouldNotBeNull();
        parsed.Success.ShouldBeFalse();
    }

    [Fact]
    public async Task RunAdminTaskAsync_StatusWithPrinterNamedRenderPs_RoutesToAdminStatusTask()
    {
        using var tempDir = new TempDirectoryScope("cli-admin-render-ps-printer");
        CancellationToken ct = TestContext.Current.CancellationToken;

        string resultFile = tempDir.GetPath("status-result.json");
        var spoolerAdmin = new StubWindowsSpoolerAdminService();

        int exitCode = await Program.RunAdminTaskAsync(
            ["--admin-task", "status", "--printer", "--render-ps", "--port", "9100", "--result-file", resultFile],
            spoolerAdmin);

        exitCode.ShouldBe(0);
        spoolerAdmin.StatusCalls.ShouldBe([("--render-ps", 9100)]);

        File.Exists(resultFile).ShouldBeTrue();
        string json = await File.ReadAllTextAsync(resultFile, ct);
        AdminTaskResult? parsed = JsonSerializer.Deserialize<AdminTaskResult>(json, JsonOptions);
        parsed.ShouldNotBeNull();
        parsed.Success.ShouldBeTrue();
        parsed.RegistrationState.ShouldBe(PrinterRegistrationState.NotRegistered);
    }

    [Fact]
    public async Task RunAdminTaskAsync_WhenRegisterThrowsUnexpectedException_WritesStructuredErrorResultFileAndReturnsExitCodeOne()
    {
        using var tempDir = new TempDirectoryScope("cli-admin-register-exception");
        CancellationToken ct = TestContext.Current.CancellationToken;

        string resultFile = tempDir.GetPath("register-exception-result.json");
        var spoolerAdmin = new ThrowingRegisterSpoolerAdminService();

        int exitCode = await Program.RunAdminTaskAsync(
            ["--admin-task", "register", "--printer", "Yes Virtual Printer", "--port", "9100", "--result-file", resultFile],
            spoolerAdmin);

        exitCode.ShouldBe(1);
        File.Exists(resultFile).ShouldBeTrue();
        string json = await File.ReadAllTextAsync(resultFile, ct);
        AdminTaskResult? parsed = JsonSerializer.Deserialize<AdminTaskResult>(json, JsonOptions);
        parsed.ShouldNotBeNull();
        parsed.Success.ShouldBeFalse();
        parsed.ErrorCode.ShouldBe("ADMIN_TASK_EXCEPTION");
        parsed.RegistrationState.ShouldBe(PrinterRegistrationState.Error);
        parsed.Message.ShouldContain("Simulated spooler IPC failure");
    }

    private sealed class ThrowingRegisterSpoolerAdminService : IWindowsSpoolerAdminService
    {
        public Task<AdminTaskResult> GetStatusAsync(string printerName, int port, CancellationToken cancellationToken = default)
            => Task.FromResult(new AdminTaskResult(true, null, "Not registered", PrinterRegistrationState.NotRegistered));

        public Task<AdminTaskResult> RegisterAsync(string printerName, int port, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Simulated spooler IPC failure");

        public Task<AdminTaskResult> UnregisterAsync(string printerName, int port, CancellationToken cancellationToken = default)
            => Task.FromResult(new AdminTaskResult(true, null, "Unregistered", PrinterRegistrationState.NotRegistered));
    }

    private sealed class StubWindowsSpoolerAdminService : IWindowsSpoolerAdminService
    {
        public List<(string PrinterName, int Port)> StatusCalls { get; } = [];

        public List<(string PrinterName, int Port)> UnregisterCalls { get; } = [];

        public Task<AdminTaskResult> GetStatusAsync(string printerName, int port, CancellationToken cancellationToken = default)
        {
            StatusCalls.Add((printerName, port));
            return Task.FromResult(new AdminTaskResult(true, null, "Not registered", PrinterRegistrationState.NotRegistered));
        }

        public Task<AdminTaskResult> RegisterAsync(string printerName, int port, CancellationToken cancellationToken = default)
            => Task.FromResult(new AdminTaskResult(true, null, "Registered", PrinterRegistrationState.Registered));

        public Task<AdminTaskResult> UnregisterAsync(string printerName, int port, CancellationToken cancellationToken = default)
        {
            UnregisterCalls.Add((printerName, port));
            return Task.FromResult(new AdminTaskResult(true, null, "Unregistered", PrinterRegistrationState.NotRegistered));
        }
    }
}
