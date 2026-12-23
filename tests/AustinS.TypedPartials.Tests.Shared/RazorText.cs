using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using System.Text;

namespace AustinS.TypedPartials.Tests.Shared;

/// <summary>Supplies an in-memory Razor file to the Roslyn generator driver.</summary>
/// <param name="path">The virtual path of the Razor file.</param>
/// <param name="content">The Razor source text.</param>
public sealed class RazorText(string path, string content) : AdditionalText
{
    private readonly SourceText _text = SourceText.From(content, Encoding.UTF8);

    /// <inheritdoc/>
    public override string Path => path;

    /// <inheritdoc/>
    public override SourceText GetText(CancellationToken cancellationToken = default)
    {
        return _text;
    }
}
