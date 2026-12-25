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
    public async Task Generate_MethodBodyEdit_ReusesBindingsUntilAliasChanges(CancellationToken cancellationToken)
    {
        // Arrange
        SyntaxTree Parse(string target, int value)
        {
            return CSharpSyntaxTree.ParseText(
                $"global using Item = {target}.Row; class Service {{ int Get() => {value}; }}",
                cancellationToken: cancellationToken);
        }

        var source = Parse("Models", 1);
        var compilation = CreateCompilation(cancellationToken).AddSyntaxTrees(source);

        var driver = CSharpGeneratorDriver.Create(
            [_sut.AsSourceGenerator()],
            [new RazorText("/Views/_Item.cshtml", "@model Item")],
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        // Act
        var initial = driver.RunGenerators(compilation, cancellationToken);
        var body = initial.RunGenerators(compilation.ReplaceSyntaxTree(source, Parse("Models", 2)), cancellationToken);
        var changed = compilation.ReplaceSyntaxTree(source, Parse("Other", 2));
        var updated = body.RunGenerators(changed, cancellationToken).GetRunResult();
        var fresh = driver.RunGenerators(changed, cancellationToken).GetRunResult();

        // Assert
        var steps = body.GetRunResult().Results.Single().TrackedSteps;
        await Assert.That(steps["Bind"].Single().Outputs.Single().Reason).IsEqualTo(IncrementalStepRunReason.Cached);
        await Assert.That(steps["Helpers"].Single().Outputs.Single().Reason).IsEqualTo(IncrementalStepRunReason.Cached);
        await Assert.That(updated.Diagnostics).IsEmpty();
        var code = updated.GeneratedTrees.Single().ToString();
        await Assert.That(code).Contains("ItemAsync(global::Other.Row model)");
        await Assert.That(code).IsEqualTo(fresh.GeneratedTrees.Single().ToString());
    }

    [Test]
    public async Task Generate_RazorEditBetweenBodyEdits_BindsNewModelAndReusesIt(CancellationToken cancellationToken)
    {
        // Arrange
        var file = new RazorText("/Views/_Item.cshtml", "@model Models.Row");
        var first = CSharpSyntaxTree.ParseText("class A { int Get() => 1; }", cancellationToken: cancellationToken);
        var second = CSharpSyntaxTree.ParseText("class B { int Get() => 1; }", cancellationToken: cancellationToken);
        var compilation = CreateCompilation(cancellationToken).AddSyntaxTrees(first, second);

        var driver = CSharpGeneratorDriver.Create(
            [_sut.AsSourceGenerator()],
            [file],
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true))
            .RunGenerators(compilation, cancellationToken);

        // Act
        var firstEdit = CSharpSyntaxTree.ParseText("class A { int Get() => 2; }", cancellationToken: cancellationToken);
        var secondEdit = CSharpSyntaxTree.ParseText("class B { int Get() => 2; }", cancellationToken: cancellationToken);
        var edited = compilation.ReplaceSyntaxTree(first, firstEdit);

        var updated = driver.RunGenerators(edited, cancellationToken)
            .ReplaceAdditionalText(file, new RazorText(file.Path, "@model Other.Row"))
            .RunGenerators(edited, cancellationToken)
            .RunGenerators(edited.ReplaceSyntaxTree(second, secondEdit), cancellationToken).GetRunResult();

        // Assert
        await Assert.That(updated.Diagnostics).IsEmpty();
        await Assert.That(updated.GeneratedTrees.Single().ToString()).Contains("ItemAsync(global::Other.Row model)");
        var steps = updated.Results.Single().TrackedSteps;
        await Assert.That(steps["Bind"].Single().Outputs.Single().Reason).IsEqualTo(IncrementalStepRunReason.Cached);
    }

    [Test]
    public async Task Generate_NullableContextChanges_RecheckBindings(CancellationToken cancellationToken)
    {
        // Arrange
        var source = CSharpSyntaxTree.ParseText("class Service {}", cancellationToken: cancellationToken);
        var compilation = CreateCompilation(cancellationToken).AddSyntaxTrees(source);

        var driver = CSharpGeneratorDriver.Create(
            [_sut.AsSourceGenerator()],
            [new RazorText("/Views/_Item.cshtml", "@model Models.Row")],
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true))
            .RunGenerators(compilation, cancellationToken);

        // Act
        var directive = CSharpSyntaxTree.ParseText("#nullable enable\nclass Service {}", cancellationToken: cancellationToken);
        var options = compilation.Options.WithNullableContextOptions(NullableContextOptions.Enable);
        var fileEdit = driver.RunGenerators(compilation.ReplaceSyntaxTree(source, directive), cancellationToken);
        var projectEdit = driver.RunGenerators(compilation.WithOptions(options), cancellationToken);

        // Assert
        foreach (var edit in new[] { fileEdit, projectEdit })
        {
            var steps = edit.GetRunResult().Results.Single().TrackedSteps;
            await Assert.That(steps["Bind"].Single().Outputs.Single().Reason).IsEqualTo(IncrementalStepRunReason.Unchanged);
            await Assert.That(steps["Helpers"].Single().Outputs.Single().Reason).IsEqualTo(IncrementalStepRunReason.Cached);
        }
    }

    [Test]
    public async Task Generate_ReferenceReplacement_RebindsWithoutSourceEdits(CancellationToken cancellationToken)
    {
        // Arrange
        var library = CreateCompilation(cancellationToken).WithAssemblyName("Library");
        var reference = library.ToMetadataReference();
        var compilation = CSharpCompilation.Create("App", references: [.. library.References, reference]);

        var driver = CSharpGeneratorDriver.Create(
            [_sut.AsSourceGenerator()],
            [new RazorText("/Views/_Item.cshtml", "@model Models.Row")])
            .RunGenerators(compilation, cancellationToken);

        // Act
        var replacement = library.RemoveAllSyntaxTrees().ToMetadataReference();
        var updated = driver.RunGenerators(compilation.ReplaceReference(reference, replacement), cancellationToken).GetRunResult();

        // Assert
        await Assert.That(driver.GetRunResult().GeneratedTrees.Single().ToString()).Contains("ItemAsync(global::Models.Row model)");
        await Assert.That(updated.Diagnostics.Single().Id).IsEqualTo("ATP001");
        await Assert.That(updated.GeneratedTrees.Single().ToString()).DoesNotContain("ItemAsync");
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
