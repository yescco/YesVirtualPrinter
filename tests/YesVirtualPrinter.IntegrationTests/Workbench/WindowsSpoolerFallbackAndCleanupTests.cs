using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Infrastructure.Storage;
using YesVirtualPrinter.Infrastructure.Windows;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;

namespace YesVirtualPrinter.IntegrationTests.Workbench;

public sealed class WindowsSpoolerFallbackAndCleanupTests
{
    [Theory]
    [InlineData("Yes Virtual Printer", 9100, "YVP_127.0.0.1_9100")]
    [InlineData("Custom Virtual Printer", 19100, "YVP_127.0.0.1_19100")]
    [InlineData("Bob's Virtual Printer", 9100, "YVP_127.0.0.1_9100")]
    public async Task WindowsSpoolerAdminService_RegisterScript_UsesEnvironmentVariablesAndOmitsSnmpParameter(
        string printerName,
        int port,
        string expectedPortName)
    {
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var processRunner = new ScriptedProcessRunner(CreateResult(exitCode: 0));
        var service = new WindowsSpoolerAdminService(
            processRunner,
            logGuard.CreateLogger<WindowsSpoolerAdminService>());

        AdminTaskResult result = await service.RegisterAsync(printerName, port, ct);

        result.Success.ShouldBeTrue();
        result.RegistrationState.ShouldBe(PrinterRegistrationState.Registered);
        processRunner.Requests.Count.ShouldBe(1);

        ProcessRunRequest request = processRunner.Requests[0];
        request.FileName.ShouldBe("powershell.exe", StringCompareShould.IgnoreCase);
        request.EnvironmentVariables.ShouldNotBeNull();
        request.EnvironmentVariables["YVP_PRINTER_NAME"].ShouldBe(printerName);
        request.EnvironmentVariables["YVP_PORT_NAME"].ShouldBe(expectedPortName);
        request.EnvironmentVariables["YVP_DRIVER_NAME"].ShouldBe("MS Publisher Imagesetter");

        int commandFlagIndex = request.Arguments.ToList().FindIndex(static a => string.Equals(a, "-Command", StringComparison.OrdinalIgnoreCase));
        commandFlagIndex.ShouldBeGreaterThanOrEqualTo(0);
        (commandFlagIndex + 1).ShouldBeLessThan(request.Arguments.Count);

        string script = request.Arguments[commandFlagIndex + 1];
        script.ShouldNotBeBlank();
        script.ShouldContain("$printerName = $env:YVP_PRINTER_NAME");
        script.ShouldContain("$portName = $env:YVP_PORT_NAME");
        script.ShouldContain("$driverName = $env:YVP_DRIVER_NAME");
        script.ShouldContain($"Add-PrinterPort -Name $portName -PrinterHostAddress '127.0.0.1' -PortNumber {port} }}");
        script.ShouldNotContain("-SNMP", Case.Insensitive);
        script.ShouldContain("Get-PrinterDriver -Name $driverName");
        script.ShouldContain("Add-PrinterDriver -Name $driverName");
        script.ShouldContain("Add-Printer -Name $printerName -DriverName $driverName -PortName $portName");
        script.ShouldContain("Set-Printer -Name $printerName -DriverName $driverName -PortName $portName");
        script.ShouldNotContain(printerName, Case.Insensitive);
        script.ShouldNotContain(expectedPortName, Case.Insensitive);
        script.ShouldNotContain("MS Publisher Imagesetter", Case.Insensitive);
        logGuard.AssertClean();
    }

    [Theory]
    [InlineData("MS Publisher Imagesetter", "YVP_127.0.0.1_9100", "YVP_127.0.0.1_9100", true)]
    [InlineData("ms publisher imagesetter", "yvp_127.0.0.1_9100", "YVP_127.0.0.1_9100", true)]
    [InlineData("MS Publisher Color Printer", "YVP_127.0.0.1_9100", "YVP_127.0.0.1_9100", false)]
    [InlineData("MS Publisher Imagesetter", "YVP_127.0.0.1_19100", "YVP_127.0.0.1_9100", false)]
    [InlineData(null, "YVP_127.0.0.1_9100", "YVP_127.0.0.1_9100", false)]
    [InlineData("MS Publisher Imagesetter", null, "YVP_127.0.0.1_9100", false)]
    public void WindowsSpoolerAdminService_IsExpectedPrinterRegistration_MatchesOnlyImagesetterAndExpectedPort(
        string? registeredDriverName,
        string? registeredPortName,
        string expectedPortName,
        bool expectedResult)
    {
        bool actual = WindowsSpoolerAdminService.IsExpectedPrinterRegistration(
            registeredDriverName,
            registeredPortName,
            expectedPortName);

        actual.ShouldBe(expectedResult);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(0, false)]
    [InlineData(0x1, false)]
    [InlineData(0x2, false)]
    [InlineData(0x4, true)]
    [InlineData(0x6, true)]
    [InlineData(unchecked((int)0x80000004), true)]
    public void WindowsSpoolerAdminService_IsPrinterPendingDeletion_DetectsPendingDeletionBitmask(
        int? registryStatus,
        bool expectedPendingDeletion)
    {
        bool actual = WindowsSpoolerAdminService.IsPrinterPendingDeletion(registryStatus);

        actual.ShouldBe(expectedPendingDeletion);
    }

