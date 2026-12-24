using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AustinS.TypedPartials.Tests.Integration;

internal sealed class CompilationTests
{
    private readonly TypedPartialsGenerator _sut = new();

    [Test]
    public async Task Compile_InheritedRazorPages_RequiresTheEffectiveModel(CancellationToken cancellationToken)
    {
        // Arrange
        RazorText[] files =
        [
            new("/Views/_ViewImports.cshtml", "@inherits CustomPage<TModel>"),
            new("/Views/_Card.cshtml", "@model int"),
            new("/Views/_Footer.cshtml", "Footer"),
            new("/Views/_Spaced.cshtml", "@inherits CustomPage<TModel>  \n@model int"),
            new("/Views/_Badge.cshtml", "@inherits global::Microsoft.AspNetCore.Mvc.Razor.RazorPage<string>"),
            new("/Shared/_Row.cshtml", "@inherits RowPage"),
            new("/Shared/_Plain.cshtml", "@inherits Microsoft.AspNetCore.Mvc.Razor.RazorPage"),
            new("/Pages/_ViewImports.cshtml", "@inherits PlainPage"),
            new("/Pages/_Banner.cshtml", "Banner"),
            new("/Shared/_Message.cshtml", "@inherits TModelWrapper"),
            new("/Shared/_Nested.cshtml", "@inherits CustomPage<TModel[]>"),
            new("/Shared/_Multiple.cshtml", "@inherits PairPage<int, TModel>"),
            new("/Shared/_Qualified.cshtml", "@inherits CustomPage<Models.TModel>"),
        ];

        const string source = """
            using AustinS.TypedPartials;
            using Microsoft.AspNetCore.Mvc.Razor;
            public abstract class CustomPage<T> : RazorPage<T>;
            public sealed class TModel;
            public abstract class PairPage<T, U> : RazorPage<U>;
            public abstract class RowPage : CustomPage<int>;
            public abstract class PlainPage : RazorPage;
            public abstract class TModelWrapper : RazorPage<dynamic>;
            namespace Models { public sealed class TModel; }
            public sealed class Home : Microsoft.AspNetCore.Mvc.Controller
            {
                public void Render()
                {
                    this.Partials.Views.Card(1);
                    this.Partials.Views.Footer();
                    this.Partials.Views.Spaced(1);
                    this.Partials.Views.Badge("text");
                    this.Partials.Shared.Row(42);
                    this.Partials.Shared.Plain();
                    this.Partials.Pages.Banner();
                    this.Partials.Shared.Message("text");
                    this.Partials.Shared.Nested(new TModel[0]);
                    this.Partials.Shared.Multiple(new TModel());
                    this.Partials.Shared.Qualified(new Models.TModel());
                    this.Partials.Views.Badge();
                    this.Partials.Shared.Row("wrong");
                    this.Partials.Shared.Nested(new object[0]);
                }
            }
            """;

        // Act
        var errors = Compile(files, source, cancellationToken);

        // Assert
        await Assert.That(errors.Select(d => d.Id)).IsEquivalentTo(["CS7036", "CS1503", "CS1503"]);
    }

    [Test]
    public async Task Compile_InheritedPlaceholder_ReportsEachFailingDirectiveAtItsSource(CancellationToken cancellationToken)
    {
        // Arrange
        RazorText[] files =
        [
            new("/Views/_ViewImports.cshtml", "@inherits CustomPage<TModel>"),
            new("/Views/_Card.cshtml", "\n@model Missing"),
            new("/Views/_List.cshtml", "@model List<Missing>"),
            new("/Views/Sub/_ViewImports.cshtml", "@model Unknown"),
            new("/Views/Sub/_A.cshtml", "A"),
            new("/Views/Sub/_B.cshtml", "B"),
            new("/Pages/_ViewImports.cshtml", "@inherits MissingPage<TModel>"),
            new("/Pages/_Title.cshtml", "@model string"),
            new("/Shared/_Nested.cshtml", "@model int\n@inherits CustomPage<TModel[]>"),
        ];

        const string source = "public abstract class CustomPage<T> : Microsoft.AspNetCore.Mvc.Razor.RazorPage<T>;";

        // Act
        var errors = Compile(files, source, cancellationToken);

        // Assert
        await Assert.That(errors.Select(d => d.Id)).IsEquivalentTo(["ATP001", "ATP001", "ATP001", "ATP001", "ATP001"]);
        var byPath = errors.ToDictionary(d => d.Location.GetLineSpan().Path, StringComparer.Ordinal);
        var card = byPath["/Views/_Card.cshtml"];
        await Assert.That(card.Location.GetLineSpan().StartLinePosition).IsEqualTo(new Microsoft.CodeAnalysis.Text.LinePosition(1, 7));
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var nested = byPath["/Shared/_Nested.cshtml"];
        await Assert.That(nested.GetMessage(culture)).Contains("'CustomPage<TModel[]>'");
        await Assert.That(nested.Location.GetLineSpan().StartLinePosition).IsEqualTo(new Microsoft.CodeAnalysis.Text.LinePosition(1, 10));
        await Assert.That(card.GetMessage(culture)).Contains("'Missing'");
        await Assert.That(byPath["/Views/_List.cshtml"].GetMessage(culture)).Contains("'List<Missing>'");
        await Assert.That(byPath["/Views/Sub/_ViewImports.cshtml"].GetMessage(culture)).Contains("'Unknown'");
        await Assert.That(byPath["/Pages/_ViewImports.cshtml"].GetMessage(culture)).Contains("'MissingPage<TModel>'");
    }

