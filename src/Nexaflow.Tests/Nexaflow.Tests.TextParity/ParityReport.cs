using System.Net;
using System.Text;
using System.Text.Json;

namespace Nexaflow.Tests.TextParity;

/// <summary>One sample compared: what each side made of it, and how far the two agree.</summary>
internal sealed record Compared(Sample Sample, Rendering Wpf, Rendering Avalonia, LayoutAgreement? Layout, PixelAgreement? Pixels, string Folder);

/// <summary>
/// The comparison written down: a page with a row for each sample — whether the two laid trees hold the same pieces, how far apart their
/// furthest edges stand, how many pixels part and how starkly — and the two pictures and their difference beside it; and the same as JSON
/// for anything that reads a run rather than a person.
/// </summary>
internal static class ParityReport
{
    public static async Task<string> WriteAsync(string folder, IReadOnlyList<Compared> compared, WpfSide wpf, AvaloniaSide avalonia,
                                                Func<Compared, byte[]?> difference)
    {
        Directory.CreateDirectory(folder);

        foreach (var row in compared)
        {
            var into = Path.Combine(folder, row.Folder);
            Directory.CreateDirectory(into);

            if (row.Wpf.Failure is null) await File.WriteAllBytesAsync(Path.Combine(into, "wpf.png"), await wpf.PngAsync(row.Wpf.Pixels, row.Wpf.Width, row.Wpf.Height));
            if (row.Avalonia.Failure is null)
                await File.WriteAllBytesAsync(Path.Combine(into, "avalonia.png"), await avalonia.PngAsync(row.Avalonia.Pixels, row.Avalonia.Width, row.Avalonia.Height));

            if (row.Pixels is { } pixels && difference(row) is { } diff)
                await File.WriteAllBytesAsync(Path.Combine(into, "difference.png"), await wpf.PngAsync(diff, pixels.Width, pixels.Height));
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "parity.json"), JsonSerializer.Serialize(compared.Select(Json), new JsonSerializerOptions { WriteIndented = true }));

