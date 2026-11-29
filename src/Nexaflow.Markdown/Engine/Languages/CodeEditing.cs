using System;
using System.Collections.Generic;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Chemistry;
using Nexaflow.Markdown.Latex;
using Nexaflow.Markdown.Matrix;
using Nexaflow.Markdown.Mermaid;
using Nexaflow.Markdown.Music.Abc;
using Nexaflow.Markdown.Music.LilyPond;
using Nexaflow.Markdown.Nomnoml;
using Nexaflow.Markdown.Packet;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Markdown.Pipeline.Stages;
using Nexaflow.Markdown.Plot;
using Nexaflow.Markdown.Prose;
using Nexaflow.Markdown.WordCloud;
using Nexaflow.Markdown.Barcode;
using Nexaflow.Markdown.Barcode.Stages;
using Nexaflow.Markdown.Matrix.Aztec.Stages;
using Nexaflow.Markdown.Matrix.DataMatrix.Stages;
using Nexaflow.Markdown.Matrix.Pdf417.Stages;
using Nexaflow.Markdown.Matrix.Qr.Stages;

using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine.Code;
using Nexaflow.Markdown.Engine.Latex;
using Nexaflow.Markdown.Engine.Mermaid;
using Nexaflow.Markdown.Engine.Music;
using Nexaflow.Markdown.Engine.Music.Abc;
using Nexaflow.Markdown.Engine.Packet;
using Nexaflow.Markdown.Engine.Prose;
using Nexaflow.Markdown.Engine.Stages;
using Nexaflow.Markdown.Engine.WordCloud;
using Nexaflow.Markdown.WordCloud.Stages;
using System.Linq;
using Nexaflow.Syntax;
using Nexaflow.Icons;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Rtf;
using Nexaflow.Localization;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Treemap;
using Nexaflow.Markdown.Engine.Treemap;
using Nexaflow.Markdown.TreeView;
using Nexaflow.Markdown.Engine.TreeView;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Layout.Code;

namespace Nexaflow.Markdown.Engine.Languages;

/// <summary>What code shows and offers: every character a writer typed, and no picture of it.</summary>
internal sealed class CodeEditing : IContentLanguage
{
    /// <summary>Colouring code is still showing it: every character a writer typed is on the page.</summary>
    public bool ShowsWhatWasWritten => true;

    /// <summary>Enter carries a line's indent on, and Tab and Shift+Tab indent, as in a text editor (<see cref="LineIndenting"/>).</summary>
    public IOnEdit? OnEdit => LineIndenting.Instance;

    /// <summary>
    /// Every way of the clipboard, as the engine does it: what its edits write beyond the characters typed is only indent, so every
    /// character in code still means what it says, and a cut, a copy or a paste of them is always right.
    /// </summary>
    public ClipboardOffers Clipboard(ContentAsk ask) => ClipboardOffers.All;

    /// <summary>
    /// A picture of code is a worse copy of the code — it cannot be searched, pasted or read by anything — so that is the one
    /// usual button this does not offer.
    /// </summary>
    public BlockCorner Corner(ContentAsk ask) => new(Saves: false);
}
