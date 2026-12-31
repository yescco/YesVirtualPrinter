using System.Text.Json;
using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Commands;
using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Core.UnitTests.Windows;

public sealed class AdminTaskCommandBuilderTests
{
    [Fact]
    public void MOD_WINENV_001_1_GetPortNameAndBuildArguments_EmitCanonicalValuesAndOptionalResultFile()
    {
        AdminTaskCommandBuilder.GetPortName(9100).ShouldBe("YVP_127.0.0.1_9100");

        IReadOnlyList<string> baseArgs = AdminTaskCommandBuilder.BuildArguments(
            AdminTaskAction.Register,
            "Yes Virtual Printer",
            9100);

        baseArgs.Count.ShouldBe(6);
        baseArgs[0].ShouldBe("--admin-task");
        baseArgs[1].ShouldBe("register", StringCompareShould.IgnoreCase);
        baseArgs[2].ShouldBe("--printer");
        baseArgs[3].ShouldBe("Yes Virtual Printer");
        baseArgs[4].ShouldBe("--port");
        baseArgs[5].ShouldBe("9100");

        const string resultFile = @"C:\temp\yvp-admin-result.json";
        IReadOnlyList<string> ipcArgs = AdminTaskCommandBuilder.BuildArguments(
            AdminTaskAction.Register,
            "Yes Virtual Printer",
            9100,
            resultFile);

        ipcArgs.Count.ShouldBe(8);
        ipcArgs[6].ShouldBe("--result-file");
        ipcArgs[7].ShouldBe(resultFile);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Printer\nName")]
    [InlineData(@"Printer\Name")]
    [InlineData("Printer/Name")]
    [InlineData("Printer\"Name")]
    [InlineData("Printer\u2018Name")]
    [InlineData("Printer\u2019Name")]
    [InlineData("Printer\u201AName")]
    [InlineData("Printer\u201BName")]
    [InlineData("Printer\u201CName")]
    [InlineData("Printer\u201DName")]
    [InlineData("Printer\u201EName")]
    [InlineData("Printer\u201FName")]
    public void MOD_WINENV_001_2_ValidatePrinterName_WhenInvalid_ThrowsArgumentException(string invalidName)
    {
        Should.Throw<ArgumentException>(() => AdminTaskCommandBuilder.ValidatePrinterName(invalidName));
    }

    [Fact]
    public void MOD_WINENV_001_2b_ValidatePrinterName_AllowsAsciiApostrophe()
    {
        Should.NotThrow(() => AdminTaskCommandBuilder.ValidatePrinterName("Bob's Virtual Printer"));
    }

    [Fact]
    public void MOD_WINENV_001_3_ParseResult_WhenWppBlockedInStdoutOrResultFile_ReturnsProtectedPrintModeBlocked()
    {
        string wppJson = JsonSerializer.Serialize(new AdminTaskResult(
            Success: false,
            ErrorCode: "WPP_ENABLED",
            Message: "Windows Protected Print Mode is enabled.",
            RegistrationState: PrinterRegistrationState.ProtectedPrintModeBlocked));

        var stdoutRun = new ProcessRunResult(
            ExitCode: 1,
            StandardOutput: wppJson,
            StandardError: string.Empty,
            TimedOut: false,
            IsElevationCancelled: false,
            LaunchError: null);

        AdminTaskResult fromStdout = AdminTaskCommandBuilder.ParseResult(stdoutRun);
        fromStdout.Success.ShouldBeFalse();
        fromStdout.ErrorCode.ShouldBe("WPP_ENABLED");
        fromStdout.RegistrationState.ShouldBe(PrinterRegistrationState.ProtectedPrintModeBlocked);

        var shellExecuteRun = new ProcessRunResult(
            ExitCode: 1,
            StandardOutput: string.Empty,
            StandardError: string.Empty,
            TimedOut: false,
            IsElevationCancelled: false,
            LaunchError: null);

        AdminTaskResult fromResultFile = AdminTaskCommandBuilder.ParseResult(shellExecuteRun, wppJson);
        fromResultFile.Success.ShouldBeFalse();
        fromResultFile.ErrorCode.ShouldBe("WPP_ENABLED");
        fromResultFile.RegistrationState.ShouldBe(PrinterRegistrationState.ProtectedPrintModeBlocked);
    }

    [Fact]
    public void MOD_WINENV_001_4_ParseResult_WhenElevationCancelled_ReturnsElevationCancelled()
    {
        var cancelledRun = new ProcessRunResult(
            ExitCode: -1,
            StandardOutput: string.Empty,
            StandardError: string.Empty,
            TimedOut: false,
            IsElevationCancelled: true,
            LaunchError: "The operation was canceled by the user.");

        AdminTaskResult result = AdminTaskCommandBuilder.ParseResult(cancelledRun);

        result.Success.ShouldBeFalse();
        result.RegistrationState.ShouldBe(PrinterRegistrationState.ElevationCancelled);
    }

    [Fact]
    public void MOD_WINENV_001_5_BuildArguments_SupportsCleanupUninstallActionValue3()
    {
        ((int)AdminTaskAction.CleanupUninstall).ShouldBe(3);

        IReadOnlyList<string> args = AdminTaskCommandBuilder.BuildArguments(
            AdminTaskAction.CleanupUninstall,
            "Yes Virtual Printer",
            9100);

        args.ShouldBe(
        [
            "--admin-task",
            "cleanup-uninstall",
            "--printer",
            "Yes Virtual Printer",
            "--port",
            "9100",
        ]);
    }

    [Fact]
    public void MOD_WINENV_001_6_BuildCleanupUninstallArguments_EmitsNormalizedDataDirAndOptionalResultFile()
    {
        string rawDataDir = @"C:\Users\Test User\AppData\Local\YesVirtualPrinter\";
        string expectedDataDir = @"C:\Users\Test User\AppData\Local\YesVirtualPrinter";

        IReadOnlyList<string> baseArgs = AdminTaskCommandBuilder.BuildCleanupUninstallArguments(rawDataDir);
        baseArgs.ShouldBe(
        [
            "--admin-task",
            "cleanup-uninstall",
            "--data-dir",
            expectedDataDir,
        ]);

        const string resultFile = @"C:\temp\yvp-cleanup-result.json";
        IReadOnlyList<string> withResultArgs = AdminTaskCommandBuilder.BuildCleanupUninstallArguments(
            rawDataDir,
            resultFile);

        withResultArgs.ShouldBe(
        [
            "--admin-task",
            "cleanup-uninstall",
            "--data-dir",
            expectedDataDir,
            "--result-file",
            resultFile,
        ]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void MOD_WINENV_001_7_BuildCleanupUninstallArguments_WhenDataDirectoryInvalid_ThrowsArgumentException(string? invalidDataDirectory)
    {
        Should.Throw<ArgumentException>(() => AdminTaskCommandBuilder.BuildCleanupUninstallArguments(invalidDataDirectory!));
    }
}
