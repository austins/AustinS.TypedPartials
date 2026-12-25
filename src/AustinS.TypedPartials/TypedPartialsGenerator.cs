using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Collections.Immutable;

namespace AustinS.TypedPartials;

/// <summary>Generates typed entry points for Razor partial views.</summary>
[Generator(LanguageNames.CSharp)]
public sealed class TypedPartialsGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor UnknownModel = new(
        "ATP001",
        "Unresolved partial model",
        "Cannot resolve model '{0}' in '{1}'",
        "TypedPartials",
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor Collision = new(
        "ATP002",
        "Conflicting partial names",
        "Partial paths '{0}' and '{1}' {2}",
        "TypedPartials",
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor UnsupportedLanguage = new(
        "ATP003",
        "Unsupported C# language version",
        "TypedPartials requires C# 14 or newer for extension properties",
        "TypedPartials",
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor InvalidInclude = new(
        "ATP004",
        "Invalid partial discovery setting",
        "Invalid value '{0}' for typedpartials.include in .editorconfig. Use true, false or unset. The filename convention applies.",
        "TypedPartials",
        DiagnosticSeverity.Warning,
        true);

    private static readonly DiagnosticDescriptor MissingPath = new(
        "ATP005",
        "Missing Razor virtual path",
        "Skipping '{0}' because its app-relative path is unknown. Supply a valid Razor TargetPath for the linked file.",
        "TypedPartials",
        DiagnosticSeverity.Warning,
        true);

    private static readonly SyntaxAnnotation ModelArgument = new();

    private static readonly SymbolDisplayFormat TypeFormat = SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private enum BindingError
    {
        None,
        Model,
        Inherits,
    }

    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var inputs = context.AdditionalTextsProvider
            .Where(file => file.Path.EndsWith(".cshtml", StringComparison.OrdinalIgnoreCase))
            .Combine(context.AnalyzerConfigOptionsProvider)
            .Select((input, _) =>
            {
                var path = RazorFile.GetPath(input.Left, input.Right, out var invalidInclude, out var missingPath);

                return (File: input.Left, Path: path, InvalidInclude: invalidInclude, MissingPath: missingPath);
            });

        context.RegisterSourceOutput(
            inputs.Where(input => input.MissingPath),
            (output, input) =>
            {
                var path = input.File.Path;
                output.ReportDiagnostic(Diagnostic.Create(MissingPath, Location.Create(path, default, default), path));
            });

        var invalidValues = inputs.Where(input => input.InvalidInclude is not null)
            .Select((input, _) => input.InvalidInclude!).Collect();

        context.RegisterSourceOutput(
            invalidValues,
            (output, values) =>
        {
            foreach (var value in values.Distinct(StringComparer.Ordinal))
            {
                output.ReportDiagnostic(Diagnostic.Create(InvalidInclude, Location.None, value));
            }
        });

        var parsed = inputs
            .Where(input => input.Path is not null)
            .Select((input, token) => RazorFile.Read(input.File, input.Path!, token))
            .Where(input => input.File is not null);

        // Source positions can change on markup edits without changing any helper.
        var files = parsed.Select((input, _) => input.File!);

        var imports = files.Where(file => file.IsImport).Collect()
            .Select((items, _) => items.ToLookup(file => file.Directory, StringComparer.Ordinal));

        var views = files.Where(file => !file.IsImport).Combine(imports)
            .Select((input, _) =>
            {
                var file = input.Left;
                var scope = file.GetModelScope(input.Right, out var model, out var inherits, out var origins);

                return (File: file, Origins: origins, Scope: scope, Model: model, Inherits: inherits);
            })
            .WithTrackingName("ModelScope");

        var probes = views.Collect().Combine(context.ParseOptionsProvider)
            .Select((input, token) => Prepare(input.Left, (CSharpParseOptions)input.Right, token))
            .WithTrackingName("Prepare");

        // Roslyn retains the last unequal value. Keep the IDE's bound symbols out of that snapshot.
        var compilation = context.CompilationProvider
            .Select((input, _) => input.Clone())
            .WithComparer(new ModelBindingComparer());

        var models = probes.Combine(compilation)
            .SelectMany((input, token) => Bind(input.Left, input.Right, token))
            .WithTrackingName("Bind");

        var errors = models.Where(m => m.Error != BindingError.None)
            .Collect().Select((failed, _) => failed
                .SelectMany(m => m.Probe.Origins.Select(origin => m.Error == BindingError.Model
                    ? (File: origin.Model, m.Error, Type: m.Probe.Model)
                    : (File: origin.Inherits, m.Error, Type: m.Probe.Inherits)))
                .ToLookup(error => error.File, error => (error.Error, error.Type)));

        context.RegisterSourceOutput(
            parsed.Combine(errors).Where(input => input.Right.Contains(input.Left.File!)),
            (output, input) =>
            {
                var file = input.Left;
                foreach (var (error, type) in input.Right[file.File!].Distinct())
                {
                    var location = error == BindingError.Model ? file.Model : file.Inherits;
                    output.ReportDiagnostic(Diagnostic.Create(UnknownModel, location, type, file.File!.Path));
                }
            });

        context.RegisterSourceOutput(
            context.ParseOptionsProvider,
            (output, options) =>
        {
            if (((CSharpParseOptions)options).LanguageVersion < LanguageVersion.CSharp14)
            {
                output.ReportDiagnostic(Diagnostic.Create(UnsupportedLanguage, Location.None));
            }
        });

        context.RegisterSourceOutput(models.Collect().WithTrackingName("Helpers"), Generate);
    }

    private static ImmutableArray<ProbeBatch> Prepare(
        ImmutableArray<(RazorFile File, (RazorFile Model, RazorFile Inherits) Origins, string? Scope, string? Model, string? Inherits)> views,
        CSharpParseOptions options,
        CancellationToken cancellationToken)
    {
        if (options.LanguageVersion < LanguageVersion.CSharp14)
        {
            return [];
        }

        // Views with identical scopes and model syntax only need to be bound once.
        var probes = views.OrderBy(view => view.File.Path, StringComparer.Ordinal)
            .GroupBy(view => (view.Scope, view.Model, view.Inherits))
            .Select((group, index) => new
            {
                group.Key.Scope,
                Probe = new ModelProbe(
                    index,
                    [.. group.Select(input => input.File)],
                    [.. group.Select(input => input.Origins)],
                    group.Key.Model,
                    group.Key.Inherits),
            });

        // Share the namespace, usings and semantic model without changing the order of generated helpers.
        return probes.GroupBy(p => p.Scope, p => p.Probe)
            .Select(group => PrepareBatch(group.Key, [.. group], options, cancellationToken))
            .ToImmutableArray();
    }

    private static ProbeBatch PrepareBatch(
        string? scope,
        ModelProbe[] probes,
        CSharpParseOptions options,
        CancellationToken cancellationToken)
    {
        if (scope is null)
        {
            return new ProbeBatch(null, probes);
        }

        var root = SyntaxFactory.ParseCompilationUnit(scope, options: options);
        if (root.Members.FirstOrDefault() is not FileScopedNamespaceDeclarationSyntax ns)
        {
            return new ProbeBatch(null, probes);
        }

        var fields = new MemberDeclarationSyntax[probes.Length];
        for (var i = 0; i < probes.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            fields[i] = CreateField(probes[i], options);
        }

        var declaration = SyntaxFactory.ClassDeclaration(FormattableString.Invariant($"__TypedPartialsProbe{probes[0].Index}"))
            .AddModifiers(SyntaxFactory.Token(SyntaxKind.FileKeyword))
            .AddMembers(fields);

        var tree = CSharpSyntaxTree.Create(
            root.ReplaceNode(ns, ns.AddMembers(declaration)),
            options,
            probes[0].Views[0].Path);

        var treeNamespace = (FileScopedNamespaceDeclarationSyntax)tree.GetCompilationUnitRoot(cancellationToken).Members[0];

        return new ProbeBatch((ClassDeclarationSyntax)treeNamespace.Members.Last(), probes);
    }

    private static FieldDeclarationSyntax CreateField(ModelProbe probe, CSharpParseOptions options)
    {
        // Parse types separately so an incomplete directive cannot consume the next declaration.
        var type = SyntaxFactory.ParseTypeName(probe.Inherits ?? probe.Model!, options: options);

        // Razor substitutes only the literal trailing <TModel>, not nested or multiple arguments.
        if (probe.Inherits?.EndsWith("<TModel>", StringComparison.Ordinal) == true &&
            type.GetLastToken().GetPreviousToken().Parent is IdentifierNameSyntax placeholder)
        {
            // Retain the substituted argument so binding can distinguish model failures from base failures.
            var model = SyntaxFactory.ParseTypeName(probe.Model ?? "dynamic", options: options)
                .WithAdditionalAnnotations(ModelArgument);

            type = type.ReplaceNode(placeholder, model);
        }

        var variable = SyntaxFactory.VariableDeclarator(FormattableString.Invariant($"Value{probe.Index}"));

        return SyntaxFactory.FieldDeclaration(SyntaxFactory.VariableDeclaration(type).AddVariables(variable));
    }

    private static (ModelProbe Probe, string? Type, BindingError Error)[] Bind(
        ImmutableArray<ProbeBatch> batches,
        Compilation compilation,
        CancellationToken cancellationToken)
    {
        var binding = compilation.AddSyntaxTrees(batches.Select(b => b.Declaration?.SyntaxTree).OfType<SyntaxTree>());
        var results = new (ModelProbe Probe, string? Type, BindingError Error)[batches.Sum(b => b.Probes.Length)];

        var razorPage = batches.Any(b => b.Probes.Any(p => p.Inherits is not null))
            ? binding.GetTypeByMetadataName("Microsoft.AspNetCore.Mvc.Razor.RazorPage`1")
            : null;

        foreach (var batch in batches)
        {
            var semantic = batch.Declaration is null ? null : binding.GetSemanticModel(batch.Declaration.SyntaxTree);
            for (var i = 0; i < batch.Probes.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var probe = batch.Probes[i];

                var field = batch.Declaration?.Members[i] as FieldDeclarationSyntax;

                var (resolved, type) = semantic is not null && field is not null
                    ? ResolveModel(field, semantic, probe.Inherits is not null, razorPage, cancellationToken)
                    : default;

                var error = BindingError.None;
                if (!resolved && probe.RequiresBinding)
                {
                    var invalidModel = probe.Inherits is null || (probe.Model is not null && field is not null &&
                        semantic is not null && HasInvalidArgument(field, semantic, cancellationToken));

                    error = invalidModel ? BindingError.Model : BindingError.Inherits;
                }
                else if (type == "dynamic" && probe.Model is null && field?.GetAnnotatedNodes(ModelArgument).Any() == true)
                {
                    // Only Razor's implicit TModel substitution makes a dynamic model optional.
                    type = null;
                }

                results[probe.Index] = (probe, type, error);
            }
        }

        return results;
    }

    private static bool HasInvalidArgument(FieldDeclarationSyntax field, SemanticModel semantic, CancellationToken token)
    {
        var argument = field.GetAnnotatedNodes(ModelArgument).OfType<TypeSyntax>().FirstOrDefault();

        return argument is not null && (argument.ContainsDiagnostics ||
            semantic.GetTypeInfo(argument, token).Type is not { } type || !IsResolved(type));
    }

    private static void Generate(
        SourceProductionContext context,
        ImmutableArray<(ModelProbe Probe, string? Type, BindingError Error)> models)
    {
        var folders = new List<Folder> { new("/", string.Empty) };

        // MVC's compiled view lookup ignores case, even on case-sensitive filesystems.
        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (probe, type, error) in models)
        {
            if (error != BindingError.None)
            {
                continue;
            }

            foreach (var file in probe.Views)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (paths.TryGetValue(file.Path, out var first) && first != file.Path)
                {
                    const string reason = "refer to the same view because MVC lookup is case-insensitive";
                    context.ReportDiagnostic(Diagnostic.Create(Collision, FileStart(file), first, file.Path, reason));
                    continue;
                }

                paths[file.Path] = file.Path;
                AddView(context, folders, file, type);
            }
        }

        foreach (var folder in folders)
        {
            foreach (var method in folder.Methods.Keys.ToArray())
            {
                var view = folder.Methods[method];
                var member = method;
                var child = FindConflict(member);
                if (child is null)
                {
                    member += "Async";
                    child = FindConflict(member);
                }

                if (child is not null)
                {
                    var reason = $"conflict on generated member '{member}'";
                    context.ReportDiagnostic(Diagnostic.Create(Collision, FileStart(view.File), view.File.Path, child.Path, reason));
                    folder.Methods.Remove(method);
                }

                Folder? FindConflict(string name)
                {
                    if (!folder.Children.TryGetValue(name, out var conflict) &&
                        view.Type is null && name.StartsWith("get_", StringComparison.Ordinal))
                    {
                        folder.Children.TryGetValue(name.Substring(4), out conflict);
                    }

                    return conflict;
                }
            }
        }

        context.AddSource("TypedPartials.g.cs", Folder.Render(folders));
    }

    private static (bool Resolved, string? Type) ResolveModel(
        FieldDeclarationSyntax field,
        SemanticModel semantic,
        bool isBase,
        INamedTypeSymbol? razorPage,
        CancellationToken token)
    {
        if (!field.ContainsDiagnostics &&
            semantic.GetDeclaredSymbol(field.Declaration.Variables[0], token) is IFieldSymbol symbol &&
            IsResolved(symbol.Type))
        {
            if (!isBase)
            {
                return (true, symbol.Type.ToDisplayString(TypeFormat));
            }

            for (var current = symbol.Type as INamedTypeSymbol; current is not null; current = current.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, razorPage))
                {
                    var model = current.TypeArguments[0];

                    return IsResolved(model) ? (true, model.ToDisplayString(TypeFormat)) : default;
                }

                // RazorPage<T> derives from RazorPage, which has no model argument.
                if (SymbolEqualityComparer.Default.Equals(current, razorPage?.BaseType))
                {
                    return (true, null);
                }
            }
        }

        return default;
    }

    // Requesting compilation diagnostics for every probe also binds unrelated code on each edit.
    private static bool IsResolved(ITypeSymbol type, bool isContainingType = false)
    {
        return type switch
        {
            IErrorTypeSymbol => false,
            IArrayTypeSymbol array => IsResolved(array.ElementType),
            INamedTypeSymbol named => (!named.IsStatic || isContainingType)
                && !named.IsRefLikeType && named.SpecialType != SpecialType.System_Void
                && named.TypeArguments.All(static argument => IsResolved(argument))
                && (named.ContainingType is null || IsResolved(named.ContainingType, isContainingType: true)),
            IDynamicTypeSymbol => true,
            _ => false,
        };
    }

    private static Location FileStart(RazorFile file)
    {
        return Location.Create(file.FilePath, default, default);
    }

    private static void AddView(SourceProductionContext context, List<Folder> folders, RazorFile file, string? type)
    {
        var path = file.Path;
        var folder = folders[0];
        var segments = path.TrimStart('/').Split('/');
        foreach (var segment in segments.Take(segments.Length - 1))
        {
            var name = RazorFile.Identifier(segment);
            var directory = folder.Path + segment + "/";
            if (!folder.Children.TryGetValue(name, out var child))
            {
                if (folder.Children.TryGetValue("get_" + name, out var sibling) ||
                    (name.StartsWith("get_", StringComparison.Ordinal) && folder.Children.TryGetValue(name.Substring(4), out sibling)))
                {
                    const string reason = "conflict on a generated property getter";
                    context.ReportDiagnostic(Diagnostic.Create(Collision, FileStart(file), sibling.Path, directory, reason));

                    return;
                }

                child = new Folder(directory, folder.Suffix + "_" + name);
                folder.Children.Add(name, child);
                folders.Add(child);
            }
            else if (child.Path != directory)
            {
                context.ReportDiagnostic(Diagnostic.Create(Collision, FileStart(file), child.Path, directory, $"generate the same folder '{name}'"));

                return;
            }

            folder = child;
        }

        var stem = Path.GetFileNameWithoutExtension(path);
        var method = RazorFile.Identifier(stem.StartsWith("_", StringComparison.Ordinal) ? stem.Substring(1) : stem);
        if (folder.Methods.TryGetValue(method, out var existing))
        {
            var first = existing.File.Path;
            var second = path;
            if (first == second)
            {
                first = $"{path} ({existing.File.FilePath})";
                second = $"{path} ({file.FilePath})";
            }

            context.ReportDiagnostic(Diagnostic.Create(Collision, FileStart(file), first, second, $"generate the same method '{method}'"));

            return;
        }

        folder.Methods.Add(method, new PartialView(file, type));
    }

    private sealed class ProbeBatch(ClassDeclarationSyntax? declaration, ModelProbe[] probes)
    {
        public ClassDeclarationSyntax? Declaration { get; } = declaration;

        public ModelProbe[] Probes { get; } = probes;
    }

    private sealed class ModelProbe(
        int index,
        RazorFile[] views,
        (RazorFile Model, RazorFile Inherits)[] origins,
        string? model,
        string? inherits)
    {
        public int Index { get; } = index;

        public bool RequiresBinding => Model is not null || Inherits is not null;

        public RazorFile[] Views { get; } = views;

        public (RazorFile Model, RazorFile Inherits)[] Origins { get; } = origins;

        public string? Model { get; } = model;

        public string? Inherits { get; } = inherits;
    }
}
