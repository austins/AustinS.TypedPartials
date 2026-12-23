using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AustinS.TypedPartials.Tests.Unit;

internal sealed partial class TypedPartialsGeneratorTests
{
    [Test]
    public async Task Generate_DefaultDiscovery_RequiresLeadingUnderscoreInAnyFolder(CancellationToken cancellationToken)
    {
        // Arrange
        RazorText[] files =
        [
            new("/Views/Orders/Details.cshtml", "@model Missing"),
            new("/Views/Orders/_Details.cshtml", "@model string"),
            new("/Views/Shared/Error.cshtml", "Error"),
            new("/Views/Shared/Components/Cart/Default.cshtml", "Cart"),
            new("/Pages/Books/Book.cshtml", "Book"),
            new("/Pages/Books/_Summary.cshtml", "Summary"),
            new("/Pages/Shared/_Layout.cshtml", "@RenderBody()"),
            new("/Views/Shared/Layouts/_Print.cshtml", "@{ IgnoreBody(); }"),
        ];

        // Act
        var result = Run(files, cancellationToken);

        // Assert
        await Assert.That(result.Diagnostics).IsEmpty();
        var code = result.GeneratedTrees.Single().ToString();
        await Assert.That(code).Contains("/Views/Orders/_Details.cshtml");
        await Assert.That(code).Contains("/Pages/Books/_Summary.cshtml");
        await Assert.That(code).DoesNotContain("Error.cshtml");
        await Assert.That(code).DoesNotContain("Default.cshtml");
        await Assert.That(code).DoesNotContain("Book.cshtml");
        await Assert.That(code).DoesNotContain("_Layout.cshtml");
        await Assert.That(code).DoesNotContain("_Print.cshtml");
    }

    [Test]
    public async Task Generate_FolderOverrides_PreservesImportsForIncludedDescendants(CancellationToken cancellationToken)
    {
        // Arrange
        RazorText[] files =
        [
            new("/Views/_ViewImports.cshtml", "@using Models"),
            new("/Views/_Internal.cshtml", "@model Missing"),
            new("/Views/Orders/Summary.cshtml", "@model Row"),
            new("/Views/Orders/Layouts/Print.cshtml", "@{ this.IgnoreBody(); }"),
            new("/Views/Orders/Shared/_Row.cshtml", "@model Row"),
            new("/Views/Orders/Shared/Error.cshtml", "Error"),
        ];

        var options = new FileOptions(
            string.Empty,
            file => new Option(
            "typedpartials.include",
            file.Path switch
        {
            var path when path.StartsWith("/Views/Orders/Shared/", StringComparison.Ordinal) => "unset",
            var path when path.StartsWith("/Views/Orders/", StringComparison.Ordinal) => "True",
            _ => "False",
        }));

        var driver = CSharpGeneratorDriver.Create([_sut.AsSourceGenerator()], files, optionsProvider: options);

        // Act
        var result = driver.RunGenerators(CreateCompilation(cancellationToken), cancellationToken).GetRunResult();

        // Assert
        await Assert.That(result.Diagnostics).IsEmpty();
        var code = result.GeneratedTrees.Single().ToString();
        await Assert.That(code).Contains("SummaryAsync(global::Models.Row model)");
        await Assert.That(code).Contains("RowAsync(global::Models.Row model)");
        await Assert.That(code).DoesNotContain("Error.cshtml");
        await Assert.That(code).DoesNotContain("_Internal.cshtml");
        await Assert.That(code).DoesNotContain("Print.cshtml");
    }

