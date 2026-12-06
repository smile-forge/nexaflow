using Nexaflow.IO.Network.Model;

namespace Nexaflow.Features.Network.ViewModels;

/// <summary>One device, flattened into what a row shows.</summary>
public sealed class DeviceRow
{
    /// <summary>What to call it. Its own name where it has published one, its address where it has not — never blank,
    /// because a row with no name reads as a row with no device.</summary>
    public required string Name { get; init; }

    /// <summary>Its own icon's encoded picture, already fetched. Null for devices that published none.</summary>
    /// <remarks>
    /// The picture rather than its address, because a picture element given a device-supplied URL fetches it — past the
    /// guard, off-segment, unlogged. What reaches the wire is decided in one place; the view only decodes what is here.
    /// </remarks>
    public required byte[]? Icon { get; init; }

    /// <summary>Its addresses, kept apart and kept as lists.</summary>
    /// <remarks>
    /// Two columns rather than one, because they answer different questions — an IPv4 address is what you type at something
    /// and an IPv6 link-local is what the segment calls it — and lists rather than a joined string, because a device with
    /// three of either is ordinary and a comma-joined cell is a column nothing can be read out of.
    /// </remarks>
    public required IReadOnlyList<string> IPv4 { get; init; }
    public required IReadOnlyList<string> IPv6 { get; init; }

    public required string Mac { get; init; }
    public required string Detail { get; init; }

    /// <summary>Which layers contributed. The interesting column: a device both probes found is the graph doing its job,
    /// and a device only SSDP found is the protocol engine earning its keep.</summary>
    public required string FoundBy { get; init; }

    public required bool IsNew { get; init; }
    public required Presence Presence { get; init; }

    /// <summary>The graph node behind the row. A grid shows one value per column; the panel reads everything, so it needs
    /// the thing itself rather than a flattening of it.</summary>
    public required DeviceNode Node { get; init; }

    /// <summary>The row for <paramref name="node"/>.</summary>
    public static DeviceRow Of(DeviceNode node)
    {
        // Which layers contributed, deduplicated and in a stable order. This is the column the whole exercise is about:
        // 'network.arp, network.ssdp' on one row is two independent findings that the graph decided were one device.
        var sources = node.Facts.Select(f => f.SourceProbe).Distinct().OrderBy(s => s, StringComparer.Ordinal);

        return new DeviceRow
        {
            // A friendly name where UPnP gave one, and the address otherwise. Leaving it blank was worse than repeating the
            // address: a row with nothing in its first column reads as a broken row.
            Name = node.Best(new FactKey("name", "hostname"))?.Value.Text is { Length: > 0 } named
                ? named
                : node.DisplayName,
            Icon = node.Best(new FactKey("dev", "icon"))?.Value.Bytes is { Length: > 0 } picture ? picture : null,
            IPv4 = Addresses(node, "ipv4"),
            IPv6 = Addresses(node, "ipv6"),
            Mac = node.Best(new FactKey("link", "mac"))?.Value.Text ?? "—",
            Detail = node.Best(new FactKey("dev", "firmware"))?.Value.Text
                  ?? node.Best(new FactKey("svc", "type"))?.Value.Text
                  ?? node.Best(new FactKey("dev", "class"))?.Value.Text
                  ?? "",
            FoundBy = string.Join(", ", sources),
            IsNew = node.IsNew,
            Presence = node.Presence,
            Node = node,
        };
    }

    /// <summary>Every address of one family, in the order they were observed.</summary>
    private static IReadOnlyList<string> Addresses(DeviceNode node, string family)
        => [.. node.AllOf(new FactKey("net", family)).Select(f => f.Value.Text).Distinct()];
}
