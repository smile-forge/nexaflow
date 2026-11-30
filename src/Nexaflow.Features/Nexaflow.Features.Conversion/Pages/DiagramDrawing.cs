using System.Text.RegularExpressions;
using Nexaflow.Features.Common;
using Nexaflow.Markdown.Mermaid;

namespace Nexaflow.Features.Conversion.Pages;

/// <summary>
/// What became of a figure shown to the image model to be drawn again (<see cref="DiagramDrawing"/>).
/// </summary>
/// <param name="Kind">What the image model says the figure is; null where it could not say.</param>
/// <param name="Diagram">The Mermaid source standing in the picture's place; null where the picture stays.</param>
/// <param name="Why">Why the picture stays — or, where it does not, what its drawing was held to.</param>
public sealed record DiagramVerdict(string? Kind, string? Diagram, string Why);

/// <summary>
/// A figure drawn again as a Mermaid diagram by the workspace's image model, and put in the picture's place only once it is shown
/// to hold what the picture does — a drawing that only parses can say something else entirely: a drawing of charged plates as
/// columns of plus signs, a circuit as a flowchart. Each step can only keep the picture:
/// <list type="number">
/// <item>the model says what kind of figure it is, from a list that names what Mermaid cannot draw as well as what it can — a
/// circuit, a sketch, a plot of data — and only a kind Mermaid draws is drawn;</item>
/// <item>the drawing must be one Nexaflow draws as written (<see cref="IDiagramPictures.Draws"/>);</item>
/// <item>its labels must be the picture's: what the model reads written in the picture, against the words Nexaflow draws for the
/// diagram (<see cref="IDiagramPictures.WordsAsync"/>) — none left out, none added;</item>
/// <item>and shown the two side by side (<see cref="IDiagramPictures.SideBySideAsync"/>), in a question of its own, the model must
/// find nothing the picture shows that the drawing leaves out or shows otherwise — asked for what differs, not whether they are
/// the same, which a model drawing its own work too readily says.</item>
/// </list>
/// How often a drawing gets through depends on the model; a picture is never lost for a drawing that does not.
/// </summary>
public static partial class DiagramDrawing
{
    /// <summary>
    /// The kinds of figure Mermaid draws, as the model is asked to name them, each with the kind of Mermaid diagram it is drawn
    /// as: a graph — points joined by lines, a network's — as a flowchart.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Drawable = new Dictionary<string, string>
    {
        ["flowchart"] = "flowchart", ["graph"] = "flowchart", ["sequence"] = "sequence", ["class"] = "class", ["state"] = "state",
        ["er"] = "er", ["mindmap"] = "mindmap", ["timeline"] = "timeline", ["quadrant"] = "quadrant", ["pie"] = "pie",
        ["xychart"] = "xychart", ["sankey"] = "sankey", ["block"] = "block", ["architecture"] = "architecture", ["venn"] = "venn",
    };

    /// <summary>The kinds of figure it does not, which the model is offered so a figure need not be called a diagram to be named.</summary>
    public static readonly IReadOnlyList<string> Undrawable = ["circuit", "schematic", "sketch", "plot", "photograph", "table", "other"];

    /// <summary>What the image model is asked first: what kind of figure it is.</summary>
    public static readonly string KindInstruction =
        "This picture is a figure cut from a document. Say what kind of figure it is with one word from this list, and nothing else: " +
        string.Join(", ", Drawable.Keys.Concat(Undrawable)) + ".";

    /// <summary>What the image model is asked to read: the words written in the picture.</summary>
    public const string LabelsInstruction =
        "Write out every piece of text in this picture — each label, name, letter, number and formula — on a line of its own, exactly " +
        "as it is written, and nothing else. If it holds no text, answer only NONE.";

    /// <summary>What the image model is asked of the picture and its drawing side by side.</summary>
    public const string DifferencesInstruction =
        "On the left, under A, is a figure cut from a document; on the right, under B, a drawing made of it. List every box, symbol, " +
        "label, connection, arrow or arrow's direction that A shows and B leaves out or shows differently, one per line, and nothing " +
        "else. Only what they say counts: not colour, line weight, the font, how a label is typeset — a subscript written out — nor " +
        "where things are placed; and the letters A and B over them are part of neither. If B shows everything A does, answer only NONE.";

    /// <summary>What the image model is asked to draw a figure of <paramref name="kind"/> as.</summary>
    public static string Instruction(string kind) =>
        $"This picture is a figure cut from a document: a {kind}. Write the Mermaid code for a {Drawable[kind]} diagram that carries " +
        "every box, label and connection in it, each label written exactly as the picture writes it, in a single fenced mermaid " +
        "block and nothing else. If Mermaid cannot carry all of it, answer only NONE.";