    [Theory]
    [InlineData("Yes Virtual Printer", 9100, "YVP_127.0.0.1_9100")]
    [InlineData("Custom Virtual Printer", 19100, "YVP_127.0.0.1_19100")]
    [InlineData("Bob's Virtual Printer", 9100, "YVP_127.0.0.1_9100")]
    public async Task WindowsSpoolerAdminService_UnregisterScript_UsesEnvironmentVariablesAndPurgesJobsSafely(
        string printerName,
        int port,
        string expectedPortName)
    {
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var processRunner = new ScriptedProcessRunner(CreateResult(exitCode: 0, stdOut: "YVP_PORT_STATUS=REMOVED\r\n"));
        var service = new WindowsSpoolerAdminService(
            processRunner,
            logGuard.CreateLogger<WindowsSpoolerAdminService>());

        AdminTaskResult result = await service.UnregisterAsync(printerName, port, ct);

        result.Success.ShouldBeTrue();
        result.ErrorCode.ShouldBeNull();
        result.RegistrationState.ShouldBe(PrinterRegistrationState.NotRegistered);
        processRunner.Requests.Count.ShouldBe(1);

        ProcessRunRequest request = processRunner.Requests[0];
        request.FileName.ShouldBe("powershell.exe", StringCompareShould.IgnoreCase);
        request.EnvironmentVariables.ShouldNotBeNull();
        request.EnvironmentVariables["YVP_PRINTER_NAME"].ShouldBe(printerName);
        request.EnvironmentVariables["YVP_PORT_NAME"].ShouldBe(expectedPortName);
        request.EnvironmentVariables["YVP_DRIVER_NAME"].ShouldBe("MS Publisher Imagesetter");

        int commandFlagIndex = request.Arguments.ToList().FindIndex(static a => string.Equals(a, "-Command", StringComparison.OrdinalIgnoreCase));
        commandFlagIndex.ShouldBeGreaterThanOrEqualTo(0);
        (commandFlagIndex + 1).ShouldBeLessThan(request.Arguments.Count);

        string script = request.Arguments[commandFlagIndex + 1];
        script.ShouldContain("$printerName = $env:YVP_PRINTER_NAME");
        script.ShouldContain("$portName = $env:YVP_PORT_NAME");
        script.ShouldNotContain(printerName, Case.Insensitive);
        script.ShouldNotContain("Bob''s Virtual Printer", Case.Insensitive);
        script.ShouldNotContain(expectedPortName, Case.Insensitive);
        script.ShouldContain("Get-PrintJob");
        script.ShouldContain("Remove-PrintJob");
        script.ShouldContain("Remove-Printer");
        script.ShouldContain("$otherPrinters");
        script.ShouldContain("Remove-PrinterPort");
        script.ShouldContain("PermissionDenied");
        script.ShouldContain("YVP_PORT_STATUS=REMOVED");
        script.ShouldContain("YVP_PORT_STATUS=SHARED");
        script.ShouldContain("YVP_PORT_STATUS=LOCKED");
        logGuard.AssertClean();
    }

    [Theory]
    [InlineData("YVP_PORT_STATUS=REMOVED\r\n")]
    [InlineData("")]
    public async Task WindowsSpoolerAdminService_Unregister_WhenPortRemovedOrEmptyStdout_ReturnsNotRegisteredWithRemovedMessage(
        string stdOut)
    {
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var processRunner = new ScriptedProcessRunner(CreateResult(exitCode: 0, stdOut: stdOut));
        var service = new WindowsSpoolerAdminService(
            processRunner,
            logGuard.CreateLogger<WindowsSpoolerAdminService>());

        AdminTaskResult result = await service.UnregisterAsync("Yes Virtual Printer", 9100, ct);

        result.Success.ShouldBeTrue();
        result.ErrorCode.ShouldBeNull();
        result.RegistrationState.ShouldBe(PrinterRegistrationState.NotRegistered);
        result.Message.ShouldContain("已注销打印机“Yes Virtual Printer”并移除端口“YVP_127.0.0.1_9100”");
        logGuard.AssertClean();
    }

