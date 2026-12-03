using Avalonia.Input;

namespace Nexaflow.Visuals.Avalonia.Common.Dropping;

/// <summary>
/// What an asynchronous transfer — the clipboard's — held in the formats asked for, read once and kept, so that it can be
/// read as a drag's is: at once, and as often as a payload asks.
/// </summary>
internal sealed class TakenTransfer : IDataTransfer
{
    private sealed class Item(Dictionary<DataFormat, object> values) : IDataTransferItem
    {
        public IReadOnlyList<DataFormat> Formats { get; } = [.. values.Keys];

        public object? TryGetRaw(DataFormat format) => values.GetValueOrDefault(format);
    }

    private TakenTransfer(IReadOnlyList<IDataTransferItem> items)
    {
        Items = items;
        Formats = [.. items.SelectMany(item => item.Formats).Distinct()];
    }

    public IReadOnlyList<DataFormat> Formats { get; }

    public IReadOnlyList<IDataTransferItem> Items { get; }

    /// <summary>Of <paramref name="data"/>, what it holds in <paramref name="wanted"/>; a format the source fails to give is one it lacks.</summary>
    public static async Task<TakenTransfer> ReadAsync(IAsyncDataTransfer data, IReadOnlySet<DataFormat> wanted)
    {
        var items = new List<IDataTransferItem>(data.Items.Count);
        foreach (var item in data.Items)
        {
            var values = new Dictionary<DataFormat, object>();
            foreach (var format in item.Formats)
                if (wanted.Contains(format) && await RawAsync(item, format) is { } value)
                    values[format] = value;
            if (values.Count > 0) items.Add(new Item(values));
        }
        return new TakenTransfer(items);
    }

    private static async Task<object?> RawAsync(IAsyncDataTransferItem item, DataFormat format)
    {
        try { return await item.TryGetRawAsync(format); }
        catch (Exception failure) when (DataTransferPayload.IsUnrendered(failure)) { return null; }
    }

    /// <summary>Owns nothing: what it read is the source's, and the payload over it lets go of the files it opened.</summary>
    public void Dispose() { }
}
