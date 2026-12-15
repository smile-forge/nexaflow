using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Odt.Stages;

namespace Nexaflow.Markdown.Layout.Odt;

/// <summary>A frame placed on the page its anchor lands on: its tree, and where on the page it stands — or in its body, from its top.</summary>
internal sealed record OdtFloat(LayoutTree Tree, double X, double Y, double Width, double Height, bool OnPage, bool Behind, int? Page)
{
    /// <summary>Whether it stands beside the page rather than on it — a comment — level with where its anchor lands.</summary>
    public bool Margin { get; init; }

    /// <summary>Where what it was laid from now stands, where it was laid for an earlier reading and kept (<see cref="OdtSlice.Move"/>).</summary>
    public OdtMove? Move { get; init; }

    /// <summary>Which of the text's blocks the pages placed it for, as <see cref="OdtSlice.PlacedFor"/> says of a slice.</summary>
    public int PlacedFor { get; init; } = -1;

    /// <summary>Its tree as a mount puts it down (<see cref="OdtMove.Mountable"/>) — made once for the frame and every copy of it.</summary>
    private readonly Lazy<LayoutTree> _mountable = new(() => OdtMove.Mountable(Tree));

    /// <summary>Puts its tree down in <paramref name="into"/> where it stands, as one piece: restated for where what it was laid from now stands, where it moved.</summary>
    public void PutDown(LayoutBuilder into) =>
        into.Mount(Move is { } move ? new LayoutMount(_mountable.Value, move.From, move.Now) : new LayoutMount(_mountable.Value), new LayoutPoint(X, Y));

    /// <summary>
    /// Puts its tree down in <paramref name="into"/> for a later reading than the one its page was filled from, each part it names found in
    /// <paramref name="now"/>, the block it stands for as that reading has it (<see cref="OdtSlice.PutDown(LayoutBuilder, LayoutPoint, ContentPart, ContentPart)"/>).
    /// </summary>
    public void PutDown(LayoutBuilder into, ContentPart filledFor, ContentPart now)
    {
        var from = Move?.From ?? filledFor;
        into.Mount(ReferenceEquals(from, now) ? new LayoutMount(_mountable.Value) : new LayoutMount(_mountable.Value, from, now), new LayoutPoint(X, Y));
    }
}
