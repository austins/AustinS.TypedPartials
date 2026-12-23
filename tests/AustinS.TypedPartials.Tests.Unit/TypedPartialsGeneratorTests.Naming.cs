using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AustinS.TypedPartials.Tests.Unit;

internal sealed partial class TypedPartialsGeneratorTests
{
    [Test]
    public async Task Generate_SpecialCharactersInPaths_DocumentsOriginalFoldersAndViews(CancellationToken cancellationToken)
    {
        // Act
        var result = Run([new RazorText("/Pages/A&B/_Order-Details.cshtml", "@model string")], cancellationToken);

        // Assert
        var tree = result.GeneratedTrees.Single();
        var compilation = CreateCompilation(cancellationToken).AddSyntaxTrees(tree);
        var model = compilation.GetSemanticModel(tree);
        var root = await tree.GetRootAsync(cancellationToken);

        var members = root.DescendantNodes().OfType<MemberDeclarationSyntax>()
            .Where(member => member is MethodDeclarationSyntax or PropertyDeclarationSyntax { Identifier.ValueText: "A_B" });

        var paths = members.Select(member => model.GetDeclaredSymbol(member, cancellationToken)!
            .GetDocumentationCommentXml(cancellationToken: cancellationToken)!);

        await Assert.That(paths.Select(xml => System.Xml.Linq.XElement.Parse(xml).Descendants("c").Single().Value))
            .IsEquivalentTo([
                "/Pages/A&B/", "/Pages/A&B/", "/Pages/A&B/",
                "/Pages/A&B/_Order-Details.cshtml", "/Pages/A&B/_Order-Details.cshtml", "/Pages/A&B/_Order-Details.cshtml",
            ]);
    }

    [Test]
    public async Task Generate_KeywordNames_EscapesOnlyReservedIdentifiers(CancellationToken cancellationToken)
    {
        // Arrange
        RazorText[] files =
        [
            new("/Pages/event/_class.cshtml", "@model string"),
            new("/Pages/_Alert.cshtml", "@model string"),
        ];

        // Act
        var result = Run(files, cancellationToken);

        // Assert
        await Assert.That(result.Diagnostics).IsEmpty();
        var code = result.GeneratedTrees.Single().ToString();
        await Assert.That(code).Contains(" Pages =>");
        await Assert.That(code).Contains(" @event =>");
        await Assert.That(code).Contains(" @class(string model)");
        await Assert.That(code).Contains(" classAsync(string model)");
        await Assert.That(code).Contains(" Alert(string model)");
        await Assert.That(code).Contains(" AlertAsync(string model)");
    }

    [Test]
    [Arguments("/Pages/_Alert.cshtml", "/Pages/_alert.cshtml")]
    [Arguments("/Pages/_Alert.cshtml", "/pages/_Alert.cshtml")]
    public async Task Generate_CaseOnlyPaths_ReportsBothAndEmitsOne(string first, string second, CancellationToken cancellationToken)
    {
        // Arrange
        RazorText[] files = [new(first, "@model string"), new(second, "@model int")];

        // Act
        var result = Run(files, cancellationToken);

        // Assert
        var error = result.Diagnostics.Single();
        await Assert.That(error.Id).IsEqualTo("ATP002");
        var message = error.GetMessage(System.Globalization.CultureInfo.InvariantCulture);
        await Assert.That(message).Contains(first);
        await Assert.That(message).Contains(second);
        await Assert.That(message).Contains("case-insensitive");
        var code = result.GeneratedTrees.Single().ToString();
        await Assert.That(code).Contains("AlertAsync(string model)");
        await Assert.That(code).DoesNotContain(second);
    }

    [Test]
    [Arguments("Orders", "get_Orders")]
    [Arguments("get_orders", "orders")]
    public async Task Generate_FolderGetterCollision_OmitsConflictingFolder(string first, string second, CancellationToken cancellationToken)
    {
        // Arrange
        var kept = $"/Pages/{first}/_A.cshtml";
        var rejected = $"/Pages/{second}/_B.cshtml";

        // Act
        var result = Run([new(kept, "First"), new(rejected, "Second")], cancellationToken);

        // Assert
        var error = result.Diagnostics.Single();
        await Assert.That(error.Id).IsEqualTo("ATP002");
        await Assert.That(error.Location.GetLineSpan().Path).IsEqualTo(rejected);
        var code = result.GeneratedTrees.Single().ToString();
        await Assert.That(code).Contains(kept);
        await Assert.That(code).DoesNotContain($"/Pages/{second}/");
    }

    [Test]
    [Arguments("get_Orders", "Orders")]
    [Arguments("get_Orders", "OrdersAsync")]
    [Arguments("get_OrdersAsync", "OrdersAsync")]
    [Arguments("get_class", "class")]
    public async Task Generate_ReservedGetter_ReportsMemberAndOmitsMethod(string method, string folder, CancellationToken cancellationToken)
    {
        // Arrange
        var path = $"/Pages/_{method}.cshtml";
        RazorText[] files = [new(path, "First"), new($"/Pages/{folder}/_Details.cshtml", "Second")];

        // Act
        var result = Run(files, cancellationToken);

        // Assert
        var error = result.Diagnostics.Single();
        await Assert.That(error.Id).IsEqualTo("ATP002");
        await Assert.That(error.Location.GetLineSpan().Path).IsEqualTo(path);
        await Assert.That(error.GetMessage(System.Globalization.CultureInfo.InvariantCulture)).Contains($"'get_{folder}'");
        await Assert.That(result.GeneratedTrees.Single().ToString()).DoesNotContain(path);
    }

    [Test]
    [Arguments("/Pages/Alert.cshtml", "/Pages/_Alert.cshtml")]
    [Arguments("/Pages/Alert.cshtml", "/Pages/Alert/Details.cshtml")]
    [Arguments("/Pages/Alert.cshtml", "/Pages/AlertAsync/Details.cshtml")]
    [Arguments("/Views/A-B/Header.cshtml", "/Views/A_B/Footer.cshtml")]
    public async Task Generate_ConflictingNames_ReportsDiagnostic(string first, string second, CancellationToken cancellationToken)
    {
        // Act
        var result = Run([new RazorText(first, "First"), new RazorText(second, "Second")], cancellationToken, includeAll: true);

        // Assert
        await Assert.That(result.Diagnostics.Single().Id).IsEqualTo("ATP002");
        await Assert.That(result.Diagnostics.Single().Location.GetLineSpan().Path).IsNotEmpty();
    }
}
