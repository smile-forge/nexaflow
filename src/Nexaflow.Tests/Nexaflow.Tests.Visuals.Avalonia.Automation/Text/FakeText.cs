using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using Nexaflow.Visuals.Avalonia.Automation.Text;

namespace Nexaflow.Tests.Visuals.Avalonia.Automation.Text;

/// <summary>
/// A text control as small as the text contract allows: one line of text laid a fixed <see cref="Advance"/> a character from
/// its top-left corner, one stretch picked out at a time, and links — buttons, each over a stretch of the text — as its
/// children. Enough to answer every member of the contract with something a test can predict.
/// </summary>
internal sealed class FakeText : Panel
{
    /// <summary>How wide each character is laid, in DIPs.</summary>
    public const double Advance = 10;

    /// <summary>How tall the line is, in DIPs.</summary>
    public const double LineHeight = 20;

    /// <summary>The colour the first <see cref="RedLength"/> characters are drawn in; the rest are black.</summary>
    public static readonly Color Red = Colors.Red;

    public const int RedLength = 5;

    public FakeText(string text)
    {
        Text = text;
        Width = text.Length * Advance;
        Height = LineHeight;
    }

    public string Text { get; private set; }

    public bool IsReadOnly { get; set; }

    public (int Start, int End) Selection { get; private set; }

    /// <summary>Where the control was last asked to scroll a range into view, and whether to the top.</summary>
    public (int At, bool Top)? ScrolledTo { get; set; }

    public event EventHandler? SelectionChanged;

    public event EventHandler? TextChanged;

    /// <summary>Adds a link over the text from <paramref name="start"/> to <paramref name="end"/>.</summary>
    public Button Link(int start, int end)
    {
        var link = new Button { Tag = (start, end), Width = (end - start) * Advance, Height = LineHeight };
        Children.Add(link);
        return link;
    }

    public void Select(int start, int end)
    {
        Selection = (start, end);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Type(string text)
    {
        Text = text;
        TextChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The colour character <paramref name="at"/> is drawn in.</summary>
    public static Color ColourAt(int at) => at < RedLength ? Red : Colors.Black;

    /// <summary>Where the control's top-left corner stands in its top level, in DIPs.</summary>
    public Point Origin => this.TranslatePoint(default, (Visual)TopLevel.GetTopLevel(this)!) ?? default;

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var child in Children)
        {
            var (start, _) = ((int, int))child.Tag!;
            child.Arrange(new Rect(new Point(start * Advance, 0), child.DesiredSize));
        }

        return finalSize;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FakeTextPeer(this);
}

/// <summary>The fake text's peer: a document, answering the text contract over <see cref="FakeText"/>.</summary>
internal sealed class FakeTextPeer : ControlAutomationPeer, ITextPatternProvider
{
    public FakeTextPeer(FakeText owner)
        : base(owner)
    {
        owner.SelectionChanged += (_, _) => TextSelectionChanged?.Invoke(this, EventArgs.Empty);
        owner.TextChanged += (_, _) => TextChanged?.Invoke(this, EventArgs.Empty);
    }

    public FakeText Text => (FakeText)Owner;

    public event EventHandler? TextSelectionChanged;

    public event EventHandler? TextChanged;

    public ITextPatternRange DocumentRange => new FakeRange(this, 0, Text.Text.Length);

    public TextSelectionSupport SupportedTextSelection => TextSelectionSupport.Single;

    public IReadOnlyList<ITextPatternRange> GetSelection() => [new FakeRange(this, Text.Selection.Start, Text.Selection.End)];

    public IReadOnlyList<ITextPatternRange> GetVisibleRanges() => [DocumentRange];

    public ITextPatternRange RangeFromChild(AutomationPeer child)
    {
        var (start, end) = ((int, int))((ControlAutomationPeer)child).Owner.Tag!;
        return new FakeRange(this, start, end);
    }

    public ITextPatternRange RangeFromPoint(Point point)
    {
        var at = Math.Clamp((int)Math.Floor((point.X - Text.Origin.X) / FakeText.Advance), 0, Text.Text.Length);
        return new FakeRange(this, at, at);
    }

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Document;
}

/// <summary>A stretch of the fake text, moved by characters, words and the whole.</summary>
internal sealed class FakeRange(FakeTextPeer peer, int start, int end) : ITextPatternRange
{
    public int Start { get; private set; } = start;

    public int End { get; private set; } = end;

    private string Text => peer.Text.Text;

    public ITextPatternRange Clone() => new FakeRange(peer, Start, End);

    public bool Compare(ITextPatternRange range) => range is FakeRange other && (other.Start, other.End) == (Start, End);

    public int CompareEndpoints(TextRangeEndpoint endpoint, ITextPatternRange targetRange, TextRangeEndpoint targetEndpoint) =>
        At(endpoint).CompareTo(((FakeRange)targetRange).At(targetEndpoint));

    public void ExpandToEnclosingUnit(TextRangeUnit unit) => (Start, End) = Enclosing(unit, Start);

