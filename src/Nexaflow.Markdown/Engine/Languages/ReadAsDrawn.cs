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

/// <summary>
/// What a language whose source is formatting nobody reads shows and offers: its words, found, copied and quoted as they are
/// drawn (<see cref="IContentLanguage.ReadsAsDrawn"/>).
/// </summary>
internal sealed class ReadAsDrawn : IContentLanguage
{
    /// <inheritdoc/>
    public bool ReadsAsDrawn => true;

    /// <summary>What is drawn is prose, and prose is chosen by the letter.</summary>
    public bool ChosenByLetter => true;
}
