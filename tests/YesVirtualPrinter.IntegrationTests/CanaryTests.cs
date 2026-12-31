using Microsoft.Extensions.Logging;
using Shouldly;
using Xunit;
using YesVirtualPrinter.App;
using YesVirtualPrinter.Core;
using YesVirtualPrinter.Infrastructure;
using YesVirtualPrinter.TestSupport.Harness;

namespace YesVirtualPrinter.IntegrationTests;

public sealed class CanaryTests
{
    [Fact]
    public void ProgramEntrypointAndAssemblyMarkers_AreAccessible()
    {
        typeof(Program).IsPublic.ShouldBeTrue();
        CoreAssemblyMarker.Assembly.GetName().Name.ShouldBe("YesVirtualPrinter.Core");
        InfrastructureAssemblyMarker.Assembly.GetName().Name.ShouldBe("YesVirtualPrinter.Infrastructure");
    }

    [Fact]
    public void TempDirectoryScopeAndFakeLogGuard_WorkInIntegrationLayer()
    {
        string probePath;
        using (var tempDir = new TempDirectoryScope("canary-integration"))
        {
            probePath = tempDir.GetPath("probe.bin");
            File.WriteAllBytes(probePath, [1, 2, 3]);
            probePath.ShouldExistAsNonEmptyFile();
        }

        File.Exists(probePath).ShouldBeFalse();

        using var logGuard = new FakeLogGuard();
        ILogger logger = logGuard.CreateLogger("Integration.Canary");
        logger.Log(LogLevel.Information, default, "Integration canary log check", null, static (state, _) => state);
        logGuard.AssertClean();
    }
}
