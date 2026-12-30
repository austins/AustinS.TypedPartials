using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AustinS.TypedPartials;

/// <summary>
/// Compares compilations for Razor model binding, which depends on declarations, not method bodies.
/// This comparer is not suitable for generators that inspect executable code.
/// </summary>
internal sealed class ModelBindingComparer : IEqualityComparer<Compilation>
{
    private const int DirectiveSearchLimit = 256;

    /// <summary>Determines whether the generator can reuse model bindings across two compilations.</summary>
    /// <param name="x">The first compilation.</param>
    /// <param name="y">The second compilation.</param>
    /// <returns>
    /// <see langword="true"/> if the compilations are identical or their binding inputs match
    /// and Roslyn considers the declarations in each changed tree equivalent.
    /// </returns>
    public bool Equals(Compilation? x, Compilation? y)
    {
        if (ReferenceEquals(x, y))
        {
            return true;
        }

        if (x is not CSharpCompilation left || y is not CSharpCompilation right ||
            left.AssemblyName != right.AssemblyName || left.Options != right.Options ||
            left.ExternalReferences != right.ExternalReferences ||
            !ReferenceEquals(left.ScriptCompilationInfo, right.ScriptCompilationInfo))
        {
            return false;
        }

        var oldTrees = left.SyntaxTrees;
        var newTrees = right.SyntaxTrees;
        if (oldTrees.Length != newTrees.Length)
        {
            return false;
        }

        for (var i = 0; i < oldTrees.Length; i++)
        {
            var oldTree = oldTrees[i];
            var newTree = newTrees[i];
            if (oldTree == newTree)
            {
                continue;
            }

            if (oldTree.FilePath != newTree.FilePath || oldTree.Options != newTree.Options ||
                !CompatibleDirectives(oldTree.GetRoot(), newTree.GetRoot()) ||
                !oldTree.IsEquivalentTo(newTree, topLevel: true))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc/>
    public int GetHashCode(Compilation obj)
    {
        return obj.ExternalReferences.GetHashCode();
    }

    private static bool CompatibleDirectives(SyntaxNode left, SyntaxNode right)
    {
        if (!left.ContainsDirectives && !right.ContainsDirectives)
        {
            return true;
        }

        return TryGetNullableHeader(left, out var first) && TryGetNullableHeader(right, out var second) &&
            (first is null ? second is null : first.IsEquivalentTo(second));
    }

    private static bool TryGetNullableHeader(SyntaxNode root, out NullableDirectiveTriviaSyntax? header)
    {
        header = null;

        // Reverse directive searches can be quadratic in nested blocks. A forward search can
        // allocate a syntax node for every statement in a large block or switch section.
        // Switch to token lookups after the budget runs out so harmless directives can still reuse bindings.
        var remainingStatements = DirectiveSearchLimit;
        foreach (var node in root.DescendantNodes(static n => n.ContainsDirectives, descendIntoTrivia: true))
        {
            switch (node)
            {
                case BlockSyntax { ContainsDirectives: true } block:
                    remainingStatements -= block.Statements.Count;
                    break;
                case SwitchSectionSyntax { ContainsDirectives: true } section:
                    remainingStatements -= section.Statements.Count;
                    break;
                case NullableDirectiveTriviaSyntax { ContainsDiagnostics: false } nullable
                    when header is null && nullable.SpanStart < root.GetFirstToken(includeZeroWidth: true).SpanStart:
                    header = nullable;
                    break;
                case DirectiveTriviaSyntax directive when !IsNonBindingDirective(directive.Kind()):
                    return false;
            }

            if (remainingStatements < 0)
            {
                return CheckRemainingDirectives(root, node.FullSpan.Start);
            }
        }

        return true;
    }

    private static bool CheckRemainingDirectives(SyntaxNode root, int start)
    {
        if (!root.SyntaxTree.TryGetText(out var text))
        {
            return false;
        }

        // Search in chunks to avoid copying the entire file.
        var remaining = DirectiveSearchLimit;
        var buffer = new char[1024];
        while (start < text.Length)
        {
            var count = Math.Min(buffer.Length, text.Length - start);
            text.CopyTo(start, buffer, 0, count);
            var index = Array.IndexOf(buffer, '#', 0, count);
            if (index < 0)
            {
                start += count;
                continue;
            }

            // Looking inside trivia for each '#' can rescan a long comment list many times.
            // Check the owning token once, including any directives after the comment.
            var token = root.FindToken(start + index);
            if (--remaining < 0 || (token.ContainsDirectives &&
                (!CheckTrivia(token.LeadingTrivia, ref remaining) || !CheckTrivia(token.TrailingTrivia, ref remaining))))
            {
                return false;
            }

            start = token.FullSpan.End;
        }

        return true;
    }

    private static bool CheckTrivia(SyntaxTriviaList list, ref int remaining)
    {
        remaining -= list.Count;
        if (remaining < 0)
        {
            return false;
        }

        foreach (var trivia in list)
        {
            if (trivia.HasStructure && !IsNonBindingDirective(trivia.Kind()))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsNonBindingDirective(SyntaxKind kind)
    {
        return kind is SyntaxKind.RegionDirectiveTrivia or SyntaxKind.EndRegionDirectiveTrivia or SyntaxKind.PragmaWarningDirectiveTrivia;
    }
}
