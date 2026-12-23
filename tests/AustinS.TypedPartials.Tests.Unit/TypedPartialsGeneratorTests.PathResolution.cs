using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AustinS.TypedPartials.Tests.Unit;

internal sealed partial class TypedPartialsGeneratorTests
{
    [Test]
    public async Task Generate_SdkPaths_HonorsLinkedEmptyAndExcludedInputs(CancellationToken cancellationToken)
    {
        // Arrange
        var root = Path.GetFullPath("Site");
        var target = Convert.ToBase64String(@"Views\Orders\Details\_Summary.cshtml"u8.ToArray());

        RazorText[] files =
        [
            new(Path.GetFullPath("Linked.cshtml"), "@model string"),
            new(Path.Combine(root, "Views", "Orders", "_Details.cshtml"), "@model Missing"),
            new(Path.Combine(root, "Pages", "_Local.cshtml"), "@model int"),
        ];

        var options = new FileOptions(
            root,
            file => Path.GetFileName(file.Path) switch
        {
            "_Details.cshtml" => new Option("typedpartials.include", "false"),
            "Linked.cshtml" => new Option("build_metadata.AdditionalFiles.TargetPath", target),
            _ => new Option("build_metadata.AdditionalFiles.TargetPath", string.Empty),
        });

        var driver = CSharpGeneratorDriver.Create([_sut.AsSourceGenerator()], files, optionsProvider: options);

        // Act
        var result = driver.RunGenerators(CreateCompilation(cancellationToken), cancellationToken).GetRunResult();

        // Assert
        await Assert.That(result.Diagnostics).IsEmpty();
        var code = result.GeneratedTrees.Single().ToString();
        await Assert.That(code).Contains("/Views/Orders/Details/_Summary.cshtml");
        await Assert.That(code).Contains("/Pages/_Local.cshtml");
        await Assert.That(code).DoesNotContain("Details.cshtml");
    }

    [Test]
    public async Task Generate_ParentSegments_PreservesRazorTargetsButRejectsDiskFallback(CancellationToken cancellationToken)
    {
        // Arrange
        var root = Path.GetFullPath("Site");
        var fallback = Path.Combine(root, "Views", "..", "_Fallback.cshtml");

        RazorText[] files =
        [
            new(Path.GetFullPath("Row.cshtml"), "@model string"),
            new(Path.GetFullPath("Other.cshtml"), "Other"),
            new(fallback, "Fallback"),
        ];

        var options = new FileOptions(
            root,
            file => new Option(
                "build_metadata.AdditionalFiles.TargetPath",
                Path.GetFileName(file.Path) switch
                {
                    "Row.cshtml" => Convert.ToBase64String("Views/../Shared/_Row.cshtml"u8.ToArray()),
                    "Other.cshtml" => Convert.ToBase64String(@"..\Outside\_Other.cshtml"u8.ToArray()),
                    _ => string.Empty,
                }));

        var driver = CSharpGeneratorDriver.Create([_sut.AsSourceGenerator()], files, optionsProvider: options);

        // Act
        var result = driver.RunGenerators(CreateCompilation(cancellationToken), cancellationToken).GetRunResult();

        // Assert
        var warning = result.Diagnostics.Single();
        await Assert.That(warning.Id).IsEqualTo("ATP005");
        await Assert.That(warning.Location.GetLineSpan().Path).IsEqualTo(fallback);
        var code = result.GeneratedTrees.Single().ToString();
        await Assert.That(code).Contains("PartialAsync(\"/Views/../Shared/_Row.cshtml\",");
        await Assert.That(code).Contains("PartialAsync(\"/../Outside/_Other.cshtml\")");
        await Assert.That(code).DoesNotContain("_Fallback.cshtml");
    }