        var page = Path.Combine(folder, "index.html");
        await File.WriteAllTextAsync(page, Html(compared));
        return page;
    }

    private static object Json(Compared row) => new
    {
        set = row.Sample.Set,
        name = row.Sample.Name,
        wpfFailure = row.Wpf.Failure,
        avaloniaFailure = row.Avalonia.Failure,
        sameTree = row.Layout?.Same,
        parted = row.Layout?.Parted,
        furthestApart = row.Layout is { Furthest: var furthest } && double.IsFinite(furthest) ? Math.Round(furthest, 3) : (double?)null,
        furthestAt = row.Layout?.FurthestAt,
        wordsDiffering = row.Layout?.WordsDiffering,
        heightApart = row.Layout is { } layout ? Math.Round(layout.HeightApart, 3) : (double?)null,
        pixelsSeen = row.Pixels is { } p ? Math.Round(p.Seen * 100, 4) : (double?)null,
        pixelsStark = row.Pixels is { } q ? Math.Round(q.Stark * 100, 4) : (double?)null,
        meanApart = row.Pixels is { } r ? Math.Round(r.MeanApart, 4) : (double?)null,
        wpfLayMs = Math.Round(row.Wpf.LayMs, 3),
        avaloniaLayMs = Math.Round(row.Avalonia.LayMs, 3),
        wpfPaintMs = Math.Round(row.Wpf.PaintMs, 3),
        avaloniaPaintMs = Math.Round(row.Avalonia.PaintMs, 3),
    };

    private static string Html(IReadOnlyList<Compared> compared)
    {
        var html = new StringBuilder();
        html.Append("""
            <!doctype html><html><head><meta charset="utf-8"><title>Text parity</title><style>
            body{font:13px Segoe UI,sans-serif;background:#0f1320;color:#e8eaf2;margin:16px}
            table{border-collapse:collapse;width:100%}td,th{border-bottom:1px solid #2a3047;padding:6px 8px;text-align:left;vertical-align:top}
            th{position:sticky;top:0;background:#1e2438}.bad{color:#ff6b6b}.ok{color:#4ecb71}.warn{color:#f59e0b}
            img{max-width:300px;max-height:220px;object-fit:contain;object-position:top;background:#000}
            code{color:#a8d4ff}
            </style></head><body>
            """);

        var trees = compared.Count(row => row.Layout?.Same == true);
        var failures = compared.Count(row => row.Wpf.Failure is not null || row.Avalonia.Failure is not null);
        html.Append($"<h1>Text parity — WPF against Avalonia</h1><p>{compared.Count} samples · {trees} with the same laid tree · {failures} that failed on a side · ");
        html.Append($"a pixel is counted apart past {PixelComparison.Seen}/255 in a channel, starkly past {PixelComparison.Stark}/255.</p>");
        html.Append("<table><tr><th>Sample</th><th>Laid tree</th><th>Furthest apart</th><th>Pixels apart</th><th>Lay / paint ms (WPF · Avalonia)</th><th>WPF</th><th>Avalonia</th><th>Difference</th></tr>");

        foreach (var row in compared.OrderByDescending(row => row.Pixels?.Seen ?? 1))
        {
            var name = WebUtility.HtmlEncode($"{row.Sample.Set}/{row.Sample.Name}");
            html.Append($"<tr><td><b>{name}</b>");
            if (row.Wpf.Failure is { } wpfFailed) html.Append($"<div class=bad>WPF: {WebUtility.HtmlEncode(wpfFailed)}</div>");
            if (row.Avalonia.Failure is { } avaloniaFailed) html.Append($"<div class=bad>Avalonia: {WebUtility.HtmlEncode(avaloniaFailed)}</div>");
            html.Append("</td>");

            if (row.Layout is { } layout)
            {
                html.Append(layout.Same
                    ? $"<td class=ok>same — {layout.WpfPieces} pieces"
                    : $"<td class=bad>parts at {WebUtility.HtmlEncode(layout.Parted ?? "")}");
                if (layout.WordsDiffering > 0) html.Append($"<div class=warn>{layout.WordsDiffering} run(s) of words set differently</div>");
                if (layout.HeightApart > 0.5) html.Append($"<div class=warn>heights {layout.HeightApart:0.##} px apart</div>");
                html.Append("</td>");
                html.Append($"<td class={(layout.Furthest <= 0.5 ? "ok" : layout.Furthest <= 2 ? "warn" : "bad")}>{(double.IsFinite(layout.Furthest) ? $"{layout.Furthest:0.###} px" : "∞")}<div><code>{WebUtility.HtmlEncode(layout.FurthestAt ?? "")}</code></div></td>");
            }
            else html.Append("<td>—</td><td>—</td>");

            html.Append(row.Pixels is { } pixels
                ? $"<td class={(pixels.Stark < 0.001 ? "ok" : pixels.Stark < 0.01 ? "warn" : "bad")}>{pixels.Seen * 100:0.###}% seen · {pixels.Stark * 100:0.###}% stark · mean {pixels.MeanApart:0.##}{(pixels.SizesDiffer ? "<div class=warn>sizes differ</div>" : "")}</td>"
                : "<td>—</td>");

            html.Append($"<td>{row.Wpf.LayMs:0.#} / {row.Wpf.PaintMs:0.#} · {row.Avalonia.LayMs:0.#} / {row.Avalonia.PaintMs:0.#}</td>");

            foreach (var picture in new[] { "wpf.png", "avalonia.png", "difference.png" })
                html.Append($"<td><a href=\"{row.Folder}/{picture}\"><img loading=lazy src=\"{row.Folder}/{picture}\"></a></td>");

            html.Append("</tr>");
        }

        html.Append("</table></body></html>");
        return html.ToString();
    }
}
