using Xunit;
using YesVirtualPrinter.Core.UnitTests.Harness;
using YesVirtualPrinter.TestSupport.Harness;

[assembly: AssemblyFixture(typeof(AssemblyExceptionGuardFixture))]

namespace YesVirtualPrinter.Core.UnitTests.Harness;

/// <summary>
/// Assembly-wide fixture ensuring no unobserved task exceptions escape <c>Core.UnitTests</c>.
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
