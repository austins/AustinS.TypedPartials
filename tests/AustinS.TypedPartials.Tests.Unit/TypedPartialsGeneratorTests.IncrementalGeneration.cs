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

        var steps = result.Results.Single().TrackedSteps;
        var scopes = steps["ModelScope"].SelectMany(step => step.Outputs);
        await Assert.That(scopes.Count(output => output.Reason == IncrementalStepRunReason.Cached)).IsEqualTo(3);
        var fields = steps["ProbeField"].SelectMany(step => step.Outputs);
        await Assert.That(fields.Count(output => output.Reason == IncrementalStepRunReason.Cached)).IsEqualTo(2);
    }

    [Test]
    public async Task Generate_UsingEdit_ReusesHelpersUntilResolvedTypeChanges(CancellationToken cancellationToken)
    {
        // Arrange
        var file = new RazorText("/Views/_Item.cshtml", "@using Models\n@model Row");
        var unused = new RazorText(file.Path, "@using Models\n@using System.Text\n@model Row");
        var changed = new RazorText(file.Path, "@using Other\n@model Row");
        var compilation = CreateCompilation(cancellationToken);

        var driver = CSharpGeneratorDriver.Create(
            [_sut.AsSourceGenerator()],
            [file],
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true))
            .RunGenerators(compilation, cancellationToken);

        // Act
        var same = driver.ReplaceAdditionalText(file, unused).RunGenerators(compilation, cancellationToken);
        var updated = same.ReplaceAdditionalText(unused, changed).RunGenerators(compilation, cancellationToken).GetRunResult();

        // Assert
        var steps = same.GetRunResult().Results.Single().TrackedSteps;
        await Assert.That(steps["ProbeField"].Single().Outputs.Single().Reason).IsEqualTo(IncrementalStepRunReason.Cached);
        await Assert.That(steps["Helpers"].Single().Outputs.Single().Reason).IsEqualTo(IncrementalStepRunReason.Unchanged);
        await Assert.That(updated.Diagnostics).IsEmpty();
        await Assert.That(updated.GeneratedTrees.Single().ToString()).Contains("ItemAsync(global::Other.Row model)");
    }

    [Test]
    public async Task Generate_UnresolvedModelEdit_UpdatesDiagnosticWithoutRegeneratingHelpers(CancellationToken cancellationToken)
    {
        // Arrange
        var file = new RazorText("/Views/_Item.cshtml", "@model Missing");
        var changed = new RazorText(file.Path, "\n@model StillMissing");
        var compilation = CreateCompilation(cancellationToken);

        var driver = CSharpGeneratorDriver.Create(
            [_sut.AsSourceGenerator()],
            [file],
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true))
            .RunGenerators(compilation, cancellationToken);

        // Act
        var result = driver.ReplaceAdditionalText(file, changed).RunGenerators(compilation, cancellationToken).GetRunResult();

        // Assert
        var diagnostic = result.Diagnostics.Single();
        await Assert.That(diagnostic.Id).IsEqualTo("ATP001");
        await Assert.That(diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture)).Contains("StillMissing");
        await Assert.That(diagnostic.Location.GetLineSpan().StartLinePosition.Line).IsEqualTo(1);
        var steps = result.Results.Single().TrackedSteps;
        await Assert.That(steps["Helpers"].Single().Outputs.Single().Reason).IsEqualTo(IncrementalStepRunReason.Unchanged);
    }

    [Test]
    [Arguments("", "")]
    [Arguments("#region Service\n", "\n#endregion")]
    [Arguments("#pragma warning disable CS0168\n", "")]
    [Arguments("#nullable enable\n", "")]
    [Arguments("#nullable disable\n#region Service\n", "\n#endregion\n#pragma warning restore CS0168")]
    public async Task Generate_MethodBodyEdit_ReusesBindingsUntilAliasChanges(
        string header,
        string footer,
        CancellationToken cancellationToken)
    {
        // Arrange
        SyntaxTree Parse(string target, int value)
        {
            return CSharpSyntaxTree.ParseText(
                $"{header}global using Item = {target}.Row; class Service {{ int Get() => {value}; }}{footer}",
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
    [Arguments(10_000, "", "i++;", "", IncrementalStepRunReason.Cached)]
    [Arguments(20, "#pragma warning disable CS0168\n", "i++;", "", IncrementalStepRunReason.Cached)]
    [Arguments(10_000, "#pragma warning disable CS0168\n", "i++;", "", IncrementalStepRunReason.Cached)]
    [Arguments(10_000, "if (i > 0) {\n#region Work\n", "i++;", "#endregion\n}", IncrementalStepRunReason.Cached)]
    [Arguments(254, "switch (i) { case 1:\n", "i++;", "#pragma warning disable CS0168\nbreak; }", IncrementalStepRunReason.Cached)]
    [Arguments(20_000, "switch (i) { case 1:\n", "i++;", "#pragma warning disable CS0168\nbreak; }", IncrementalStepRunReason.Cached)]
    [Arguments(20_000, "switch (i) { case 1:\n", "i++;", "#nullable restore\nbreak; }", IncrementalStepRunReason.Unchanged)]
    [Arguments(10_000, "switch (i) { case 1:\n#region Work\n", "i++;", "#endregion\nbreak; }\n#if true\n#endif\n", IncrementalStepRunReason.Unchanged)]
    [Arguments(10_000, "#region Work\n", "i++; // #", "#endregion\n", IncrementalStepRunReason.Unchanged)]
    public Task Generate_BodyEditWithNullableHeader_BoundsDirectiveSearch(
        int count,
        string prefix,
        string statement,
        string suffix,
        IncrementalStepRunReason expectedBinding,
        CancellationToken cancellationToken)
    {
        // Arrange
        var statements = string.Concat(Enumerable.Repeat(statement + "\n", count));

        return AssertDirectiveSearchAsync(prefix + statements + suffix, expectedBinding, cancellationToken);
    }

    [Test]
    [Arguments(1, 300, IncrementalStepRunReason.Cached)]
    [Arguments(10_000, 253, IncrementalStepRunReason.Unchanged)]
    public Task Generate_HashesInOneComment_BoundsTriviaSearch(
        int padding,
        int hashes,
        IncrementalStepRunReason expectedBinding,
        CancellationToken cancellationToken)
    {
        // Arrange
        var statements = string.Concat(Enumerable.Repeat("i++;\n", 300));
        var comments = string.Concat(Enumerable.Repeat("// padding\n", padding));
        var body = $"#region Work\n{statements}{comments}// {new string('#', hashes)}\n#endregion\n";

        return AssertDirectiveSearchAsync(body, expectedBinding, cancellationToken);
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
    [Arguments("class Service {}", "#nullable enable\nclass Service {}")]
    [Arguments("#nullable enable\nclass Service {}", "class Service {}")]
    [Arguments("#nullable enable\nclass Service {}", "#nullable disable\nclass Service {}")]
    [Arguments("#nullable enable\nclass Service {}", "class Service {}\n#nullable enable")]
    [Arguments("#nullable enable\nclass Service {}", "#nullable enable\nclass Service {}\n#nullable restore")]
    [Arguments("#nullable enable\nclass Service {}", "#nullable enable\nclass Service {}\n#if true\n#endif\n#pragma warning restore CS0168")]
    [Arguments("#if true\nclass Service {}\n#endif", "#if true\nclass Service { }\n#endif")]
    public async Task Generate_DirectiveOrOptionsChanges_RecheckBindings(
        string before,
        string after,
        CancellationToken cancellationToken)
    {
        // Arrange
        var source = CSharpSyntaxTree.ParseText(before, cancellationToken: cancellationToken);
        var compilation = CreateCompilation(cancellationToken).AddSyntaxTrees(source);

        var driver = CSharpGeneratorDriver.Create(
            [_sut.AsSourceGenerator()],
            [new RazorText("/Views/_Item.cshtml", "@model Models.Row")],
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true))
            .RunGenerators(compilation, cancellationToken);

        // Act
        var directive = CSharpSyntaxTree.ParseText(after, cancellationToken: cancellationToken);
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

    private async Task AssertDirectiveSearchAsync(
        string body,
        IncrementalStepRunReason expectedBinding,
        CancellationToken cancellationToken)
    {
        // Arrange
        SyntaxTree Parse(int value)
        {
            return CSharpSyntaxTree.ParseText(
                $"#nullable enable\nclass Service {{ void Run() {{ int i = {value};\n{body} }} }}",
                cancellationToken: cancellationToken);
        }

        var source = Parse(1);
        var compilation = CreateCompilation(cancellationToken).AddSyntaxTrees(source);
        var edited = compilation.ReplaceSyntaxTree(source, Parse(2));

        var driver = CSharpGeneratorDriver.Create(
            [_sut.AsSourceGenerator()],
            [new RazorText("/Views/_Item.cshtml", "@model Models.Row")],
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true))
            .RunGenerators(compilation, cancellationToken);

        // Act
        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = driver.RunGenerators(edited, cancellationToken);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        var updated = result.GetRunResult();
        await Assert.That(updated.Diagnostics).IsEmpty();
        var steps = updated.Results.Single().TrackedSteps;
        await Assert.That(steps["Bind"].Single().Outputs.Single().Reason).IsEqualTo(expectedBinding);
        await Assert.That(steps["Helpers"].Single().Outputs.Single().Reason).IsEqualTo(IncrementalStepRunReason.Cached);

        // Walking both method bodies allocates several MiB even when the binding is cached.
        await Assert.That(allocated).IsLessThan(1_048_576L);
    }
}