    [Fact]
    public async Task WindowsSpoolerAdminService_Unregister_WhenPortSharedByOtherPrinter_ReturnsNotRegisteredAndPreservesPort()
    {
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var processRunner = new ScriptedProcessRunner(CreateResult(exitCode: 0, stdOut: "YVP_PORT_STATUS=SHARED\r\n"));
        var service = new WindowsSpoolerAdminService(
            processRunner,
            logGuard.CreateLogger<WindowsSpoolerAdminService>());

        AdminTaskResult result = await service.UnregisterAsync("Yes Virtual Printer", 9100, ct);

        result.Success.ShouldBeTrue();
        result.ErrorCode.ShouldBeNull();
        result.RegistrationState.ShouldBe(PrinterRegistrationState.NotRegistered);
        result.Message.ShouldContain("仍被其他打印机使用，已保留");
        logGuard.Collector.GetSnapshot().ShouldContain(static r =>
            r.Level == LogLevel.Information && r.Message.Contains("YVP_127.0.0.1_9100", StringComparison.Ordinal));
        logGuard.AssertClean();
    }

    [Fact]
    public async Task WindowsSpoolerAdminService_Unregister_WhenPortRemainsLockedBySpooler_ReturnsNotRegisteredAndLogsWarning()
    {
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        const string stdOut = "YVP_PORT_STATUS=LOCKED\r\nYVP_PORT_ERROR=Remove-PrinterPort: 一个或者多个打印机正在使用指定的端口\r\n";
        var processRunner = new ScriptedProcessRunner(CreateResult(exitCode: 0, stdOut: stdOut));
        var service = new WindowsSpoolerAdminService(
            processRunner,
            logGuard.CreateLogger<WindowsSpoolerAdminService>());

        AdminTaskResult result = await service.UnregisterAsync("Yes Virtual Printer", 9100, ct);

        result.Success.ShouldBeTrue();
        result.ErrorCode.ShouldBeNull();
        result.RegistrationState.ShouldBe(PrinterRegistrationState.NotRegistered);
        result.Message.ShouldContain("暂被打印后台处理程序占用");
        logGuard.Collector.GetSnapshot().ShouldContain(static r =>
            r.Level == LogLevel.Warning && r.Message.Contains("一个或者多个打印机正在使用指定的端口", StringComparison.Ordinal));
        logGuard.AssertClean();
    }

    [Fact]
    public async Task WindowsSpoolerAdminService_Unregister_WhenPowerShellFailsOrTimesOut_ReturnsUnregisterFailed()
    {
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var processRunner = new ScriptedProcessRunner(
            CreateResult(exitCode: 1, stdErr: "Access is denied"),
            new ProcessRunResult(-1, string.Empty, string.Empty, TimedOut: true, IsElevationCancelled: false, LaunchError: null));
        var service = new WindowsSpoolerAdminService(
            processRunner,
            logGuard.CreateLogger<WindowsSpoolerAdminService>());

        AdminTaskResult failedResult = await service.UnregisterAsync("Yes Virtual Printer", 9100, ct);
        failedResult.Success.ShouldBeFalse();
        failedResult.ErrorCode.ShouldBe("UNREGISTER_FAILED");
        failedResult.RegistrationState.ShouldBe(PrinterRegistrationState.Error);
        failedResult.Message.ShouldContain("Access is denied");

        AdminTaskResult timeoutResult = await service.UnregisterAsync("Yes Virtual Printer", 9100, ct);
        timeoutResult.Success.ShouldBeFalse();
        timeoutResult.ErrorCode.ShouldBe("UNREGISTER_FAILED");
        timeoutResult.RegistrationState.ShouldBe(PrinterRegistrationState.Error);
        timeoutResult.Message.ShouldContain("超时");

        logGuard.Collector.GetSnapshot().Count(static r => r.Level == LogLevel.Warning).ShouldBe(2);
        logGuard.AssertClean();
    }