    [Test]
    public async Task Compile_ConflictingTypeAndFolderNames_UsesCorrectTypes(CancellationToken cancellationToken)
    {
        // Arrange
        RazorText[] files =
        [
            new("/Pages/_ViewImports.cshtml", "@namespace Shop"),
            new("/Pages/Version.One/_Card.cshtml", "@model Card"),
            new("/Pages/_When.cshtml", "@model DateTime"),
            new("/Pages/_Shadow.cshtml", "@namespace Shop\n@using System\n@model DateTime"),
            new("/Views/_PagePartials_Views.cshtml", "@model int"),
            new("/Views/_ToString.cshtml", "Text"),
            new("/Views/_GetType.cshtml", "Type"),
            new("/Views/_Equals.cshtml", "@model object"),
            new("/Views/GetHashCode/_Hash.cshtml", "@model int"),
            new("/Views/Finalize/_Label.cshtml", "Text"),
            new("/Views/MemberwiseClone/_Label.cshtml", "Text"),
            new("/Views/ReferenceEquals/_Label.cshtml", "Text"),
            new("/Pages/_MemberwiseClone.cshtml", "Text"),
            new("/Views/_get_A.cshtml", "@model int"),
            new("/views/_Other.cshtml", "Other"),
            new("/Views/_receiver.cshtml", "@model int"),
            new("/Views/A_B/_First.cshtml", "@model int"),
            new("/Views/A/B/_Second.cshtml", "@model string"),
        ];

        const string source = """
            using AustinS.TypedPartials;
            public sealed class PageModel;
            public sealed class Controller;
            namespace Shop.Version_One { public sealed class Card; }
            namespace Shop.Version.One { public sealed class Card; }
            namespace Shop.System { public sealed class DateTime; }
            public sealed class Home : Microsoft.AspNetCore.Mvc.RazorPages.PageModel
            {
                public void Render()
                {
                    this.Partials.Pages.Version_One.Card(new Shop.Version_One.Card());
                    this.Partials.Pages.When(System.DateTime.Today);
                    this.Partials.Pages.Shadow(new Shop.System.DateTime());
                    this.Partials.Views.ToString();
                    this.Partials.Views.GetType();
                    this.Partials.Views.Equals(new object());
                    this.Partials.Views.GetHashCode.Hash(123);
                    this.Partials.Views.PagePartials_Views(1);
                    this.Partials.Views.get_A(1);
                    this.Partials.views.Other();
                    this.Partials.Views.receiver(2);
                    this.Partials.Views.A_B.First(3);
                    this.Partials.Views.A.B.Second("second");
                }
            }
            """;

        // Act
        var errors = Compile(files, source, cancellationToken);

        // Assert
        await Assert.That(errors).IsEmpty();
    }

    [Test]
    public async Task Compile_InvalidCalls_RejectsWrongMissingAndExtraArguments(CancellationToken cancellationToken)
    {
        // Arrange
        RazorText[] files =
        [
            new("/Pages/_Card.cshtml", "@model (string Name, int Value)"),
            new("/Views/_Logo.cshtml", "Logo"),
        ];

        const string source = """
            using AustinS.TypedPartials;
            public sealed class Home : Microsoft.AspNetCore.Mvc.Controller
            {
                public void Render(Microsoft.AspNetCore.Mvc.Rendering.IHtmlHelper html)
                {
                    this.Partials.Pages.Card("wrong");
                    this.Partials.Pages.Card();
                    html.Partials.Views.LogoAsync(42);
                    html.Partials.Pages.MissingAsync();
                }
            }
            """;

        // Act
        var errors = Compile(files, source, cancellationToken);

        // Assert
        await Assert.That(errors.Select(d => d.Id)).IsEquivalentTo(["CS1503", "CS7036", "CS1501", "CS1061"]);
    }

    private Diagnostic[] Compile(RazorText[] files, string source, CancellationToken cancellationToken)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path).StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal)
                || Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal))
            .Select(path => MetadataReference.CreateFromFile(path));

        var compilation = CSharpCompilation.Create(
            "Consumer",
            [CSharpSyntaxTree.ParseText(source, cancellationToken: cancellationToken)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, generalDiagnosticOption: ReportDiagnostic.Error));

        var driver = CSharpGeneratorDriver.Create([_sut.AsSourceGenerator()], files);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var result, out var diagnostics, cancellationToken);

        return [.. diagnostics.Concat(result.GetDiagnostics(cancellationToken)).Where(d => d.Severity == DiagnosticSeverity.Error)];
    }
}
