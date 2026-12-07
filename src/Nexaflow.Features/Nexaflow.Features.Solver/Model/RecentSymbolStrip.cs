using System.Collections.ObjectModel;
using Nexaflow.Features.Solver.Palette;

namespace Nexaflow.Features.Solver.Model;

/// <summary>
/// The recently-used symbol strip: which symbols it holds, where each one sits, and when each was last used.
/// <para>
/// Positions are held. A symbol already in the strip keeps its place when it is used again, and once the strip is full a new
/// one <i>takes over</i> the place of the one gone longest unused rather than being appended after it was removed — appending
/// would slide every later symbol along a place, the same disruption reordering causes, only rarer and so more surprising.
/// Recency decides <i>what</i> is dropped, never <i>where</i> something sits: a strip beside the navigator is a click target,
/// and one that reordered itself every time it was pressed could not be learned.
/// </para>
/// </summary>
public sealed class RecentSymbolStrip
{
    /// <summary>When each symbol in the strip was last used — the eviction order, not the display order.</summary>
    private readonly Dictionary<PaletteKey, DateTimeOffset> _lastUsed = [];

    private readonly Func<DateTimeOffset> _clock;

    /// <summary>A strip of at most <paramref name="capacity"/> symbols, stamped by <paramref name="clock"/> (the wall clock when none).</summary>
    public RecentSymbolStrip(int capacity, Func<DateTimeOffset>? clock = null)
    {
        Capacity = capacity;
        _clock = clock ?? (static () => DateTimeOffset.UtcNow);
    }

    /// <summary>How many symbols the strip remembers.</summary>
    public int Capacity { get; }

    /// <summary>The symbols, in the order they are drawn.</summary>
    public ObservableCollection<PaletteKey> Keys { get; } = [];

    /// <summary>
    /// Records a use of <paramref name="key"/>. True when what the strip holds changed — a symbol it did not have — and false when
    /// only the use was stamped: re-using a symbol moves its time and nothing a reader sees.
    /// </summary>
    public bool Use(PaletteKey key)
    {
        var known = Keys.Contains(key);
        _lastUsed[key] = NextStamp();
        if (known) return false;

        if (Keys.Count < Capacity)
        {
            Keys.Add(key);
            return true;
        }

        var stalest = StalestSlot();
        _lastUsed.Remove(Keys[stalest]);
        Keys[stalest] = key;
        return true;
    }

    /// <summary>
    /// Fills the strip from what was remembered, keeping both its order and its recency. A remembered symbol is found among
    /// <paramref name="symbols"/> by what it types, so one that has moved in the tree is still found and one dropped from it
    /// simply does not come back.
    /// </summary>
    public void Restore(IEnumerable<RecentSymbol> remembered, IEnumerable<PaletteKey> symbols)
    {
        var byInsert = new Dictionary<string, PaletteKey>(StringComparer.Ordinal);
        foreach (var symbol in symbols)
            if (!symbol.IsBlank) byInsert.TryAdd(symbol.Insert, symbol);

        foreach (var entry in remembered.Take(Capacity))
        {
            if (!byInsert.TryGetValue(entry.Insert, out var key) || Keys.Contains(key)) continue;

            Keys.Add(key);
            _lastUsed[key] = entry.LastUsed;
        }
    }

    /// <summary>The strip as it is kept between sessions: each symbol by what it types, with when it was last used.</summary>
    public List<RecentSymbol> Snapshot() =>
        [.. Keys.Select(k => new RecentSymbol { Insert = k.Insert, LastUsed = When(k) })];

    /// <summary>Which position holds the symbol that has gone longest without being used.</summary>
    private int StalestSlot()
    {
        var stalest = 0;
        for (var i = 1; i < Keys.Count; i++)
            if (When(Keys[i]) < When(Keys[stalest])) stalest = i;
        return stalest;
    }

    private DateTimeOffset When(PaletteKey key) => _lastUsed.GetValueOrDefault(key);

    /// <summary>
    /// Now, but never earlier than the last stamp handed out. A real time is what makes the eviction order survive a restart;
    /// forcing it forward is what stops two presses inside one clock tick from being indistinguishable.
    /// </summary>
    private DateTimeOffset NextStamp()
    {
        var now = _clock();
        if (_lastUsed.Count == 0) return now;

        var latest = _lastUsed.Values.Max();
        return now > latest ? now : latest.AddTicks(1);
    }
}