    /// <summary>The figure in <paramref name="png"/> drawn again, or why it stays a picture: each drawing checked against <paramref name="diagrams"/>.</summary>
    public static async Task<DiagramVerdict> DrawAsync(IAIService ai, IDiagramPictures diagrams, byte[] png, CancellationToken ct)
    {
        var picture = new ContextImage(png, "image/png", "figure");

        if (Kind(await AskAsync(ai, KindInstruction, picture, ct)) is not { } kind) return new(null, null, "no kind of figure could be had for it");
        if (!Drawable.ContainsKey(kind)) return new(kind, null, $"its kind, {kind}, is not one Mermaid draws");
        if (Diagram(await AskAsync(ai, Instruction(kind), picture, ct), diagrams) is not { } diagram) return new(kind, null, "no diagram Nexaflow draws as written came back");

        if (Lines(await AskAsync(ai, LabelsInstruction, picture, ct)) is not { } written) return new(kind, null, "what is written in it could not be read");
        var (missing, added) = Labels(written, await diagrams.WordsAsync(diagram));
        if (missing.Count > 0) return new(kind, null, $"its drawing leaves out {string.Join(", ", missing)}");
        if (added.Count > 0) return new(kind, null, $"its drawing adds {string.Join(", ", added)}");

        var both = new ContextImage(await diagrams.SideBySideAsync(png, diagram), "image/png", "figure and drawing");
        return Lines(await AskAsync(ai, DifferencesInstruction, both, ct)) switch
        {
            null => new(kind, null, "its drawing could not be compared with it"),
            [] => new(kind, diagram, "its labels and its drawing are the picture's"),
            var differences => new(kind, null, "its drawing differs: " + string.Join("; ", differences)),
        };
    }

    /// <summary>A model's answer, or null where it failed — the figure stays a picture.</summary>
    private static async Task<string?> AskAsync(IAIService ai, string instruction, ContextImage picture, CancellationToken ct)
    {
        try { return await ai.AskAboutPictureAsync(instruction, picture, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { return null; }
    }

    /// <summary>The kind a reply names — the first word of it that is one of the kinds offered — or null.</summary>
    public static string? Kind(string? reply) =>
        reply is null ? null
        : Words().Matches(reply.ToLowerInvariant()).Select(word => word.Value).FirstOrDefault(word => Drawable.ContainsKey(word) || Undrawable.Contains(word));

    /// <summary>
    /// A reply listing things a line each: its lines with what a list puts in front of them taken off; none where it says NONE,
    /// and null where there is no reply.
    /// </summary>
    public static IReadOnlyList<string>? Lines(string? reply)
    {
        if (reply is null) return null;
        var lines = reply.Split('\n').Select(line => Listed().Replace(line, "").Trim()).Where(line => line.Length > 0 && !line.StartsWith("```", StringComparison.Ordinal)).ToList();
        return lines is [var only] && only.TrimEnd('.').Equals("NONE", StringComparison.OrdinalIgnoreCase) ? [] : lines;
    }

    /// <summary>
    /// The words written in the picture that its drawing leaves out, and those it draws that the picture never wrote: each word as
    /// its letters and digits alone, whatever case, so a subscript written <c>U_a</c> in one and <c>Ua</c> in the other is the same.
    /// </summary>
    public static (IReadOnlyList<string> Missing, IReadOnlyList<string> Added) Labels(IEnumerable<string> written, IEnumerable<string> drawn)
    {
        var (had, drew) = (Spelled(written), Spelled(drawn));
        return ([.. had.Where(word => !drew.Contains(word))], [.. drew.Where(word => !had.Contains(word))]);

        static HashSet<string> Spelled(IEnumerable<string> lines) =>
            [.. lines.SelectMany(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                     .Select(word => new string([.. word.Where(char.IsLetterOrDigit)]).ToLowerInvariant())
                     .Where(word => word.Length > 0)];
    }

    /// <summary>The Mermaid source in a model's reply — its last fenced mermaid block — when Nexaflow draws it as written (<paramref name="diagrams"/>).</summary>
    public static string? Diagram(string? reply, IDiagramPictures diagrams)
    {
        if (reply is null) return null;
        var fences = Fence().Matches(reply);
        if (fences.Count == 0) return null;
        string source = fences[^1].Groups["source"].Value.Trim();
        return source.Length > 0 && diagrams.Draws(source) ? source : null;
    }

    [GeneratedRegex(@"```mermaid[ \t]*\r?\n(?<source>.*?)```", RegexOptions.Singleline)]
    private static partial Regex Fence();

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex Words();

    [GeneratedRegex(@"^\s*(?:[-*•]|\d+[.)])\s+")]
    private static partial Regex Listed();
}

