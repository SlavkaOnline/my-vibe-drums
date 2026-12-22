using System.Reflection;

namespace Drums.UnitTests;

public sealed class ArchitectureTests
{
    [Fact]
    public void Core_не_зависит_ни_от_чего() => Assert.Empty(ForeignReferences(typeof(Core.DrumSignal).Assembly));

    [Fact]
    public void App_зависит_только_от_Core() =>
        Assert.Equal(["Drums.Core"], ForeignReferences(typeof(App.IClock).Assembly));

    private static IEnumerable<string> ForeignReferences(Assembly assembly) =>
        assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .Where(name => name is not ("System" or "netstandard" or "mscorlib") && !name.StartsWith("System.", StringComparison.Ordinal));
}
