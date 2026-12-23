using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AustinS.TypedPartials.Tests.Unit;

internal sealed partial class TypedPartialsGeneratorTests
{
    [Test]
    public async Task Generate_InheritedModel_ReportsMovedDirectiveOnceAndHonorsOverride(CancellationToken cancellationToken)
    {
        // Arrange
        var imports = new RazorText("/Views/_ViewImports.cshtml", "@model Missing");
        var compilation = CreateCompilation(cancellationToken);

        var driver = CSharpGeneratorDriver.Create(
            [_sut.AsSourceGenerator()],
            [imports, new RazorText("/Views/_A.cshtml", "A"), new RazorText("/Views/_B.cshtml", "B"), new RazorText("/Views/_C.cshtml", "@model int")])
            .RunGenerators(compilation, cancellationToken);

        // Act
        var moved = driver.ReplaceAdditionalText(imports, new RazorText(imports.Path, "\n@model Missing"))
            .RunGenerators(compilation, cancellationToken).GetRunResult();

        var fixedModel = driver.ReplaceAdditionalText(imports, new RazorText(imports.Path, "@model string"))
            .RunGenerators(compilation, cancellationToken).GetRunResult();

        // Assert
        var diagnostic = moved.Diagnostics.Single();
        await Assert.That(diagnostic.Id).IsEqualTo("ATP001");
        await Assert.That(diagnostic.Location.GetLineSpan().Path).IsEqualTo(imports.Path);
        await Assert.That(diagnostic.Location.GetLineSpan().StartLinePosition).IsEqualTo(new Microsoft.CodeAnalysis.Text.LinePosition(1, 7));
        var code = fixedModel.GeneratedTrees.Single().ToString();
        await Assert.That(code).Contains("AAsync(string model)");
        await Assert.That(code).Contains("BAsync(string model)");
        await Assert.That(code).Contains("CAsync(int model)");
    }

    [Test]
    [Arguments("bool", "bool")]
    [Arguments("decimal?", "decimal?")]
    [Arguments("Guid", "global::System.Guid")]
    [Arguments("DayOfWeek", "global::System.DayOfWeek")]
    [Arguments("dynamic", "dynamic")]
    [Arguments("object?", "object?")]
    [Arguments("string?[]", "string?[]")]
    [Arguments("int[,]", "int[,]")]
    [Arguments("int[][]", "int[][]")]
    [Arguments("Models.Row.Nested", "global::Models.Row.Nested")]
    [Arguments("Models.Catalog.Item", "global::Models.Catalog.Item")]
    [Arguments("Models.Catalog.Item[]", "global::Models.Catalog.Item[]")]
    [Arguments("global::Models.Row", "global::Models.Row")]
    [Arguments("IEnumerable<Models.Row>", "global::System.Collections.Generic.IEnumerable<global::Models.Row>")]
    [Arguments("List<int?>", "global::System.Collections.Generic.List<int?>")]
    [Arguments(
        "Dictionary<string, List<(int Id, string? Name)[]>>",
        "global::System.Collections.Generic.Dictionary<string, global::System.Collections.Generic.List<(int Id, string? Name)[]>>")]
    public async Task Generate_ModelShape_PreservesAllReceiverSignatures(string model, string expected, CancellationToken cancellationToken)
    {
        // Act
        var result = Run([new RazorText("/Shared/_Item.cshtml", $"@model {model}")], cancellationToken);

        // Assert
        await Assert.That(result.Diagnostics).IsEmpty();
        var root = await result.GeneratedTrees.Single().GetRootAsync(cancellationToken);
        var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
        await Assert.That(methods.Select(m => m.Identifier.ValueText)).IsEquivalentTo(["ItemAsync", "Item", "Item"]);
        foreach (var method in methods)
        {
            await Assert.That(method.ParameterList.Parameters.Single().Type?.ToString()).IsEqualTo(expected);
        }
    }

    [Test]
    public async Task Generate_InheritedAndLocalImports_PreservesNestedModel(CancellationToken cancellationToken)
    {
        // Arrange
        RazorText[] files =
        [
            new("/Pages/_ViewImports.cshtml", "@using Models"),
            new("/Views/_ViewImports.cshtml", "@using Other"),
            new("/Pages/News/_Rows.cshtml", "@using Key = System.Int32\n@model IReadOnlyList<(Key Id, Row? Item)>"),
            new("/Views/Shared/_Summary.cshtml", "@model (string Text, int Count)"),
            new("/Views/_Name.cshtml", "@model string?"),
        ];

        // Act
        var result = Run(files, cancellationToken);

        // Assert
        await Assert.That(result.Diagnostics).IsEmpty();
        var code = result.GeneratedTrees.Single().ToString();
        await Assert.That(code).Contains("RowsAsync(global::System.Collections.Generic.IReadOnlyList<(int Id, global::Models.Row? Item)> model)");
        await Assert.That(code).Contains("SummaryAsync((string Text, int Count) model)");
        await Assert.That(code).Contains("NameAsync(string? model)");
    }

    [Test]
    [Arguments("@model List<Missing>")]
    [Arguments("@model Models.Catalog[]")]
    [Arguments("@model List<Models.Catalog>")]
    [Arguments("@model Dictionary<int, (string Text, Missing[] Rows)>")]
    [Arguments("@model Span<int>")]
    [Arguments("@model")]
    public async Task Generate_InvalidModel_ReportsDiagnostic(string directive, CancellationToken cancellationToken)
    {
        // Act
        var result = Run([new RazorText("/Views/_Rows.cshtml", directive)], cancellationToken);

        // Assert
        await Assert.That(result.Diagnostics.Single().Id).IsEqualTo("ATP001");
    }
}