    public ITextPatternRange? FindAttribute(TextRangeAttribute attribute, object? value, bool backward)
    {
        if (attribute != TextRangeAttribute.ForegroundColor || value is not Color colour) return null;

        var matching = Enumerable.Range(Start, End - Start).Where(at => FakeText.ColourAt(at) == colour).ToList();
        if (matching.Count == 0) return null;

        // The colours run in one stretch each, so the matching characters are one run.
        return new FakeRange(peer, matching[0], matching[^1] + 1);
    }

    public ITextPatternRange? FindText(string text, bool backward, bool ignoreCase)
    {
        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var within = Text[Start..End];
        var found = backward ? within.LastIndexOf(text, comparison) : within.IndexOf(text, comparison);

        return found < 0 ? null : new FakeRange(peer, Start + found, Start + found + text.Length);
    }

    public object? GetAttributeValue(TextRangeAttribute attribute) => attribute switch
    {
        TextRangeAttribute.IsReadOnly => peer.Text.IsReadOnly,
        TextRangeAttribute.FontSize => 12.0,
        TextRangeAttribute.FontName => "Fake Sans",
        TextRangeAttribute.Culture => CultureInfo.GetCultureInfo("en-GB"),
        TextRangeAttribute.ForegroundColor => Colours().Distinct().Count() switch
        {
            1 => FakeText.ColourAt(Start),
            0 => FakeText.ColourAt(Math.Max(0, Start - 1)),
            _ => TextAttributeValue.Mixed,
        },
        TextRangeAttribute.Link => peer.Text.Children.Count > 0 ? peer.RangeFromChild(ControlAutomationPeer.CreatePeerForElement(peer.Text.Children[0])) : null,
        _ => TextAttributeValue.NotSupported,
    };

    public IReadOnlyList<Rect> GetBoundingRectangles()
    {
        var origin = peer.Text.Origin;
        var width = Math.Max(1, (End - Start) * FakeText.Advance);

        return [new Rect(origin.X + Start * FakeText.Advance, origin.Y, width, FakeText.LineHeight)];
    }

    public AutomationPeer GetEnclosingElement() => peer;

    public string GetText(int maxLength) => maxLength < 0 || maxLength >= End - Start ? Text[Start..End] : Text.Substring(Start, maxLength);

    public int Move(TextRangeUnit unit, int count)
    {
        var (at, moved) = Stepped(unit, Enclosing(unit, Start).Start, count);
        (Start, End) = Enclosing(unit, at);
        return moved;
    }

    public int MoveEndpointByUnit(TextRangeEndpoint endpoint, TextRangeUnit unit, int count)
    {
        var (at, moved) = Stepped(unit, At(endpoint), count);
        Set(endpoint, at);
        return moved;
    }

    public void MoveEndpointByRange(TextRangeEndpoint endpoint, ITextPatternRange targetRange, TextRangeEndpoint targetEndpoint) =>
        Set(endpoint, ((FakeRange)targetRange).At(targetEndpoint));

    public void Select() => peer.Text.Select(Start, End);

    public void AddToSelection() => throw new InvalidOperationException("One stretch is picked out at a time.");

    public void RemoveFromSelection() => throw new InvalidOperationException("One stretch is picked out at a time.");

    public void ScrollIntoView(bool alignToTop) => peer.Text.ScrolledTo = (Start, alignToTop);

    public IReadOnlyList<AutomationPeer> GetChildren() =>
    [
        .. peer.GetChildren().Where(child =>
        {
            var (start, end) = ((int, int))((ControlAutomationPeer)child).Owner.Tag!;
            return start < End && end > Start;
        }),
    ];

    private IEnumerable<Color> Colours() => Enumerable.Range(Start, End - Start).Select(FakeText.ColourAt);

    private int At(TextRangeEndpoint endpoint) => endpoint == TextRangeEndpoint.Start ? Start : End;

    private void Set(TextRangeEndpoint endpoint, int at)
    {
        if (endpoint == TextRangeEndpoint.Start) (Start, End) = (at, Math.Max(at, End));
        else (Start, End) = (Math.Min(Start, at), at);
    }

    /// <summary>Whether a unit starts at <paramref name="at"/>: every character, each word after a space, and the document's two ends.</summary>
    private bool Starts(TextRangeUnit unit, int at) => at == 0 || at == Text.Length || unit switch
    {
        TextRangeUnit.Character => true,
        TextRangeUnit.Format or TextRangeUnit.Word => Text[at - 1] == ' ' && Text[at] != ' ',
        _ => false,
    };

    private (int Start, int End) Enclosing(TextRangeUnit unit, int at)
    {
        at = Math.Clamp(at, 0, Text.Length);
        var from = at == Text.Length && at > 0 ? at - 1 : at;
        while (from > 0 && !Starts(unit, from)) from--;

        var to = Math.Min(from + 1, Text.Length);
        while (to < Text.Length && !Starts(unit, to)) to++;

        return (from, to);
    }

    private (int At, int Moved) Stepped(TextRangeUnit unit, int from, int count)
    {
        var (at, moved) = (from, 0);
        while (moved < Math.Abs(count))
        {
            var next = at + Math.Sign(count);
            while (next > 0 && next < Text.Length && !Starts(unit, next)) next += Math.Sign(count);
            if (next < 0 || next > Text.Length || next == at) break;

            (at, moved) = (next, moved + 1);
        }

        return (at, Math.Sign(count) * moved);
    }
}
