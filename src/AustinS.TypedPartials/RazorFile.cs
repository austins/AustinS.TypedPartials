using Microsoft.AspNetCore.Razor.Language;
using Microsoft.AspNetCore.Razor.Language.Intermediate;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using System.Runtime.InteropServices;
using System.Text;

namespace AustinS.TypedPartials;

internal sealed class RazorFile : IEquatable<RazorFile>
{
    private static readonly StringComparison ProjectPathComparison =
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    private static readonly string[] DefaultImports =
    [
        "System",
        "System.Collections.Generic",
        "System.Linq",
        "System.Threading.Tasks",
        "Microsoft.AspNetCore.Mvc",
        "Microsoft.AspNetCore.Mvc.Rendering",
        "Microsoft.AspNetCore.Mvc.ViewFeatures",
    ];

    private static readonly RazorProjectEngine Engine = RazorProjectEngine.Create(
        RazorConfiguration.Default,
        RazorProjectFileSystem.Create("/"),
        builder =>
        {
            builder.AddDirective(
                DirectiveDescriptor.CreateDirective(
                    "model",
                    DirectiveKind.SingleLine,
                    d => d.AddTypeToken("Model", "Model type")));

            builder.AddDirective(DirectiveDescriptor.CreateDirective("page", DirectiveKind.SingleLine));

            // Stop before Razor removes directives and emits an unused C# document.
            builder.Phases.Remove(builder.Phases.OfType<IRazorOptimizationPhase>().Single());
            builder.Phases.Remove(builder.Phases.OfType<IRazorCSharpLoweringPhase>().Single());
        });

    private readonly List<string> _usings = [];
    private string? _namespace;
    private string? _model;
    private string? _inherits;

    private RazorFile(string path, string filePath)
    {
        Path = path;
        FilePath = filePath;
        Directory = path.Substring(0, path.LastIndexOf('/') + 1);
    }

    public string Path { get; }

    public string FilePath { get; }

    public string Directory { get; }

    public bool IsImport => Path.EndsWith("/_ViewImports.cshtml", StringComparison.OrdinalIgnoreCase);

