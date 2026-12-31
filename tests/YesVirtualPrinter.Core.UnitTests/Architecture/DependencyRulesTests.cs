using NetArchTest.Rules;
using Shouldly;
using Xunit;
using YesVirtualPrinter.TestSupport.Harness;
using ArchTestResult = NetArchTest.Rules.TestResult;

namespace YesVirtualPrinter.Core.UnitTests.Architecture;

public sealed class DependencyRulesTests
{
    [Fact]
    public void CoreAssembly_DoesNotDependOnOuterLayersOrTests()
    {
        ArchTestResult result = Types.InAssembly(CoreAssemblyMarker.Assembly)
            .Should()
            .NotHaveDependencyOnAny(
                "YesVirtualPrinter.Infrastructure",
                "YesVirtualPrinter.UI",
                "YesVirtualPrinter.App",
                "YesVirtualPrinter.TestSupport",
                "YesVirtualPrinter.Core.UnitTests",
                "YesVirtualPrinter.UI.ComponentTests",
                "YesVirtualPrinter.IntegrationTests",
                "Microsoft.Data.Sqlite",
                "Avalonia")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(FormatFailingTypes(result));
    }

    [Fact]
    public void TestSupportAssembly_DoesNotDependOnTestRunnersOrInfrastructure()
    {
        ArchTestResult result = Types.InAssembly(typeof(FakeLogGuard).Assembly)
            .Should()
            .NotHaveDependencyOnAny(
                "YesVirtualPrinter.Infrastructure",
                "YesVirtualPrinter.UI",
                "YesVirtualPrinter.App",
                "YesVirtualPrinter.Core.UnitTests",
                "YesVirtualPrinter.UI.ComponentTests",
                "YesVirtualPrinter.IntegrationTests",
                "Microsoft.Data.Sqlite",
                "Avalonia",
                "Xunit",
                "xunit")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(FormatFailingTypes(result));
    }

    [Fact]
    public void TestSupportTestData_DoesNotDependOnHarness()
    {
        ArchTestResult result = Types.InAssembly(typeof(FakeLogGuard).Assembly)
            .That()
            .ResideInNamespace("YesVirtualPrinter.TestSupport.TestData")
            .Should()
            .NotHaveDependencyOn("YesVirtualPrinter.TestSupport.Harness")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(FormatFailingTypes(result));
    }

    [Fact]
    public void CoreUnitTests_DoesNotDependOnOuterLayersOrSiblingTestProjects()
    {
        ArchTestResult result = Types.InAssembly(typeof(DependencyRulesTests).Assembly)
            .Should()
            .NotHaveDependencyOnAny(
                "YesVirtualPrinter.Infrastructure",
                "YesVirtualPrinter.UI",
                "YesVirtualPrinter.App",
                "YesVirtualPrinter.UI.ComponentTests",
                "YesVirtualPrinter.IntegrationTests",
                "Microsoft.Data.Sqlite",
                "Avalonia")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(FormatFailingTypes(result));
    }

    [Fact]
    public void CoreUnitTestsData_DoesNotDependOnHarness()
    {
        ArchTestResult result = Types.InAssembly(typeof(DependencyRulesTests).Assembly)
            .That()
            .ResideInNamespace("YesVirtualPrinter.Core.UnitTests.TestData")
            .Should()
            .NotHaveDependencyOnAny(
                "YesVirtualPrinter.Core.UnitTests.Harness",
                "YesVirtualPrinter.TestSupport.Harness")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(FormatFailingTypes(result));
    }

    private static string FormatFailingTypes(ArchTestResult result)
    {
        return result.FailingTypeNames is { Count: > 0 }
            ? $"Architecture rule violation in types: {string.Join(", ", result.FailingTypeNames)}"
            : "Architecture rule check failed.";
    }
}