    [Fact]
    public async Task WindowsSpoolerAdminService_WhenPrimaryRegisterFailsAndDriverStoreInfExists_RunsPnputilRundll32AndRetriesPowerShell()
    {
        using var tempDir = new TempDirectoryScope("spooler-fallback-ok");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string driverStoreRoot = tempDir.GetPath("DriverStore");
        string infPath = Path.Combine(driverStoreRoot, "prnge001.inf_amd64_test", "prnge001.inf");
        Directory.CreateDirectory(Path.GetDirectoryName(infPath)!);
        await File.WriteAllTextAsync(infPath, "; test inf", ct);

        var processRunner = new ScriptedProcessRunner(
            CreateResult(exitCode: 1, stdErr: "Add-PrinterDriver failed"),
            CreateResult(exitCode: 0),
            CreateResult(exitCode: 0),
            CreateResult(exitCode: 0));

        var service = new WindowsSpoolerAdminService(
            processRunner,
            logGuard.CreateLogger<WindowsSpoolerAdminService>(),
            driverStoreRoot);

        AdminTaskResult result = await service.RegisterAsync("Yes Virtual Printer", 9100, ct);

        result.Success.ShouldBeTrue();
        result.RegistrationState.ShouldBe(PrinterRegistrationState.Registered);
        processRunner.Requests.Count.ShouldBe(4);

        processRunner.Requests[0].FileName.ShouldBe("powershell.exe", StringCompareShould.IgnoreCase);
        processRunner.Requests[1].FileName.ShouldBe("pnputil.exe", StringCompareShould.IgnoreCase);
        processRunner.Requests[1].Arguments.ShouldBe(["/add-driver", infPath]);

        processRunner.Requests[2].FileName.ShouldBe("rundll32.exe", StringCompareShould.IgnoreCase);
        processRunner.Requests[2].Arguments.ShouldBe(
        [
            "printui.dll,PrintUIEntry",
            "/ia",
            "/m",
            "MS Publisher Imagesetter",
            "/f",
            infPath,
            "/q",
        ]);

        processRunner.Requests[3].FileName.ShouldBe("powershell.exe", StringCompareShould.IgnoreCase);
        logGuard.AssertClean();
    }

    [Theory]
    [InlineData(259)]
    [InlineData(5)]
    public async Task WindowsSpoolerAdminService_WhenPnputilReturnsNonZeroWithoutTimeout_ContinuesToRundll32AndRetry(int pnputilExitCode)
    {
        using var tempDir = new TempDirectoryScope("spooler-fallback-pnp");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string driverStoreRoot = tempDir.GetPath("DriverStore");
        string infPath = Path.Combine(driverStoreRoot, "prnge001.inf_amd64_test", "prnge001.inf");
        Directory.CreateDirectory(Path.GetDirectoryName(infPath)!);
        await File.WriteAllTextAsync(infPath, "; test inf", ct);

        var processRunner = new ScriptedProcessRunner(
            CreateResult(exitCode: 1, stdErr: "driver missing"),
            CreateResult(exitCode: pnputilExitCode, stdErr: "pnputil notice"),
            CreateResult(exitCode: 0),
            CreateResult(exitCode: 0));

        var service = new WindowsSpoolerAdminService(
            processRunner,
            logGuard.CreateLogger<WindowsSpoolerAdminService>(),
            driverStoreRoot);

        AdminTaskResult result = await service.RegisterAsync("Yes Virtual Printer", 9100, ct);

        result.Success.ShouldBeTrue();
        result.RegistrationState.ShouldBe(PrinterRegistrationState.Registered);
        processRunner.Requests.Count.ShouldBe(4);
        processRunner.Requests[2].FileName.ShouldBe("rundll32.exe", StringCompareShould.IgnoreCase);
        logGuard.AssertClean();
    }