    /// <summary>Resolves the virtual path and applies the partial discovery rules to a Razor file.</summary>
    /// <param name="file">The Razor file supplied to the generator.</param>
    /// <param name="options">The file metadata and project settings used to resolve the path and inclusion.</param>
    /// <param name="invalidInclude">
    /// The unrecognized <c>typedpartials.include</c> value, if one was encountered; otherwise,
    /// <see langword="null" />.
    /// </param>
    /// <param name="missingPath">Whether an eligible file had no usable app-relative path.</param>
    /// <returns>The normalized virtual path of an included file or import; otherwise, <see langword="null" />.</returns>
    public static string? GetPath(
        AdditionalText file,
        AnalyzerConfigOptionsProvider options,
        out string? invalidInclude,
        out bool missingPath)
    {
        var metadata = options.GetOptions(file);
        var path = ResolvePath(file.Path, metadata, options.GlobalOptions);
        var name = System.IO.Path.GetFileName(path ?? file.Path.Replace('\\', '/'));
        invalidInclude = null;
        missingPath = false;
        if (name.Equals("_ViewStart.cshtml", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // Imports still supply model types to included views even when a folder is excluded.
        var isImport = name.Equals("_ViewImports.cshtml", StringComparison.OrdinalIgnoreCase);
        var include = isImport || name.StartsWith("_", StringComparison.Ordinal);
        if (!isImport && metadata.TryGetValue("typedpartials.include", out var value)
            && !string.Equals(value, "unset", StringComparison.OrdinalIgnoreCase))
        {
            if (bool.TryParse(value, out var setting))
            {
                include = setting;
            }
            else
            {
                invalidInclude = value;
            }
        }

        missingPath = include && path is null;

        return include ? path : null;
    }

    /// <summary>Reads the Razor directives used to resolve a partial view's model.</summary>
    /// <param name="file">The source file to read.</param>
    /// <param name="path">The normalized virtual path of the file.</param>
    /// <param name="cancellationToken">The token used to cancel reading and parsing.</param>
    /// <returns>
    /// The parsed file and the locations of its <c>@model</c> and <c>@inherits</c> directives, when present.
    /// All elements are <see langword="null" /> if the source is unavailable or is recognized as a page or layout.
    /// </returns>
    public static (RazorFile? File, Location? Model, Location? Inherits) Read(
        AdditionalText file,
        string path,
        CancellationToken cancellationToken)
    {
        if (file.GetText(cancellationToken) is not { } text)
        {
            return default;
        }

        var document = Engine.Process(RazorSourceDocument.Create(text.ToString(), path), FileKinds.Legacy, [], []);
        var result = new RazorFile(path, file.Path);
        Location? model = null;
        Location? inherits = null;
        foreach (var node in Descendants(document.GetDocumentIntermediateNode()))
        {
            switch (node)
            {
                case DirectiveIntermediateNode { DirectiveName: "page" }:
                case MalformedDirectiveIntermediateNode { DirectiveName: "page" }:
                case IntermediateToken { IsCSharp: true } token
                    when HasLayoutBodyCall(token.Content, cancellationToken):
                    return default;
                case UsingDirectiveIntermediateNode import:
                    result._usings.Add(import.Content);
                    break;
                case DirectiveIntermediateNode { DirectiveName: "namespace" } ns:
                    result._namespace = ns.Tokens.FirstOrDefault()?.Content;
                    break;
                case DirectiveIntermediateNode { DirectiveName: "model" } directive:
                    var type = directive.Tokens.FirstOrDefault();
                    result._model = type?.Content ?? string.Empty;
                    model = GetLocation(type?.Source ?? node.Source);
                    break;
                case MalformedDirectiveIntermediateNode { DirectiveName: "model" }:
                    result._model = string.Empty;
                    model = GetLocation(node.Source);
                    break;
                case DirectiveIntermediateNode { DirectiveName: "inherits" } directive:
                    var baseType = directive.Tokens.FirstOrDefault();
                    result._inherits = baseType?.Content;
                    inherits = GetLocation(baseType?.Source ?? node.Source);
                    break;
            }
        }

        return (result, model, inherits);

        Location GetLocation(SourceSpan? source)
        {
            var span = source is { } s ? new TextSpan(s.AbsoluteIndex, s.Length) : default;

            return Location.Create(file.Path, span, text.Lines.GetLinePositionSpan(span));
        }
    }

    /// <summary>Converts a path segment to a C# identifier name without escaping reserved keywords.</summary>
    /// <param name="segment">The path segment to convert.</param>
    /// <returns>The identifier name, with invalid characters replaced by underscores.</returns>
    public static string Identifier(string segment)
    {
        if (SyntaxFacts.IsValidIdentifier(segment))
        {
            return segment;
        }

        var name = new StringBuilder();
        if (segment.Length == 0
            || (!SyntaxFacts.IsIdentifierStartCharacter(segment[0])
                && SyntaxFacts.IsIdentifierPartCharacter(segment[0])))
        {
            name.Append('_');
        }

        foreach (var character in segment)
        {
            name.Append(SyntaxFacts.IsIdentifierPartCharacter(character) ? character : '_');
        }

        return name.ToString();
    }

    /// <inheritdoc />
    public bool Equals(RazorFile? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return other is not null
               && Path == other.Path
               && FilePath == other.FilePath
               && _model == other._model
               && _inherits == other._inherits
               && _namespace == other._namespace
               && _usings.SequenceEqual(other._usings);
    }

    /// <inheritdoc />
    public override bool Equals(object? obj)
    {
        return Equals(obj as RazorFile);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return StringComparer.Ordinal.GetHashCode(Path);
    }

    /// <summary>Combines the view and its ancestor imports into a C# scope for binding its model type.</summary>
    /// <param name="imports">The parsed <c>_ViewImports.cshtml</c> files, grouped by directory.</param>
    /// <param name="model">The effective <c>@model</c> type text, or <see langword="null" /> if none was declared.</param>
    /// <param name="inherits">The effective <c>@inherits</c> type text, or <see langword="null" /> if none was parsed.</param>
    /// <param name="origins">Files supplying the model and base directives, defaulting to the view.</param>
    /// <returns>
    /// The C# namespace and using directives for model binding, or <see langword="null" /> if neither directive
    /// applies.
    /// </returns>
    public string? GetModelScope(
        ILookup<string, RazorFile> imports,
        out string? model,
        out string? inherits,
        out (RazorFile Model, RazorFile Inherits) origins)
    {
        model = _model;
        inherits = _inherits;
        origins = (this, this);
        var scope = _namespace;
        var usings = new List<string>();
        foreach (var import in AncestorImports(imports))
        {
            usings.AddRange(import._usings);
            if (model is null && import._model is not null)
            {
                model = import._model;
                origins.Model = import;
            }

            if (inherits is null && import._inherits is not null)
            {
                inherits = import._inherits;
                origins.Inherits = import;
            }

            if (scope is null && import._namespace is not null)
            {
                var segments = Directory
                    .Substring(import.Directory.Length)
                    .Split(['/'], StringSplitOptions.RemoveEmptyEntries);

                scope = segments.Length == 0
                    ? import._namespace
                    : import._namespace + "." + string.Join(".", segments.Select(Identifier));
            }
        }

        if (model is null && inherits is null)
        {
            return null;
        }

        usings.AddRange(_usings);

        var code = new StringBuilder("#nullable enable\nnamespace ")
            .Append(scope ?? "AspNetCoreGeneratedDocument")
            .AppendLine(";");

        foreach (var name in DefaultImports.Except(usings, StringComparer.Ordinal))
        {
            code.Append("using global::").Append(name).AppendLine(";");
        }

        foreach (var name in usings.Distinct(StringComparer.Ordinal))
        {
            code.Append("using ").Append(name).AppendLine(";");
        }

        return code.ToString();
    }

    private static string? ResolvePath(string filePath, AnalyzerConfigOptions metadata, AnalyzerConfigOptions globals)
    {
        if (metadata.TryGetValue("build_metadata.AdditionalFiles.TargetPath", out var encoded)
            && !string.IsNullOrWhiteSpace(encoded))
        {
            try
            {
                // Razor compiles linked views under the exact decoded path, including literal ".." segments.
                var target = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));

                return "/" + target.Replace('\\', '/').TrimStart('/');
            }
            catch (FormatException)
            {
                // Invalid metadata can still be recovered for files under the project root.
            }
        }

        var path = filePath.Replace('\\', '/');
        if (globals.TryGetValue("build_property.MSBuildProjectDirectory", out var root) && !string.IsNullOrWhiteSpace(root))
        {
            var prefix = root.Replace('\\', '/').TrimEnd('/') + "/";
            if (path.StartsWith(prefix, ProjectPathComparison))
            {
                path = path.Substring(prefix.Length);
            }
            else if (System.IO.Path.IsPathRooted(path) || (path.Length >= 3 && path[1] == ':' && path[2] == '/'))
            {
                return null;
            }
        }

        path = "/" + path.TrimStart('/');

        // A disk path containing ".." doesn't establish a reliable project-relative view name.
        return path.Contains("/../") ? null : path;
    }

