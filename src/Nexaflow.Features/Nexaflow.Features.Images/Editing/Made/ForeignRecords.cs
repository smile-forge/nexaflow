using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Media.Pictures.Metadata;

namespace Nexaflow.Features.Images.Editing.Made;

/// <summary>
/// How a picture another app drew was made, read from what that app writes into its PNG — A1111's and Forge's <c>parameters</c>
/// text, InvokeAI's <c>invokeai_metadata</c> JSON — as a <see cref="MadeWith"/> whose model is marked as another app's, so Recall
/// fills in what this workspace's model offers and says the same seed draws a different picture there. ComfyUI's node graph is
/// not read: the prompt cannot be found in it reliably. A seed past what a record holds (A1111's run to 2³²) is left out.
/// </summary>
internal static class ForeignRecords
{
    /// <summary>The PNG text A1111 and Forge write how a picture was made into.</summary>
    internal const string A1111Keyword = "parameters";

    /// <summary>The PNG text InvokeAI writes how a picture was made into.</summary>
    internal const string InvokeAiKeyword = "invokeai_metadata";

    private const string NegativeLabel = "Negative prompt:";

    /// <summary>How the PNG <paramref name="file"/> was made, by the first app whose record it carries; null where it carries none.</summary>
    public static MadeWith? Of(byte[] file)
    {
        foreach (var (keyword, text) in PngMetadata.TextEntries(file))
        {
            var made = keyword switch
            {
                A1111Keyword    => FromA1111(text),
                InvokeAiKeyword => FromInvokeAi(text),
                _               => null,
            };
            if (made is not null) return made;
        }
        return null;
    }

    /// <summary>
    /// A1111's record: the prompt, then a line beginning "Negative prompt:" and what follows it, then the settings on one line —
    /// "Steps: 20, Sampler: Euler a, CFG scale: 7, Seed: 1, Size: 512x768, Model: …" — a value holding commas quoted.
    /// </summary>
    internal static MadeWith? FromA1111(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        int settingsAt = Array.FindLastIndex(lines, l => l.StartsWith("Steps: ", StringComparison.Ordinal));
        var settings = settingsAt >= 0 ? Settings(lines[settingsAt]) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var described = settingsAt >= 0 ? lines[..settingsAt] : lines;
        int negativeAt = Array.FindIndex(described, l => l.StartsWith(NegativeLabel, StringComparison.Ordinal));
        var prompt = string.Join('\n', negativeAt >= 0 ? described[..negativeAt] : described).Trim();
        if (prompt.Length == 0) return null;
        var negative = negativeAt >= 0 ? string.Join('\n', described[negativeAt..])[NegativeLabel.Length..].Trim() : string.Empty;

        int width = 0, height = 0;
        if (settings.GetValueOrDefault("Size") is { } size && size.Split('x') is [var w, var h])
        {
            _ = int.TryParse(w, NumberStyles.None, CultureInfo.InvariantCulture, out width);
            _ = int.TryParse(h, NumberStyles.None, CultureInfo.InvariantCulture, out height);
        }
        var app = settings.GetValueOrDefault("Version") is { Length: > 0 } version && version[0] == 'f' ? "Forge" : "AUTOMATIC1111";
        return new MadeWith
        {
            Kind           = MakingKind.Drawn,
            Prompt         = prompt,
            NegativePrompt = negative.Length > 0 ? negative : null,
            Model          = Foreign(app, settings.GetValueOrDefault("Model") ?? "Stable Diffusion"),
            Width          = width,
            Height         = height,
            Seed           = Whole(settings.GetValueOrDefault("Seed")),
            Steps          = Whole(settings.GetValueOrDefault("Steps")),
            Guidance       = double.TryParse(settings.GetValueOrDefault("CFG scale"), NumberStyles.Float, CultureInfo.InvariantCulture, out var cfg) ? cfg : null,
            App            = app,
        };
    }

    /// <summary>InvokeAI's record: JSON with <c>positive_prompt</c>, <c>negative_prompt</c>, <c>seed</c>, <c>steps</c>,
    /// <c>cfg_scale</c>, <c>width</c>, <c>height</c> and the model, named under <c>name</c> (or <c>model_name</c> before version 4).</summary>
    internal static MadeWith? FromInvokeAi(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject meta || Text(meta["positive_prompt"]) is not { Length: > 0 } prompt) return null;
            var model = meta["model"] switch
            {
                JsonObject named => Text(named["name"]) ?? Text(named["model_name"]) ?? Text(named["key"]),
                var other        => Text(other),
            };
            return new MadeWith
            {
                Kind           = MakingKind.Drawn,
                Prompt         = prompt,
                NegativePrompt = Text(meta["negative_prompt"]) is { Length: > 0 } negative ? negative : null,
                Model          = Foreign("InvokeAI", model ?? "InvokeAI"),
                Width          = Whole(meta["width"]) ?? 0,
                Height         = Whole(meta["height"]) ?? 0,
                Seed           = Whole(meta["seed"]),
                Steps          = Whole(meta["steps"]),
                Guidance       = meta["cfg_scale"] is JsonValue cfg && cfg.TryGetValue<double>(out var scale) ? scale : null,
                App            = "InvokeAI",
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static MadeModel Foreign(string app, string model) => new(app, model, model, HighQuality: false) { Foreign = true };

    /// <summary>The settings line's "name: value" pairs; a value in quotes is kept whole, commas and all.</summary>
    private static Dictionary<string, string> Settings(string line)
    {
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int at = 0;
        while (at < line.Length)
        {
            int colon = line.IndexOf(':', at);
            if (colon < 0) break;
            var name = line[at..colon].Trim();
            int start = colon + 1;
            while (start < line.Length && line[start] == ' ') start++;
            string value;
            int end;
            if (start < line.Length && line[start] == '"')
            {
                var quoted = new StringBuilder();
                int i = start + 1;
                for (; i < line.Length && line[i] != '"'; i++)
                {
                    if (line[i] == '\\' && i + 1 < line.Length) i++;
                    quoted.Append(line[i]);
                }
                value = quoted.ToString();
                end = line.IndexOf(',', Math.Min(i + 1, line.Length));
            }
            else
            {
                end = line.IndexOf(',', start);
                value = line[start..(end < 0 ? line.Length : end)].Trim();
            }
            settings.TryAdd(name, value);
            if (end < 0) break;
            at = end + 1;
        }
        return settings;
    }

    private static int? Whole(string? text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var whole) ? whole : null;

    private static int? Whole(JsonNode? node) => node is JsonValue value && value.TryGetValue<long>(out var whole) && whole is >= int.MinValue and <= int.MaxValue
        ? (int)whole
        : null;

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
