using System.Globalization;
using System.Text.Json.Nodes;

namespace Nexaflow.Features.Pdf.Services;

/// <summary>
/// The arguments the assistant hands the PDF's tools, read leniently: a number may come as a number or as its text, a flag as a boolean
/// or as its word, and anything missing or unreadable is null for the tool to default or refuse.
/// </summary>
internal static class PdfToolArguments
{
    public static double? ReadNumber(JsonObject args, string name)
    {
        if (!args.TryGetPropertyValue(name, out var node) || node is null) return null;
        try { return node.GetValue<double>(); }
        catch
        {
            return double.TryParse(node.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
        }
    }

    /// <summary>A word, trimmed and in lower case — the way a choice is compared.</summary>
    public static string? ReadText(JsonObject args, string name) =>
        args.TryGetPropertyValue(name, out var node) && node is not null ? node.ToString().Trim().ToLowerInvariant() : null;

    public static bool? ReadFlag(JsonObject args, string name)
    {
        if (!args.TryGetPropertyValue(name, out var node) || node is null) return null;
        try { return node.GetValue<bool>(); }
        catch
        {
            return bool.TryParse(node.ToString(), out var parsed) ? parsed : null;
        }
    }

    /// <summary>A list of whole numbers — pages — any that are not numbers left out.</summary>
    public static IReadOnlyList<int>? ReadNumbers(JsonObject args, string name)
    {
        if (!args.TryGetPropertyValue(name, out var node) || node is not JsonArray items) return null;
        var numbers = new List<int>();
        foreach (var item in items)
            if (item is not null && double.TryParse(item.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                numbers.Add((int)number);
        return numbers;
    }

    public static int? ReadInt(JsonObject args, string name)
    {
        if (!args.TryGetPropertyValue(name, out var node) || node is null) return null;
        try { return (int)node.GetValue<double>(); }
        catch
        {
            return int.TryParse(node.ToString(), out var parsed) ? parsed : null;
        }
    }
}