    private static IEnumerable<IntermediateNode> Descendants(IntermediateNode node)
    {
        foreach (var child in node.Children)
        {
            yield return child;
            foreach (var nested in Descendants(child))
            {
                yield return nested;
            }
        }
    }

    private static bool HasLayoutBodyCall(string code, CancellationToken cancellationToken)
    {
        return (code.Contains("RenderBody") || code.Contains("IgnoreBody"))
               && CSharpSyntaxTree
                   .ParseText(code, cancellationToken: cancellationToken)
                   .GetRoot(cancellationToken)
                   .DescendantNodes()
                   .OfType<InvocationExpressionSyntax>()
                   .Any(IsLayoutBodyCall);

        static bool IsLayoutBodyCall(InvocationExpressionSyntax call)
        {
            if (call.ArgumentList.Arguments.Count != 0)
            {
                return false;
            }

            var name = call.Expression switch
            {
                IdentifierNameSyntax identifier => identifier,
                MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax or BaseExpressionSyntax } member => member.Name,
                _ => null,
            };

            return name?.Identifier.ValueText is "RenderBody" or "IgnoreBody";
        }
    }

    private IEnumerable<RazorFile> AncestorImports(ILookup<string, RazorFile> imports)
    {
        var directory = Directory;
        while (true)
        {
            foreach (var import in imports[directory])
            {
                yield return import;
            }

            if (directory == "/")
            {
                yield break;
            }

            directory = directory.Substring(0, directory.LastIndexOf('/', directory.Length - 2) + 1);
        }
    }
}
