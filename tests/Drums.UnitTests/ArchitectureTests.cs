using System.Reflection;

namespace Drums.UnitTests;

public sealed class ArchitectureTests
{
    [Fact]
    public void Core_depends_on_nothing() => Assert.Empty(ForeignReferences(typeof(Core.DrumSignal).Assembly));

    [Fact]
    public void App_depends_only_on_Core() =>
        Assert.Equal(["Drums.Core"], ForeignReferences(typeof(App.IClock).Assembly));

    private static IEnumerable<string> ForeignReferences(Assembly assembly) =>
        assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .Where(name => name is not ("System" or "netstandard" or "mscorlib") && !name.StartsWith("System.", StringComparison.Ordinal));
}
