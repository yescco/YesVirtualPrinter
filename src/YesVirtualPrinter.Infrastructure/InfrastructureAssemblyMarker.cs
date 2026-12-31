using System.Reflection;

namespace YesVirtualPrinter.Infrastructure;

/// <summary>
/// Assembly marker for <c>YesVirtualPrinter.Infrastructure</c>.
/// </summary>
public static class InfrastructureAssemblyMarker
{
    /// <summary>
    /// Gets the <see cref="System.Reflection.Assembly"/> for <c>YesVirtualPrinter.Infrastructure</c>.
    /// </summary>
    public static Assembly Assembly => typeof(InfrastructureAssemblyMarker).Assembly;
}
