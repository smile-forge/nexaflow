namespace Nexaflow.Markdown.Layout;

/// <summary>
/// The words a document's layings set, kept from one laying to the next by what they are — their text, face, size, ink and rules, in the medium
/// that set them — so a keystroke sets again only the words it changed, and draws every other line of the paragraph it lands in from the words
/// set for it before.
///
/// <para>
/// <strong>Kept while used.</strong> What a laying sets or takes is kept for the next; what the laying after that takes none of is let go
/// (<see cref="Aged"/>) — so it holds the words of the lines the last two layings drew, and nothing a reader has long left.
/// </para>
/// <para>
/// <strong>Set unbounded.</strong> Words handed out here may be handed out again, to another line or another laying, so whoever takes them sets
/// them in no room of their own, from the left (<see cref="IShapedText.Bound"/>) — as a line placing each stretch of itself does.
/// </para>
/// </summary>
internal sealed class KeptShapes
{
    /// <summary>What a set of words is set from.</summary>
    private readonly record struct Shaping(ILayoutMedium Medium, string Text, LayoutFace Face, double Size, LayoutInk Ink, TextLines Lines, LayoutInk? Dots);

    /// <summary>What this laying set or took.</summary>
    private Dictionary<Shaping, IShapedText> _now = [];

    /// <summary>What the laying before set or took, and this one has not.</summary>
    private Dictionary<Shaping, IShapedText> _before = [];

    private readonly Lock _gate = new();

    /// <summary><paramref name="text"/> set in <paramref name="medium"/> as <see cref="ILayoutMedium.Shape"/> sets it — the words a laying set the same way, where one did.</summary>
    public IShapedText Shaped(ILayoutMedium medium, string text, LayoutFace face, double size, LayoutInk ink, TextLines lines = TextLines.None, LayoutInk? dots = null)
    {
        var shaping = new Shaping(medium, text, face, size, ink, lines, dots);

        lock (_gate)
        {
            if (_now.TryGetValue(shaping, out var known)) return known;
            if (_before.Remove(shaping, out known)) return _now[shaping] = known;
        }

        var set = medium.Shape(text, face, size, ink, lines, dots);

        lock (_gate) return _now.TryAdd(shaping, set) ? set : _now[shaping];
    }

    /// <summary>Says a laying is done: what it set or took kept for the next, and what neither it nor the one before took let go.</summary>
    public void Aged()
    {
        lock (_gate)
        {
            (_before, _now) = (_now, _before);
            _now.Clear();
        }
    }
}
