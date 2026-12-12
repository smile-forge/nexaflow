using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Odt.Stages;

namespace Nexaflow.Markdown.Layout.Odt;

/// <summary>One page: what it is set on, its number, what was placed in its body and where, and its footnotes and frames.</summary>
internal sealed class OdtPage(OdtMasterPage? master, OdtPageLook look, int number, bool first)
{
    public OdtMasterPage? Master { get; } = master;

    public OdtPageLook Look { get; } = look;

    public int Number { get; } = number;

    /// <summary>Whether it is the first page of its master page — which shows the master's first-page header and footer, where it has them.</summary>
    public bool First { get; } = first;

    /// <summary>Whether it is a left-hand page: an even one.</summary>
    public bool Left => Number % 2 == 0;

    public List<(OdtSlice Slice, double X, double Y)> Placed { get; } = [];

    public List<OdtSlice> Notes { get; } = [];

    public List<OdtFloat> Floats { get; } = [];

    /// <summary>Where its body starts and ends, down the page, and how tall its header and footer stand.</summary>
    public double BodyTop { get; set; }

    public double BodyBottom { get; set; }

    public double NotesHeight => Notes.Sum(note => note.Height);
}
