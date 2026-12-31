using Xunit;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.UI.ComponentTests.Harness;

[assembly: AssemblyFixture(typeof(AssemblyExceptionGuardFixture))]

namespace YesVirtualPrinter.UI.ComponentTests.Harness;

/// <summary>
/// Assembly-wide fixture ensuring no unobserved task exceptions escape <c>UI.ComponentTests</c>.
/// </summary>
public sealed class AssemblyExceptionGuardFixture : IAsyncLifetime
{
    private UnobservedTaskExceptionScope? _scope;

    /// <inheritdoc />
    public ValueTask InitializeAsync()
    {
        _scope = new UnobservedTaskExceptionScope();
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        _scope?.FlushAndAssertClean();
        _scope?.Dispose();
        return ValueTask.CompletedTask;
    }
}
