using Microsoft.Extensions.Logging;
using Shouldly;
using Xunit;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;

namespace YesVirtualPrinter.Core.UnitTests.Canary;

public sealed class PhaseACanaryTests
{
    [Fact]
    public void CoreAssemblyAndBaseline_AreAccessible()
    {
        CoreAssemblyMarker.Assembly.GetName().Name.ShouldBe("YesVirtualPrinter.Core");
        TestTimeBaseline.DefaultUtcNow.Offset.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void TempDirectoryScopeAndDomainAssertions_CreateAndCleanUpFiles()
    {
        string createdFilePath;
        using (var scope = new TempDirectoryScope("canary-core"))
        {
            createdFilePath = scope.GetPath("sample.txt");
            File.WriteAllText(createdFilePath, "canary-payload");
            createdFilePath.ShouldExistAsNonEmptyFile();
        }

        File.Exists(createdFilePath).ShouldBeFalse();
    }

    [Fact]
    public void FakeLogGuard_WhenCleanAndWhenExpectedErrorTriggered_PassesAssertClean()
    {
        using var cleanGuard = new FakeLogGuard();
        ILogger cleanLogger = cleanGuard.CreateLogger("Canary.Clean");
        cleanLogger.Log(LogLevel.Information, default, "Normal informational log", null, static (state, _) => state);
        cleanGuard.AssertClean();

        using var expectedGuard = new FakeLogGuard();
        expectedGuard.ExpectError("GS_NOT_FOUND");
        ILogger expectedLogger = expectedGuard.CreateLogger("Canary.Expected");
        expectedLogger.Log(LogLevel.Error, default, "Render failed with GS_NOT_FOUND", null, static (state, _) => state);
        expectedGuard.AssertClean();

        expectedGuard.Collector.Count.ShouldBe(1);
    }

    [Fact]
    public void FakeLogGuard_Disprove_WhenUndeclaredErrorOrMissingExpectedError_Throws()
    {
        var undeclaredGuard = new FakeLogGuard();
        ILogger undeclaredLogger = undeclaredGuard.CreateLogger("Canary.Undeclared");
        undeclaredLogger.Log(LogLevel.Error, default, "Unexpected failure in pipeline", null, static (state, _) => state);

        InvalidOperationException undeclaredEx = Should.Throw<InvalidOperationException>(
            () => undeclaredGuard.AssertClean());
        undeclaredEx.Message.ShouldContain("Undeclared Error/Critical logs");

        var criticalGuard = new FakeLogGuard();
        ILogger criticalLogger = criticalGuard.CreateLogger("Canary.Critical");
        criticalLogger.Log(LogLevel.Critical, default, "Fatal unexpected fault", null, static (state, _) => state);

        InvalidOperationException disposeEx = Should.Throw<InvalidOperationException>(
            () => criticalGuard.Dispose());
        disposeEx.Message.ShouldContain("Undeclared Error/Critical logs");

        var missingExpectedGuard = new FakeLogGuard();
        missingExpectedGuard.ExpectError("EXPECTED_TIMEOUT");
        ILogger quietLogger = missingExpectedGuard.CreateLogger("Canary.Quiet");
        quietLogger.Log(LogLevel.Warning, default, "Only a warning, no error emitted", null, static (state, _) => state);

        InvalidOperationException missingEx = Should.Throw<InvalidOperationException>(
            () => missingExpectedGuard.AssertClean());
        missingEx.Message.ShouldContain("Expected Error logs not triggered");
    }
}
