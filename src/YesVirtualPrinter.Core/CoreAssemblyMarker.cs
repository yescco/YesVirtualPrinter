using System.Reflection;

namespace YesVirtualPrinter.Core;

/// <summary>
/// Assembly marker for <c>YesVirtualPrinter.Core</c>.
/// </summary>
public static class CoreAssemblyMarker
{
    /// <summary>
    /// Gets the <see cref="System.Reflection.Assembly"/> for <c>YesVirtualPrinter.Core</c>.
    /// </summary>
    public static Assembly Assembly => typeof(CoreAssemblyMarker).Assembly;
}
