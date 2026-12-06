using System.Globalization;
using System.Text.Json;

namespace Nexaflow.Features.Web.Model;

/// <summary>Where a page is scrolled to, read from the page by script: how far down it is, how tall it is and how much of it shows.</summary>
/// <param name="ScrollY">The vertical scroll offset, in CSS pixels.</param>
/// <param name="ContentHeight">The whole document's height, in CSS pixels.</param>
/// <param name="ViewportHeight">The height of what shows, in CSS pixels.</param>
public sealed record WebScrollInfo(double ScrollY, double ContentHeight, double ViewportHeight)
{
    /// <summary>The script that reads it from a page: an object of <c>y</c>, <c>h</c> and <c>v</c>, which the browser answers as JSON.</summary>
    public const string ReadScript =
        "(function(){var d=document.documentElement,b=document.body;" +
        "return {y:window.scrollY," +
        "h:Math.max(d?d.scrollHeight:0,b?b.scrollHeight:0,window.innerHeight)," +
        "v:window.innerHeight};})()";

    /// <summary>The script that scrolls a page by <paramref name="fraction"/> of its viewport's height, up when negative, at once.</summary>
    public static string ScrollScript(double fraction)
        => $"window.scrollBy(0, Math.round(window.innerHeight * ({fraction.ToString(CultureInfo.InvariantCulture)})));";

    /// <summary>What <see cref="ReadScript"/> answered, or null when the page answered nothing usable — not loaded, or script blocked.</summary>
    public static WebScrollInfo? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            return new WebScrollInfo(r.GetProperty("y").GetDouble(), r.GetProperty("h").GetDouble(), r.GetProperty("v").GetDouble());
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// For the assistant: how much of the page this view covers and which way there is more to read — or that the whole page fits.
    /// Empty when the page has no height to speak of.
    /// </summary>
    public string Describe()
    {
        if (ViewportHeight <= 0) return string.Empty;

        double total = ContentHeight, view = ViewportHeight, y = ScrollY;
        if (total <= view + 1) return "The whole page fits in this view.";

        var startPct  = y / total * 100;
        var endPct    = Math.Min(100, (y + view) / total * 100);
        var viewports = total / view;
        var atTop     = y <= 1;
        var atBottom  = y + view >= total - 1;

        var hints = new List<string>();
        if (!atBottom) hints.Add("scroll down to see more below");
        if (!atTop)    hints.Add("scroll up to see content above");

        return $"This view covers about {startPct:0}–{endPct:0}% of the full page "
             + $"(the page is ~{viewports:0.0}× the viewport height). You can {string.Join(", or ", hints)}.";
    }
}