    [Test]
    public async Task Generate_InvalidInclude_WarnsOncePerValueAndUsesFilenameConvention(CancellationToken cancellationToken)
    {
        // Arrange
        RazorText[] files =
        [
            new("/Views/_Summary.cshtml", "Summary"),
            new("/Views/Details.cshtml", "Details"),
            new("/Views/Index.cshtml", "Index"),
            new("/Views/_ViewImports.cshtml", "@using Models"),
            new("/Views/_ViewStart.cshtml", string.Empty),
        ];

        var options = new FileOptions(
            string.Empty,
            file => new Option(
            "typedpartials.include",
            Path.GetFileName(file.Path) switch
        {
            "Index.cshtml" => "yes",
            "_ViewImports.cshtml" or "_ViewStart.cshtml" => "ignored",
            _ => "ture",
        }));

        var driver = CSharpGeneratorDriver.Create([_sut.AsSourceGenerator()], files, optionsProvider: options);

        // Act
        var result = driver.RunGenerators(CreateCompilation(cancellationToken), cancellationToken).GetRunResult();

        // Assert
        var warnings = result.Diagnostics.Where(d => d is { Id: "ATP004", Severity: DiagnosticSeverity.Warning }).ToArray();
        await Assert.That(warnings.Length).IsEqualTo(2);
        var messages = string.Join("\n", warnings.Select(d => d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)));
        await Assert.That(messages).Contains("'ture'");
        await Assert.That(messages).Contains("'yes'");
        await Assert.That(messages).Contains("true, false or unset");
        var code = result.GeneratedTrees.Single().ToString();
        await Assert.That(code).Contains("_Summary.cshtml");
        await Assert.That(code).DoesNotContain("Details.cshtml");
        await Assert.That(code).DoesNotContain("Index.cshtml");
    }

    [Test]
    public async Task Generate_IncludeAll_StillSkipsPagesInfrastructureAndLayouts(CancellationToken cancellationToken)
    {
        // Arrange
        RazorText[] files =
        [
            new("/Pages/Home.cshtml", "@page \"{id:int}\"\n@model HomePage"),
            new("/Pages/_ViewImports.cshtml", "@using Models"),
            new("/Pages/_ViewStart.cshtml", "@{ Layout = \"Shell\"; }"),
            new("/Pages/Shared/BaseShell.cshtml", "@(base.RenderBody())"),
            new("/Views/Orders/BasePrint.cshtml", "@{ base.IgnoreBody(); }"),
            new("/Pages/Shared/Shell.cshtml", "<main>@RenderBody()</main>"),
            new("/Pages/Shared/OtherShell.cshtml", "@{ var body = this.RenderBody(); }\n@body"),
            new("/Views/Orders/Print.cshtml", "@{ IgnoreBody(); }"),
            new("/Areas/Admin/Pages/Frame.cshtml", "@{ this.IgnoreBody(); }"),
            new("/Views/Orders/Details.cshtml", "@model dynamic\n@{ Model.IgnoreBody(); }\n@* IgnoreBody() *@"),
            new("/Pages/Shared/Example.cshtml", "@{ var example = \"RenderBody()\"; }\n@example"),
            new("/Pages/Shared/Sub/Alert.cshtml", "@* @page *@\n@model Row"),
            new("/Pages/Shared/Sub_Alert.cshtml", "Documentation: RenderBody()"),
            new("/Areas/Admin/Views/Shared/_Status.cshtml", "Ready"),
            new("/Areas/Admin/Pages/Shared/_Status.cshtml", "Done"),
        ];

        // Act
        var result = Run(files, cancellationToken, includeAll: true);

        // Assert
        await Assert.That(result.Diagnostics).IsEmpty();
        var code = result.GeneratedTrees.Single().ToString();
        await Assert.That(code).DoesNotContain("Home.cshtml");
        await Assert.That(code).DoesNotContain("_ViewImports.cshtml");
        await Assert.That(code).DoesNotContain("_ViewStart.cshtml");
        await Assert.That(code).DoesNotContain("Shell.cshtml");
        await Assert.That(code).DoesNotContain("Print.cshtml");
        await Assert.That(code).DoesNotContain("Frame.cshtml");
        await Assert.That(code).Contains("DetailsAsync(dynamic model)");
        await Assert.That(code).Contains("ExampleAsync()");
        await Assert.That(code).Contains("AlertAsync(global::Models.Row model)");
        await Assert.That(code).Contains("Sub_AlertAsync()");
        await Assert.That(code).Contains("/Areas/Admin/Views/Shared/_Status.cshtml");
        await Assert.That(code).Contains("/Areas/Admin/Pages/Shared/_Status.cshtml");
    }
}
