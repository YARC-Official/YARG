using System.Text.Json;
using NUnit.Framework;
using YARG.Core.Chart;

namespace YARG.Core.UnitTests;

public class ArchitectureTests
{
    [Test]
    public void CoreUsesOnlyStandaloneDependencies()
    {
        string[] allowed =
        [
            "netstandard", "Melanchall.DryWetMidi", "Newtonsoft.Json",
            "System.Runtime.CompilerServices.Unsafe", "ZString"
        ];
        var references = typeof(SongChart).Assembly.GetReferencedAssemblies();
        Assert.That(references.Select(reference => reference.Name), Is.SubsetOf(allowed),
            "Review new dependencies for standalone use before adding them to this list.");
    }

    [Test]
    public void UnityPackageDoesNotReferenceTheGameOrEngine()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(TestContext.CurrentContext.TestDirectory, "YARG.Core.asmdef")));
        var assembly = document.RootElement;
        Assert.That(assembly.GetProperty("noEngineReferences").GetBoolean(), Is.True);
        Assert.That(assembly.GetProperty("references").GetArrayLength(), Is.Zero);
        Assert.That(assembly.GetProperty("precompiledReferences").GetArrayLength(), Is.Zero);
    }
}
