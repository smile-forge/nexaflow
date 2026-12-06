using Nexaflow.IO.Network.Model;
using Nexaflow.Localization;

namespace Nexaflow.Features.Network.ViewModels;

/// <summary>One fact, with where it came from and how much it is worth.</summary>
/// <remarks>
/// The provenance is the point. A grid cell can only assert; this says which layer said so, how sure it was, when, and
/// whether anything disagreed — which is the shape the graph has had all along and this is the first place it is visible.
/// </remarks>
public sealed class FactRow
{
    public required string Label { get; init; }
    public required string Value { get; init; }

    /// <summary>Where it came from, how sure, and how long ago — one line, so it can wrap.</summary>
    public required string Provenance { get; init; }

    public required bool Contested { get; init; }

    /// <summary>The rows for <paramref name="facts"/> of <paramref name="node"/>, grouped by layer and stable within it.</summary>
    public static IEnumerable<FactRow> Of(DeviceNode node, IEnumerable<DeviceFact> facts)
    {
        var now = DateTimeOffset.UtcNow;

        return facts
            .OrderBy(f => f.Layer, StringComparer.Ordinal)
            .ThenBy(f => f.Key.ToString(), StringComparer.Ordinal)
            .Select(fact => new FactRow
            {
                Label = Named(fact.Key),
                Value = Shown(fact),
                Provenance = $"{Whence(fact)} · {ConfidenceLabel(fact.Confidence)} · {Ago(now - fact.ObservedUtc)}",
                Contested = node.IsContested(fact.Key),
            });
    }

    private static string Whence(DeviceFact fact)
        => fact.SourceDetail.Length > 0 ? $"{fact.SourceProbe} — {fact.SourceDetail}" : fact.SourceProbe;

    /// <summary>What to call a fact, and an unblessed key keeps its own name rather than vanishing.</summary>
    private static string Named(FactKey key)
        => FactOntology.IsKnown(key) ? FactOntology.Describe(key).DisplayName : key.ToString();

    /// <summary>What to print. Octets get a summary — a fact list is not the place for hex.</summary>
    private static string Shown(DeviceFact fact)
        => fact.Value.Kind == FactValueKind.Bytes
            ? Str.Format("Network.Fact.BytesFormat", fact.Value.Bytes?.Length ?? 0)
            : Unit(fact);

    private static string Unit(DeviceFact fact)
        => FactOntology.IsKnown(fact.Key) && FactOntology.Describe(fact.Key).Unit is { Length: > 0 } unit
            ? $"{fact.Value.Text} {unit}"
            : fact.Value.Text;

    private static string Ago(TimeSpan since)
        => since.TotalSeconds < 90 ? Str.Format("Network.Fact.AgoSecondsFormat", since.TotalSeconds)
         : since.TotalMinutes < 90 ? Str.Format("Network.Fact.AgoMinutesFormat", since.TotalMinutes)
         : Str.Format("Network.Fact.AgoHoursFormat", since.TotalHours);

    /// <summary>How sure a fact is, in the reader's words. The enum's own name is the graph's, not the reader's.</summary>
    private static string ConfidenceLabel(Confidence confidence) => confidence switch
    {
        Confidence.Guess => Str.Get("Network.Confidence.Guess"),
        Confidence.Likely => Str.Get("Network.Confidence.Likely"),
        Confidence.Strong => Str.Get("Network.Confidence.Strong"),
        _ => Str.Get("Network.Confidence.Asserted"),
    };
}
