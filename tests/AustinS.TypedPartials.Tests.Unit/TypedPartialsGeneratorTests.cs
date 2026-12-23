using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AustinS.TypedPartials.Tests.Unit;

internal sealed partial class TypedPartialsGeneratorTests
{
    private readonly TypedPartialsGenerator _sut = new();

    [Test]
    public async Task Generate_UnsupportedLanguage_ReportsOneActionableDiagnostic(CancellationToken cancellationToken)
    {
        // Arrange
        var options = new CSharpParseOptions(LanguageVersion.CSharp13);
        var driver = CSharpGeneratorDriver.Create([_sut.AsSourceGenerator()], [new RazorText("/_Item.cshtml", "@model string")], options);

        // Act
        var result = driver.RunGenerators(CSharpCompilation.Create("Test"), cancellationToken).GetRunResult();

        // Assert
        await Assert.That(result.Diagnostics.Single().Id).IsEqualTo("ATP003");
        await Assert.That(result.GeneratedTrees.Single().ToString()).DoesNotContain("extension(");
    }

    private static CSharpCompilation CreateCompilation(CancellationToken cancellationToken)
    {
        var source = CSharpSyntaxTree.ParseText(
            """
            namespace Models { public sealed class Row { public readonly record struct Nested(int Id); } }
            namespace Models { public static class Catalog { public sealed record Item(string Name); } }
            namespace Other { public sealed class Row {} }
            """,
            cancellationToken: cancellationToken);

        return CSharpCompilation.Create(
            "Test",
            [source],
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(System.Runtime.CompilerServices.DynamicAttribute).Assembly.Location),
            ]);
    }

    private GeneratorDriverRunResult Run(RazorText[] files, CancellationToken cancellationToken, bool includeAll = false)
    {
        var options = includeAll ? new FileOptions(string.Empty, _ => new Option("typedpartials.include", "true")) : null;
        var driver = CSharpGeneratorDriver.Create([_sut.AsSourceGenerator()], files, optionsProvider: options);

        return driver.RunGenerators(CreateCompilation(cancellationToken), cancellationToken).GetRunResult();
    }

    private sealed class FileOptions(string root, Func<AdditionalText, AnalyzerConfigOptions> getOptions) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Option("build_property.MSBuildProjectDirectory", root);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree)
        {
            throw new NotSupportedException();
        }

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile)
        {
            return getOptions(textFile);
        }
    }

    private sealed class Option(string name, string setting) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            value = setting;

            return key == name;
        }
    }
}
