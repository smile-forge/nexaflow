using System;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Nexaflow.Analyzers.Ui;

/// <summary>
/// What every rule over the views reads them with. XAML is not something Roslyn compiles, so a view reaches an analyzer as an
/// <see cref="AdditionalText"/>: <c>Directory.Build.targets</c> hands every WPF <c>Page</c>/<c>ApplicationDefinition</c> item and every
/// Avalonia <c>AvaloniaXaml</c> item to the compiler for it.
/// </summary>
internal static class XamlViews
{
    /// <summary>
    /// The view <paramref name="file"/> holds, read with where each element stands, and its text — or null where the file is no view, or is
    /// one that does not parse. A view that does not parse is the XAML compiler's complaint to make: reporting it again, in a rule about
    /// something else, would only bury the real message.
    /// </summary>
    internal static (XDocument View, SourceText Text)? Read(AdditionalFileAnalysisContext ctx)
    {
        var file = ctx.AdditionalFile;
        if (!IsView(file.Path) || file.GetText(ctx.CancellationToken) is not { } text) return null;

        try
        {
            return (XDocument.Parse(text.ToString(), LoadOptions.SetLineInfo), text);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    /// <summary>
    /// A hand-authored view: a WPF <c>.xaml</c> or an Avalonia <c>.axaml</c>. The obj/ filter matters: the WPF targets
    /// generate a copy of every page under obj\ during compilation, and flagging both would double every diagnostic and
    /// point half of them at a file nobody can edit.
    /// </summary>
    internal static bool IsView(string path) =>
        (path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase))
        && !path.Replace('\\', '/').Contains("/obj/")
        && !path.Replace('\\', '/').Contains("/bin/");

    /// <summary>
    /// The element's opening tag name, as a location in a file the compilation only carries — an external
    /// location, which is what an AdditionalFile diagnostic gets. Falls back to the whole file if the parser
    /// gave no line info, because a diagnostic in the wrong place is worse than one without a precise caret.
    /// </summary>
    internal static Location LocationOf(string path, SourceText text, XElement element)
    {
        var info = (IXmlLineInfo)element;
        if (!info.HasLineInfo() || info.LineNumber <= 0 || info.LineNumber > text.Lines.Count)
            return Location.Create(path, new TextSpan(0, 0), new LinePositionSpan());

        var line = text.Lines[info.LineNumber - 1];
        var column = Math.Max(0, info.LinePosition - 1);
        var start = Math.Min(line.Start + column, line.End);
        var length = Math.Min(element.Name.LocalName.Length, line.End - start);
        var startPosition = new LinePosition(info.LineNumber - 1, column);
        return Location.Create(
            path,
            new TextSpan(start, length),
            new LinePositionSpan(startPosition, new LinePosition(info.LineNumber - 1, column + length)));
    }
}
