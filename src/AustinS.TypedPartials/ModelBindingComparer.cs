using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AustinS.TypedPartials;

/// <summary>
/// Compares compilations for Razor model binding, which depends on declarations, not method bodies.
/// This comparer is not suitable for generators that inspect executable code.
/// </summary>
internal sealed class ModelBindingComparer : IEqualityComparer<Compilation>
{
    /// <summary>Determines whether the generator can reuse model bindings across two compilations.</summary>
    /// <param name="x">The first compilation.</param>
    /// <param name="y">The second compilation.</param>
    /// <returns>
    /// <see langword="true"/> if the compilations are identical or their binding inputs match
    /// and Roslyn considers the declarations in each changed, directive-free tree equivalent.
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

            // Top-level equivalence ignores trivia, including directives such as #nullable.
            if (oldTree.FilePath != newTree.FilePath || oldTree.Options != newTree.Options ||
                oldTree.GetRoot().ContainsDirectives || newTree.GetRoot().ContainsDirectives ||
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
}
