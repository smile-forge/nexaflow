using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Odt.Stages;

namespace Nexaflow.Markdown.Layout.Odt;

/// <summary>A frame placed on the page its anchor lands on: its tree, and where on the page it stands — or in its body, from its top.</summary>
internal sealed record OdtFloat(LayoutTree Tree, double X, double Y, double Width, double Height, bool OnPage, bool Behind, int? Page)
{
    /// <summary>Whether it stands beside the page rather than on it — a comment — level with where its anchor lands.</summary>
    public bool Margin { get; init; }
}