    [Fact]
    public async Task WindowsSpoolerAdminService_WhenPrimaryRegisterTimesOut_SkipsFallbackAndReturnsRegisterFailed()
    {
        using var tempDir = new TempDirectoryScope("spooler-fallback-timeout");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string driverStoreRoot = tempDir.GetPath("DriverStore");
        string infPath = Path.Combine(driverStoreRoot, "prnge001.inf_amd64_test", "prnge001.inf");
        Directory.CreateDirectory(Path.GetDirectoryName(infPath)!);
        await File.WriteAllTextAsync(infPath, "; test inf", ct);

        var processRunner = new ScriptedProcessRunner(
            new ProcessRunResult(-1, string.Empty, string.Empty, TimedOut: true, IsElevationCancelled: false, LaunchError: null));

        var service = new WindowsSpoolerAdminService(
            processRunner,
            logGuard.CreateLogger<WindowsSpoolerAdminService>(),
            driverStoreRoot);

        AdminTaskResult result = await service.RegisterAsync("Yes Virtual Printer", 9100, ct);

        result.Success.ShouldBeFalse();
        result.ErrorCode.ShouldBe("REGISTER_FAILED");
        result.RegistrationState.ShouldBe(PrinterRegistrationState.Error);
        processRunner.Requests.Count.ShouldBe(1);
        logGuard.AssertClean();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WindowsSpoolerAdminService_WhenDriverStoreRootMissingOrHasNoInf_SkipsFallbackAndReturnsRegisterFailed(bool createEmptyRootDirectory)
    {
        using var tempDir = new TempDirectoryScope("spooler-fallback-noinf");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string driverStoreRoot = tempDir.GetPath("DriverStore");
        if (createEmptyRootDirectory)
        {
            Directory.CreateDirectory(driverStoreRoot);
        }

        var processRunner = new ScriptedProcessRunner(
            CreateResult(exitCode: 1, stdErr: "Add-PrinterDriver failed"));

        var service = new WindowsSpoolerAdminService(
            processRunner,
            logGuard.CreateLogger<WindowsSpoolerAdminService>(),
            driverStoreRoot);

        AdminTaskResult result = await service.RegisterAsync("Yes Virtual Printer", 9100, ct);

        result.Success.ShouldBeFalse();
        result.ErrorCode.ShouldBe("REGISTER_FAILED");
        result.RegistrationState.ShouldBe(PrinterRegistrationState.Error);
        processRunner.Requests.Count.ShouldBe(1);
        logGuard.AssertClean();
    }

    [Fact]
    public async Task WindowsSpoolerAdminService_WhenRegisterFailsWithStdoutOnlyDiagnostic_PreservesStandardOutputInErrorMessage()
    {
        using var tempDir = new TempDirectoryScope("spooler-fallback-stdout");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string driverStoreRoot = tempDir.GetPath("DriverStore");
        string infPath = Path.Combine(driverStoreRoot, "prnge001.inf_amd64_test", "prnge001.inf");
        Directory.CreateDirectory(Path.GetDirectoryName(infPath)!);
        await File.WriteAllTextAsync(infPath, "; test inf", ct);

        var processRunner = new ScriptedProcessRunner(
            CreateResult(exitCode: 1, stdErr: string.Empty, stdOut: "Primary stdout failure"),
            CreateResult(exitCode: 0),
            CreateResult(exitCode: 0),
            CreateResult(exitCode: 1, stdErr: string.Empty, stdOut: "Retry stdout failure"));

        var service = new WindowsSpoolerAdminService(
            processRunner,
            logGuard.CreateLogger<WindowsSpoolerAdminService>(),
            driverStoreRoot);

        AdminTaskResult result = await service.RegisterAsync("Yes Virtual Printer", 9100, ct);

        result.Success.ShouldBeFalse();
        result.ErrorCode.ShouldBe("REGISTER_FAILED");
        result.RegistrationState.ShouldBe(PrinterRegistrationState.Error);
        result.Message.ShouldContain("Retry stdout failure");
        logGuard.AssertClean();
    }

    [Fact]
    public async Task UninstallCleanupService_UnregistersCustomAndDefaultTargetsClearsSqlitePoolsAndDeletesDataDirectory()
    {
        using var tempDir = new TempDirectoryScope("uninstall-cleanup-custom");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string dataDir = tempDir.GetPath("YesVirtualPrinter");
        var settingsStore = new JsonSettingsStore(dataDir);
        await settingsStore.SaveAsync(new AppSettings { PrinterName = "Custom Virtual Printer", ListenPort = 19100 }, ct);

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

        // Simulate a pooled SQLite handle previously opened against jobs.db so cleanup must clear pools before deletion.
        var pooledConnection = new SqliteConnection($"Data Source={Path.Combine(dataDir, "jobs.db")};Pooling=True");
        await using (pooledConnection)
        {
            await pooledConnection.OpenAsync(ct);
        }

        var spoolerAdmin = new RecordingSpoolerAdminService();
        var cleanupService = new UninstallCleanupService(
            spoolerAdmin,
            logGuard.CreateLogger<UninstallCleanupService>());

        AdminTaskResult result = await cleanupService.ExecuteAsync(dataDir, ct);

        result.Success.ShouldBeTrue();
        Directory.Exists(dataDir).ShouldBeFalse();
        spoolerAdmin.UnregisterCalls.Count.ShouldBe(2);
        spoolerAdmin.UnregisterCalls.ShouldContain(("Custom Virtual Printer", 19100));
        spoolerAdmin.UnregisterCalls.ShouldContain(("Yes Virtual Printer", 9100));
        logGuard.AssertClean();
    }

    [Fact]
    public async Task UninstallCleanupService_WhenSettingsMatchDefault_DeduplicatesUnregisterCalls()
    {
        using var tempDir = new TempDirectoryScope("uninstall-cleanup-dedup");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string dataDir = tempDir.GetPath("YesVirtualPrinter");
        var settingsStore = new JsonSettingsStore(dataDir);
        await settingsStore.SaveAsync(new AppSettings { PrinterName = "Yes Virtual Printer", ListenPort = 9100 }, ct);

        var spoolerAdmin = new RecordingSpoolerAdminService();
        var cleanupService = new UninstallCleanupService(
            spoolerAdmin,
            logGuard.CreateLogger<UninstallCleanupService>());

        AdminTaskResult result = await cleanupService.ExecuteAsync(dataDir, ct);

        result.Success.ShouldBeTrue();
        Directory.Exists(dataDir).ShouldBeFalse();
        spoolerAdmin.UnregisterCalls.ShouldBe([("Yes Virtual Printer", 9100)]);
        logGuard.AssertClean();
    }

    [Fact]
    public async Task UninstallCleanupService_WhenSettingsJsonIsCorrupt_LogsWarningUnregistersDefaultAndDeletesDataDirectory()
    {
        using var tempDir = new TempDirectoryScope("uninstall-cleanup-corrupt");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string dataDir = tempDir.GetPath("YesVirtualPrinter");
        Directory.CreateDirectory(dataDir);
        await File.WriteAllTextAsync(Path.Combine(dataDir, "settings.json"), "{ invalid-json", ct);

        var spoolerAdmin = new RecordingSpoolerAdminService();
        var cleanupService = new UninstallCleanupService(
            spoolerAdmin,
            logGuard.CreateLogger<UninstallCleanupService>());

        AdminTaskResult result = await cleanupService.ExecuteAsync(dataDir, ct);

        result.Success.ShouldBeTrue();
        Directory.Exists(dataDir).ShouldBeFalse();
        spoolerAdmin.UnregisterCalls.ShouldBe([("Yes Virtual Printer", 9100)]);
        logGuard.Collector.GetSnapshot().ShouldContain(static r => r.Level == LogLevel.Warning);
        logGuard.AssertClean();
    }

    [Fact]
    public async Task UninstallCleanupService_WhenDataDirectoryIsBlankDriveRootOrLocalAppData_RefusesDeletion()
    {
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string driveRoot = Path.GetPathRoot(Environment.CurrentDirectory)!;
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        var spoolerAdmin = new RecordingSpoolerAdminService();
        var cleanupService = new UninstallCleanupService(
            spoolerAdmin,
            logGuard.CreateLogger<UninstallCleanupService>());

        AdminTaskResult blankResult = await cleanupService.ExecuteAsync("   ", ct);
        AdminTaskResult rootResult = await cleanupService.ExecuteAsync(driveRoot, ct);
        AdminTaskResult localAppDataResult = await cleanupService.ExecuteAsync(localAppData, ct);

        blankResult.Success.ShouldBeTrue();
        rootResult.Success.ShouldBeTrue();
        localAppDataResult.Success.ShouldBeTrue();
        Directory.Exists(driveRoot).ShouldBeTrue();
        Directory.Exists(localAppData).ShouldBeTrue();
        spoolerAdmin.UnregisterCalls.Count.ShouldBe(3);
        spoolerAdmin.UnregisterCalls.ShouldAllBe(static call =>
            call.PrinterName == "Yes Virtual Printer" && call.Port == 9100);
        logGuard.AssertClean();
    }

    [Fact]
    public async Task UninstallCleanupService_WhenDirectoryContainsUnknownFileOrIsUnrecognizedEmptyDirectory_RefusesDeletion()
    {
        using var tempDir = new TempDirectoryScope("uninstall-cleanup-unknown-layout");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string yvpWithUnknownFile = tempDir.GetPath("YesVirtualPrinter");
        Directory.CreateDirectory(yvpWithUnknownFile);
        string sentinelFile = Path.Combine(yvpWithUnknownFile, "keep.txt");
        await File.WriteAllTextAsync(sentinelFile, "user data", ct);

        string emptyArbitraryDir = tempDir.GetPath("ArbitraryEmptyFolder");
        Directory.CreateDirectory(emptyArbitraryDir);

        var spoolerAdmin = new RecordingSpoolerAdminService();
        var cleanupService = new UninstallCleanupService(
            spoolerAdmin,
            logGuard.CreateLogger<UninstallCleanupService>());

        await cleanupService.ExecuteAsync(yvpWithUnknownFile, ct);
        await cleanupService.ExecuteAsync(emptyArbitraryDir, ct);

        Directory.Exists(yvpWithUnknownFile).ShouldBeTrue();
        File.Exists(sentinelFile).ShouldBeTrue();
        Directory.Exists(emptyArbitraryDir).ShouldBeTrue();
        logGuard.Collector.GetSnapshot().Count(static r =>
            r.Level == LogLevel.Warning
            && r.Message.Contains("Refusing to delete unsafe", StringComparison.Ordinal)).ShouldBeGreaterThanOrEqualTo(2);
        logGuard.AssertClean();
    }

    [Fact]
    public async Task UninstallCleanupService_WhenDataDirectoryIsProtectedSubdirectoryOrUnc_RefusesDeletion()
    {
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string windowsSubdir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", "YesVirtualPrinter");
        string programFilesSubdir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Contoso", "YesVirtualPrinter");
        const string uncPath = @"\\server\share\YesVirtualPrinter";

        var spoolerAdmin = new RecordingSpoolerAdminService();
        var cleanupService = new UninstallCleanupService(
            spoolerAdmin,
            logGuard.CreateLogger<UninstallCleanupService>());

        await cleanupService.ExecuteAsync(windowsSubdir, ct);
        await cleanupService.ExecuteAsync(programFilesSubdir, ct);
        await cleanupService.ExecuteAsync(uncPath, ct);

        logGuard.Collector.GetSnapshot().Count(static r =>
            r.Level == LogLevel.Warning
            && r.Message.Contains("Refusing to delete unsafe", StringComparison.Ordinal)).ShouldBeGreaterThanOrEqualTo(3);
        logGuard.AssertClean();
    }

    [Fact]
    public async Task UninstallCleanupService_WhenDataDirectoryOrDescendantIsReparsePoint_RefusesDeletion()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var tempDir = new TempDirectoryScope("uninstall-cleanup-reparse");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string targetDir = tempDir.GetPath("TargetData");
        Directory.CreateDirectory(targetDir);
        string targetSentinel = Path.Combine(targetDir, "keep.txt");
        await File.WriteAllTextAsync(targetSentinel, "preserve me", ct);

        string junctionRoot = tempDir.GetPath("YesVirtualPrinter");
        string jobsHostDir = tempDir.GetPath("JobsHost");
        string jobsDir = Path.Combine(jobsHostDir, "jobs");
        Directory.CreateDirectory(jobsDir);
        string nestedJunction = Path.Combine(jobsDir, "linked");
        string hostSettings = Path.Combine(jobsHostDir, "settings.json");
        await File.WriteAllTextAsync(hostSettings, "{}", ct);

        try
        {
            await CreateDirectoryJunctionAsync(junctionRoot, targetDir, ct);
            await CreateDirectoryJunctionAsync(nestedJunction, targetDir, ct);

            var spoolerAdmin = new RecordingSpoolerAdminService();
            var cleanupService = new UninstallCleanupService(
                spoolerAdmin,
                logGuard.CreateLogger<UninstallCleanupService>());

            await cleanupService.ExecuteAsync(junctionRoot, ct);
            await cleanupService.ExecuteAsync(jobsHostDir, ct);

            Directory.Exists(junctionRoot).ShouldBeTrue();
            Directory.Exists(targetDir).ShouldBeTrue();
            File.Exists(targetSentinel).ShouldBeTrue();
            Directory.Exists(jobsHostDir).ShouldBeTrue();
            Directory.Exists(nestedJunction).ShouldBeTrue();
            logGuard.Collector.GetSnapshot().Count(static r =>
                r.Level == LogLevel.Warning
                && r.Message.Contains("Refusing to delete unsafe", StringComparison.Ordinal)).ShouldBeGreaterThanOrEqualTo(2);
            logGuard.AssertClean();
        }
        finally
        {
            DeleteJunctionIfExists(nestedJunction);
            DeleteJunctionIfExists(junctionRoot);
        }
    }

