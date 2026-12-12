using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Odt.Stages;

namespace Nexaflow.Markdown.Layout.Odt;

/// <summary>A block set in columns of its own: how the columns stand, and its slices, each laid at a column's width.</summary>
internal sealed record OdtColumnBlock(OdtColumns Columns, double Width, bool Balanced, List<OdtSlice> Slices);
