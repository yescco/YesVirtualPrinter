using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Updating;

namespace YesVirtualPrinter.Core.UnitTests.Updating;

public sealed class UpdateHandoffCommandBuilderTests
{
    [Fact]
    public void Build_PassesDynamicPathsViaEnvironmentVariablesAndNeverInterpolatesPaths()
    {
        const string msiPath = @"C:\Users\Bob's PC\AppData\Local\YesVirtualPrinter\updates\YesVirtualPrinter-1.2.0-win-x64.msi";
        const string installDir = @"D:\Custom Apps\Yes Virtual Printer\";
        const string fallbackExe = @"D:\Custom Apps\Yes Virtual Printer\YesVirtualPrinter.App.exe";
        const string defaultExe = @"C:\Program Files\Yes Virtual Printer\YesVirtualPrinter.App.exe";

        DetachedProcessRequest request = UpdateHandoffCommandBuilder.Build(
            currentProcessId: 4321,
            verifiedInstallerPath: msiPath,
            preservedInstallDirectory: installDir,
            fallbackExecutablePath: fallbackExe,
            defaultInstalledExecutablePath: defaultExe);

        request.FileName.ShouldBe("powershell.exe");
        request.EnvironmentVariables.ShouldNotBeNull();
        request.EnvironmentVariables["YVP_WAIT_PID"].ShouldBe("4321");
        request.EnvironmentVariables["YVP_MSI_PATH"].ShouldBe(msiPath);
        request.EnvironmentVariables["YVP_INSTALL_DIR"].ShouldBe(@"D:\Custom Apps\Yes Virtual Printer");
        request.EnvironmentVariables["YVP_FALLBACK_EXE"].ShouldBe(fallbackExe);
        request.EnvironmentVariables["YVP_DEFAULT_INSTALLED_EXE"].ShouldBe(defaultExe);

        int commandIndex = request.Arguments.ToList().FindIndex(static a => string.Equals(a, "-Command", StringComparison.OrdinalIgnoreCase));
        commandIndex.ShouldBeGreaterThanOrEqualTo(0);
        string script = request.Arguments[commandIndex + 1];

        script.ShouldContain("$env:YVP_WAIT_PID");
        script.ShouldContain("$env:YVP_MSI_PATH");
        script.ShouldContain("$env:YVP_INSTALL_DIR");
        script.ShouldContain("$env:YVP_FALLBACK_EXE");
        script.ShouldContain("/passive");
        script.ShouldContain("/norestart");
        script.ShouldNotContain("Bob's PC", Case.Insensitive);
        script.ShouldNotContain("Custom Apps", Case.Insensitive);
    }

    [Fact]
    public void Build_NullInstallDir_LeavesInstallDirEnvEmpty()
    {
        DetachedProcessRequest request = UpdateHandoffCommandBuilder.Build(
            currentProcessId: 100,
            verifiedInstallerPath: @"C:\Temp\app.msi",
            preservedInstallDirectory: null,
            fallbackExecutablePath: @"C:\Temp\YesVirtualPrinter.App.exe",
            defaultInstalledExecutablePath: @"C:\Program Files\Yes Virtual Printer\YesVirtualPrinter.App.exe");

        request.EnvironmentVariables!["YVP_INSTALL_DIR"].ShouldBe(string.Empty);
    }

    [Theory]
    [InlineData(0, @"C:\Temp\a.msi")]
    [InlineData(123, @"relative\a.msi")]
    [InlineData(123, @"C:\Temp\a.exe")]
    [InlineData(123, "C:\\Temp\\a\"b.msi")]
    public void Build_InvalidInputs_ThrowsArgumentException(int pid, string msiPath)
    {
        Should.Throw<ArgumentException>(() => UpdateHandoffCommandBuilder.Build(
            pid,
            msiPath,
            null,
            @"C:\Temp\YesVirtualPrinter.App.exe",
            @"C:\Program Files\Yes Virtual Printer\YesVirtualPrinter.App.exe"));
    }
}