    [Fact]
    public async Task UninstallCleanupService_WhenUpdatesDirectoryExists_DeletesCleanDirAndRefusesReparsePoint()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var tempDir = new TempDirectoryScope("uninstall-cleanup-updates");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string cleanDataDir = tempDir.GetPath("YesVirtualPrinter");
        string cleanUpdatesDir = Path.Combine(cleanDataDir, "updates");
        Directory.CreateDirectory(cleanUpdatesDir);
        await File.WriteAllBytesAsync(Path.Combine(cleanUpdatesDir, "YesVirtualPrinter-1.2.0-win-x64.msi"), [1, 2, 3], ct);

        var spoolerAdmin = new RecordingSpoolerAdminService();
        var cleanupService = new UninstallCleanupService(
            spoolerAdmin,
            logGuard.CreateLogger<UninstallCleanupService>());

        AdminTaskResult cleanResult = await cleanupService.ExecuteAsync(cleanDataDir, ct);
        cleanResult.Success.ShouldBeTrue();
        Directory.Exists(cleanDataDir).ShouldBeFalse();

        string targetDir = tempDir.GetPath("TargetOutside");
        Directory.CreateDirectory(targetDir);
        string linkedDataDir = tempDir.GetPath("YesVirtualPrinterLinked");
        string linkedUpdatesDir = Path.Combine(linkedDataDir, "updates");
        Directory.CreateDirectory(linkedUpdatesDir);
        string nestedJunction = Path.Combine(linkedUpdatesDir, "linked");

