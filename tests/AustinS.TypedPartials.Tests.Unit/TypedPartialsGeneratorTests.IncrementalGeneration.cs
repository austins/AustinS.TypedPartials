using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AustinS.TypedPartials.Tests.Unit;

internal sealed partial class TypedPartialsGeneratorTests
{
    [Test]
    public async Task Generate_MarkupOnlyEdit_ReusesModelProbesAndHelpers(CancellationToken cancellationToken)
    {
        // Arrange
        var file = new RazorText("/Pages/_Item.cshtml", "@model Models.Row\n<p>Old</p>");
        var compilation = CreateCompilation(cancellationToken);

        var driver = CSharpGeneratorDriver.Create(
            [_sut.AsSourceGenerator()],
            [file, new RazorText("/Pages/_Title.cshtml", "@model string")],
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true))
            .RunGenerators(compilation, cancellationToken);

        // Act
        var updated = driver.ReplaceAdditionalText(file, new RazorText(file.Path, "\n@model Models.Row\n<p>New</p>"))
            .RunGenerators(compilation, cancellationToken).GetRunResult();

        // Assert
        await Assert.That(updated.Diagnostics).IsEmpty();
        var steps = updated.Results.Single().TrackedSteps;
        await Assert.That(steps["Prepare"].Single().Outputs.Single().Reason).IsEqualTo(IncrementalStepRunReason.Cached);

        await Assert.That(steps["Bind"].Single().Outputs.Select(o => o.Reason))
            .IsEquivalentTo([IncrementalStepRunReason.Cached, IncrementalStepRunReason.Cached]);

        await Assert.That(steps["Helpers"].Single().Outputs.Single().Reason).IsEqualTo(IncrementalStepRunReason.Cached);
    }

    [Test]
    public async Task Generate_ModelEdit_ReusesOtherViewScopesAndIsolatesInvalidTypes(CancellationToken cancellationToken)
    {
        // Arrange
        var file = new RazorText("/Views/_A.cshtml", "@model string");
        var compilation = CreateCompilation(cancellationToken);

        var driver = CSharpGeneratorDriver.Create(
            [_sut.AsSourceGenerator()],
            [
                file,
                new RazorText("/Views/_B.cshtml", "@using Other\n@model Row"),
                new RazorText("/Views/_C.cshtml", "@model Models.Row?"),
                new RazorText("/Views/_D.cshtml", "@model string"),
            ],
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true))
            .RunGenerators(compilation, cancellationToken);

        // Act
        var result = driver.ReplaceAdditionalText(file, new RazorText(file.Path, "@model List<"))
            .RunGenerators(compilation, cancellationToken).GetRunResult();

        // Assert
        var diagnostic = result.Diagnostics.Single();
        await Assert.That(diagnostic.Id).IsEqualTo("ATP001");
        await Assert.That(diagnostic.Location.GetLineSpan().Path).IsEqualTo(file.Path);
        var code = result.GeneratedTrees.Single().ToString();
        await Assert.That(code).DoesNotContain("AAsync(");
        await Assert.That(code).Contains("BAsync(global::Other.Row model)");
        await Assert.That(code).Contains("CAsync(global::Models.Row? model)");
        await Assert.That(code).Contains("DAsync(string model)");

        var scopes = result.Results.Single().TrackedSteps["ModelScope"].SelectMany(step => step.Outputs);
        await Assert.That(scopes.Count(output => output.Reason == IncrementalStepRunReason.Cached)).IsEqualTo(3);
    }

    [Test]
    public async Task Generate_CSharpEdits_ReusesHelpersOnlyWhenModelStillResolves(CancellationToken cancellationToken)
    {
        // Arrange
        var compilation = CreateCompilation(cancellationToken);

        var driver = CSharpGeneratorDriver.Create(
            [_sut.AsSourceGenerator()],
            [new RazorText("/Views/_Item.cshtml", "@model Models.Row")],
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true))
            .RunGenerators(compilation, cancellationToken);

        // Act
        var edit = CSharpSyntaxTree.ParseText("class Unrelated {}", cancellationToken: cancellationToken);
        var unrelated = driver.RunGenerators(compilation.AddSyntaxTrees(edit), cancellationToken);
        var removed = unrelated.RunGenerators(compilation.RemoveAllSyntaxTrees(), cancellationToken).GetRunResult();

        // Assert
        var steps = unrelated.GetRunResult().Results.Single().TrackedSteps;
        await Assert.That(steps["Helpers"].Single().Outputs.Single().Reason).IsEqualTo(IncrementalStepRunReason.Cached);
        await Assert.That(removed.Diagnostics.Single().Id).IsEqualTo("ATP001");
        await Assert.That(removed.GeneratedTrees.Single().ToString()).DoesNotContain("ItemAsync");
    }

    [Test]
    public async Task Generate_ImportChanges_RebindsAllAffectedModels(CancellationToken cancellationToken)
    {
        // Arrange
        var imports = new RazorText("/Pages/_ViewImports.cshtml", "@using Models");
        var compilation = CreateCompilation(cancellationToken);

        var driver = CSharpGeneratorDriver.Create(
            [_sut.AsSourceGenerator()],
            [imports, new RazorText("/Pages/_First.cshtml", "@model Row"), new RazorText("/Pages/Sub/_Second.cshtml", "@model Row")])
            .RunGenerators(compilation, cancellationToken);

        // Act
        var updated = driver.ReplaceAdditionalText(imports, new RazorText(imports.Path, "@using Other"))
            .RunGenerators(compilation, cancellationToken).GetRunResult();

        // Assert
        await Assert.That(updated.Diagnostics).IsEmpty();
        var code = updated.GeneratedTrees.Single().ToString();
        await Assert.That(code).Contains("FirstAsync(global::Other.Row model)");
        await Assert.That(code).Contains("SecondAsync(global::Other.Row model)");
        await Assert.That(code).DoesNotContain("global::Models.Row");
    }
}