    [Test]
    public async Task Generate_ProjectRootCasing_FollowsPlatformPathComparison(CancellationToken cancellationToken)
    {
        // Arrange
        var root = Path.GetFullPath("Site");
        var path = Path.GetFullPath("site/Views/_Row.cshtml");
        var options = new FileOptions(root, _ => new Option("build_metadata.AdditionalFiles.TargetPath", string.Empty));

        var driver = CSharpGeneratorDriver.Create(
            [_sut.AsSourceGenerator()],
            [new RazorText(path, "Row")],
            optionsProvider: options);

        // Act
        var result = driver.RunGenerators(CreateCompilation(cancellationToken), cancellationToken).GetRunResult();

        // Assert
        var code = result.GeneratedTrees.Single().ToString();
        if (Path.GetRelativePath(root, path) == Path.Combine("Views", "_Row.cshtml"))
        {
            await Assert.That(result.Diagnostics).IsEmpty();
            await Assert.That(code).Contains("PartialAsync(\"/Views/_Row.cshtml\")");
        }
        else
        {
            await Assert.That(result.Diagnostics.Single().Id).IsEqualTo("ATP005");
            await Assert.That(code).DoesNotContain("_Row.cshtml");
        }
    }

    [Test]
    public async Task Generate_UnusableTargetPaths_FallsBackOnlyWithinTheProject(CancellationToken cancellationToken)
    {
        // Arrange
        var root = Path.GetFullPath("Site");
        var external = Path.GetFullPath("SiteOther/_External.cshtml");
        var broken = Path.GetFullPath("Linked/_Broken.cshtml");

        RazorText[] files =
        [
            new(Path.Combine(root, "Views", "_Local.cshtml"), "@model string"),
            new(Path.Combine(root, "Views", "_Other.cshtml"), "Other"),
            new(external, "@model Missing"),
            new(broken, "@model Missing"),
        ];

        var options = new FileOptions(
            root,
            file => new Option(
                "build_metadata.AdditionalFiles.TargetPath",
                file.Path == external || file.Path.EndsWith("_Other.cshtml", StringComparison.Ordinal) ? string.Empty : "bad!"));

        var driver = CSharpGeneratorDriver.Create([_sut.AsSourceGenerator()], files, optionsProvider: options);

        // Act
        var result = driver.RunGenerators(CreateCompilation(cancellationToken), cancellationToken).GetRunResult();

        // Assert
        await Assert.That(result.Diagnostics.Select(d => d.Id)).IsEquivalentTo(["ATP005", "ATP005"]);
        await Assert.That(result.Diagnostics.Select(d => d.Location.GetLineSpan().Path)).IsEquivalentTo([external, broken]);
        var code = result.GeneratedTrees.Single().ToString();
        await Assert.That(code).Contains("\"/Views/_Local.cshtml\"");
        await Assert.That(code).Contains("\"/Views/_Other.cshtml\"");
        await Assert.That(code).DoesNotContain("_External.cshtml");
        await Assert.That(code).DoesNotContain("_Broken.cshtml");
    }

    [Test]
    public async Task Generate_DuplicateTargets_DistinguishesPhysicalFiles(CancellationToken cancellationToken)
    {
        // Arrange
        var first = new RazorText("/One/_First.cshtml", "@model string");
        var second = new RazorText("/Two/_Second.cshtml", "@model int");
        var target = Convert.ToBase64String("Views/_Shared.cshtml"u8.ToArray());
        var options = new FileOptions("/Site", _ => new Option("build_metadata.AdditionalFiles.TargetPath", target));
        var compilation = CreateCompilation(cancellationToken);
        var driver = CSharpGeneratorDriver.Create([_sut.AsSourceGenerator()], [first, second], optionsProvider: options);

        // Act
        var collision = driver.RunGenerators(compilation, cancellationToken).GetRunResult().Diagnostics.Single();

        var updated = driver.ReplaceAdditionalText(first, new RazorText(first.Path, "@model Missing"))
            .RunGenerators(compilation, cancellationToken).GetRunResult();

        // Assert
        await Assert.That(collision.Id).IsEqualTo("ATP002");
        var message = collision.GetMessage(System.Globalization.CultureInfo.InvariantCulture);
        await Assert.That(message).Contains(first.Path);
        await Assert.That(message).Contains(second.Path);
        await Assert.That(message).Contains("/Views/_Shared.cshtml");
        var error = updated.Diagnostics.Single();
        await Assert.That(error.Id).IsEqualTo("ATP001");
        await Assert.That(error.Location.GetLineSpan().Path).IsEqualTo(first.Path);
        await Assert.That(updated.GeneratedTrees.Single().ToString()).Contains("SharedAsync(int model)");
    }
}
