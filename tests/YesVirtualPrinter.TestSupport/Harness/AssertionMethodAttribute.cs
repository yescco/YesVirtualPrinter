namespace YesVirtualPrinter.TestSupport.Harness;

/// <summary>
/// Marks a custom test assertion helper method so static analyzers (such as Sonar S2699)
/// recognize calls to the method as valid test assertions.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class AssertionMethodAttribute : Attribute
{
}