        try
        {
            await CreateDirectoryJunctionAsync(nestedJunction, targetDir, ct);
            await cleanupService.ExecuteAsync(linkedDataDir, ct);

            Directory.Exists(linkedDataDir).ShouldBeTrue();
            Directory.Exists(nestedJunction).ShouldBeTrue();
            logGuard.AssertClean();
        }
        finally
        {
            DeleteJunctionIfExists(nestedJunction);
        }
    }

    private static async Task CreateDirectoryJunctionAsync(string linkPath, string targetPath, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/d /s /c \"mklink /J \"{linkPath}\" \"{targetPath}\"\"",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        using var process = Process.Start(startInfo);
        process.ShouldNotBeNull();
        Task<string> stdOutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> stdErrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        _ = await stdOutTask.ConfigureAwait(false);
        string stdErr = await stdErrTask.ConfigureAwait(false);
        process.ExitCode.ShouldBe(0, $"Failed to create NTFS junction '{linkPath}' -> '{targetPath}': {stdErr}");
    }

    private static void DeleteJunctionIfExists(string linkPath)
    {
        if (Directory.Exists(linkPath))
        {
            Directory.Delete(linkPath, recursive: false);
        }
    }

    private static ProcessRunResult CreateResult(int exitCode, string stdErr = "", string stdOut = "")
        => new(exitCode, stdOut, stdErr, TimedOut: false, IsElevationCancelled: false, LaunchError: null);

    private sealed class ScriptedProcessRunner(params ProcessRunResult[] responses) : IProcessRunner
    {
        private readonly Queue<ProcessRunResult> _responses = new(responses);

        public List<ProcessRunRequest> Requests { get; } = [];

        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            if (_responses.Count == 0)
            {
                throw new InvalidOperationException($"Unexpected process invocation: {request.FileName}");
            }

            return Task.FromResult(_responses.Dequeue());
        }
    }

    private sealed class RecordingSpoolerAdminService : IWindowsSpoolerAdminService
    {
        public List<(string PrinterName, int Port)> UnregisterCalls { get; } = [];

        public Task<AdminTaskResult> GetStatusAsync(string printerName, int port, CancellationToken cancellationToken = default)
            => Task.FromResult(new AdminTaskResult(true, null, "Not registered", PrinterRegistrationState.NotRegistered));

        public Task<AdminTaskResult> RegisterAsync(string printerName, int port, CancellationToken cancellationToken = default)
            => Task.FromResult(new AdminTaskResult(true, null, "Registered", PrinterRegistrationState.Registered));

        public Task<AdminTaskResult> UnregisterAsync(string printerName, int port, CancellationToken cancellationToken = default)
        {
            UnregisterCalls.Add((printerName, port));
            return Task.FromResult(new AdminTaskResult(true, null, "Unregistered", PrinterRegistrationState.NotRegistered));
        }
    }
}
