using NetArchTest.Rules;
using Shouldly;
using Xunit;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.UI.Views;
using ArchTestResult = NetArchTest.Rules.TestResult;

namespace YesVirtualPrinter.UI.ComponentTests.Architecture;

public sealed class ComponentDependencyTests
{
    [Fact]
    public void UiAssembly_DoesNotDependOnInfrastructureAppOrTests()
    {
        ArchTestResult result = Types.InAssembly(typeof(MainWindow).Assembly)
            .Should()
            .NotHaveDependencyOnAny(
                "YesVirtualPrinter.Infrastructure",
                "YesVirtualPrinter.App",
                "YesVirtualPrinter.TestSupport",
                "YesVirtualPrinter.Core.UnitTests",
                "YesVirtualPrinter.UI.ComponentTests",
                "YesVirtualPrinter.IntegrationTests",
                "Microsoft.Data.Sqlite")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(FormatFailingTypes(result));
    }

    [Fact]
    public void UiComponentTests_DoesNotDependOnInfrastructureAppOrSiblingTestProjects()
    {
        ArchTestResult result = Types.InAssembly(typeof(ComponentDependencyTests).Assembly)
            .Should()
            .NotHaveDependencyOnAny(
                "YesVirtualPrinter.Infrastructure",
                "YesVirtualPrinter.App",
                "YesVirtualPrinter.Core.UnitTests",
                "YesVirtualPrinter.IntegrationTests",
                "Microsoft.Data.Sqlite")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(FormatFailingTypes(result));
    }

    [Fact]
    public void TestData_DoesNotDependOnHarness()
    {
        ArchTestResult uiTestDataResult = Types.InAssembly(typeof(ComponentDependencyTests).Assembly)
            .That()
            .ResideInNamespace("YesVirtualPrinter.UI.ComponentTests.TestData")
            .Should()
            .NotHaveDependencyOnAny(
                "YesVirtualPrinter.UI.ComponentTests.Harness",
                "YesVirtualPrinter.TestSupport.Harness")
            .GetResult();

        uiTestDataResult.IsSuccessful.ShouldBeTrue(FormatFailingTypes(uiTestDataResult));

        ArchTestResult sharedTestDataResult = Types.InAssembly(typeof(FakeLogGuard).Assembly)
            .That()
            .ResideInNamespace("YesVirtualPrinter.TestSupport.TestData")
            .Should()
            .NotHaveDependencyOn("YesVirtualPrinter.TestSupport.Harness")
            .GetResult();

        sharedTestDataResult.IsSuccessful.ShouldBeTrue(FormatFailingTypes(sharedTestDataResult));
    }

    private static string FormatFailingTypes(ArchTestResult result)
    {
        return result.FailingTypeNames is { Count: > 0 }
            ? $"Component architecture rule violation in types: {string.Join(", ", result.FailingTypeNames)}"
            : "Component architecture rule check failed.";
    }
}
